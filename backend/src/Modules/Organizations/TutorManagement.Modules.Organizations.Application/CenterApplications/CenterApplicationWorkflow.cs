using System.Security.Cryptography;
using System.Text;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.Modules.Organizations.Application.Centers;
using TutorManagement.Modules.Organizations.Application.Centers.Abstractions;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Organizations.Application.CenterApplications;

public sealed record SubmitCenterApplication(CenterApplicationDetails Details, string? CaptchaToken, string? ClientIp);

public sealed record ApproveCenterApplication(Guid ApplicationId, Guid ReviewerUserId, string LegalName,
    string? DisplayName, string TaxCode, string? BusinessRegistrationNumber, string Address, string? ContactPhone);

/// <summary>
/// Center owners apply to use the platform (docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md, mục 5, phương án A):
/// public form → email confirmation → platform administrator approves (creates the center and invites the
/// applicant as owner) or rejects with a reason. The applicant follows the application through a private link.
/// </summary>
public sealed class CenterApplicationWorkflow(
    ICenterApplicationStore store,
    ICenterRepository centers,
    ICenterOwnerOnboarding onboarding,
    IUserDirectory users,
    IHumanVerifier humans,
    ICenterApplicationLinks links,
    IClock clock)
{
    /// <summary>
    /// Always succeeds once the bot check passes, whether or not the email already has an application, so the form
    /// does not reveal who applied. What happens next is told only to the email's owner.
    /// </summary>
    public async Task<Result> SubmitAsync(SubmitCenterApplication command, CancellationToken token)
    {
        if (!await humans.VerifyAsync(command.CaptchaToken, command.ClientIp, token))
            return Result.Failure(CenterApplicationErrors.CaptchaFailed);

        var now = clock.UtcNow;
        var open = await store.FindOpenByEmailAsync(CenterApplication.NormalizeEmail(command.Details.Email), token);
        if (open is not null && open.IsConfirmationExpired(now))
        {
            // Saved on its own: the new application below needs the "one open application per email" slot.
            open.Expire(now);
            await store.SaveAsync([], token);
            open = null;
        }

        if (open is null)
        {
            var confirm = NewToken();
            var application = CenterApplication.Submit(command.Details, Hash(confirm), command.ClientIp, now);
            await store.AddAsync(application, token);
            try
            {
                await store.SaveAsync([CenterApplicationEmails.Confirm(application, confirm, links.ConfirmUrl(confirm))], token);
            }
            catch (OrganizationDuplicateException)
            {
                // Two submissions raced; the other one holds the slot and sent its own email.
            }
            return Result.Success();
        }

        if (!open.CanSendEmail(now)) return Result.Success();
        if (open.Status == CenterApplicationStatus.EmailPending)
        {
            var confirm = NewToken();
            open.Resubmit(command.Details, Hash(confirm), now);
            await store.SaveAsync([CenterApplicationEmails.Confirm(open, confirm, links.ConfirmUrl(confirm))], token);
        }
        else
        {
            var status = NewToken();
            open.ReissueStatusLink(Hash(status), now);
            await store.SaveAsync([CenterApplicationEmails.AlreadyOpen(open, status, links.StatusUrl(status))], token);
        }
        return Result.Success();
    }

    /// <summary>The link in the confirmation email. Clicking it again later just shows the status.</summary>
    public async Task<Result<CenterApplicationStatusDto>> ConfirmAsync(string confirmToken, CancellationToken token)
    {
        var application = await store.FindByConfirmTokenHashAsync(Hash(confirmToken), token);
        var now = clock.UtcNow;
        if (application is null || application.IsConfirmationExpired(now) ||
            application.Status == CenterApplicationStatus.Expired)
            return Result<CenterApplicationStatusDto>.Failure(CenterApplicationErrors.InvalidToken);
        if (application.Status != CenterApplicationStatus.EmailPending)
            return Result<CenterApplicationStatusDto>.Success(CenterApplicationStatusDto.From(application, now));

        var status = NewToken();
        application.Confirm(Hash(status), now);
        var emails = new List<ApplicationEmail>
        {
            CenterApplicationEmails.Received(application, status, links.StatusUrl(status))
        };
        var reviewUrl = links.ReviewUrl(application.Id);
        foreach (var admin in await onboarding.ListPlatformAdminEmailsAsync(token))
            emails.Add(CenterApplicationEmails.NewForAdmin(admin, application, reviewUrl));
        await store.SaveAsync(emails, token);

        var dto = CenterApplicationStatusDto.From(application, now);
        dto.StatusToken = status;
        return Result<CenterApplicationStatusDto>.Success(dto);
    }

    public async Task<Result<CenterApplicationStatusDto>> StatusAsync(string statusToken, CancellationToken token) =>
        await store.FindByStatusTokenHashAsync(Hash(statusToken), token) is { } application
            ? Result<CenterApplicationStatusDto>.Success(CenterApplicationStatusDto.From(application, clock.UtcNow))
            : Result<CenterApplicationStatusDto>.Failure(CenterApplicationErrors.InvalidToken);

    public async Task<OrganizationPage<CenterApplicationDto>> ListAsync(CenterApplicationStatus? status,
        string? search, int page, int pageSize, CancellationToken token)
    {
        var now = clock.UtcNow;
        var (items, total) = await store.ListPageAsync(status, search, page, pageSize, now, token);
        var dtos = items.Select(x => CenterApplicationDto.From(x, now)).ToList();
        await NameReviewersAsync(dtos, token);
        return new OrganizationPage<CenterApplicationDto>
        {
            Page = page, PageSize = pageSize, TotalCount = total, Items = dtos
        };
    }

    public async Task<CenterApplicationCountsDto> CountsAsync(CancellationToken token)
    {
        var counts = await store.CountByStatusAsync(clock.UtcNow, token);
        int Of(CenterApplicationStatus status) => counts.TryGetValue(status, out var value) ? value : 0;
        return new CenterApplicationCountsDto(Of(CenterApplicationStatus.EmailPending),
            Of(CenterApplicationStatus.Submitted), Of(CenterApplicationStatus.Approved),
            Of(CenterApplicationStatus.Rejected), Of(CenterApplicationStatus.Expired));
    }

    public async Task<Result<CenterApplicationDto>> GetAsync(Guid id, CancellationToken token)
    {
        if (await store.FindAsync(id, token) is not { } application)
            return Result<CenterApplicationDto>.Failure(CenterApplicationErrors.NotFound);
        var dto = CenterApplicationDto.From(application, clock.UtcNow);
        await NameReviewersAsync([dto], token);
        return Result<CenterApplicationDto>.Success(dto);
    }

    /// <summary>
    /// Creates the center (already approved, with the legal details staff checked) and invites the applicant as
    /// its owner. The invitation is a second step in the accounts module: if it fails, the approval stands and the
    /// result says why, so staff can invite from the center page.
    /// </summary>
    public async Task<Result<ApproveCenterApplicationResult>> ApproveAsync(ApproveCenterApplication command,
        CancellationToken token)
    {
        var application = await store.FindAsync(command.ApplicationId, token);
        if (application is null) return Result<ApproveCenterApplicationResult>.Failure(CenterApplicationErrors.NotFound);
        if (application.Status != CenterApplicationStatus.Submitted)
            return Result<ApproveCenterApplicationResult>.Failure(CenterApplicationErrors.NotAwaitingReview);
        if (await onboarding.FindProblemAsync(application.Email, token) is { } problem)
            return Result<ApproveCenterApplicationResult>.Failure(new Error(problem.Code, problem.Message, "email"));
        var taxCode = command.TaxCode.Trim();
        if (await centers.TaxCodeExistsAsync(taxCode, token))
            return Result<ApproveCenterApplicationResult>.Failure(CenterErrors.TaxCodeAlreadyExists);

        var now = clock.UtcNow;
        var center = Center.Create(command.LegalName,
            string.IsNullOrWhiteSpace(command.DisplayName) ? application.CenterName : command.DisplayName,
            taxCode, command.BusinessRegistrationNumber, command.Address, application.Email,
            string.IsNullOrWhiteSpace(command.ContactPhone) ? application.Phone : command.ContactPhone, now);
        center.Approve(command.ReviewerUserId, now);
        await centers.AddAsync(center, token);
        application.Approve(command.ReviewerUserId, center.Id, now);
        try
        {
            await store.SaveAsync([], token);
        }
        catch (OrganizationDuplicateException)
        {
            return Result<ApproveCenterApplicationResult>.Failure(CenterErrors.TaxCodeAlreadyExists);
        }

        // The invitation email carries the approval, so the applicant gets one message with the link. Only when
        // the invitation fails does the plain approval email go out.
        var invitation = await onboarding.InviteAsync(center.Id, application.Email, command.ReviewerUserId, token,
            application.ContactName);
        if (!invitation.Sent)
            await store.SaveAsync([CenterApplicationEmails.Approved(application, center.DisplayName)], token);
        var dto = CenterApplicationDto.From(application, now);
        await NameReviewersAsync([dto], token);
        return Result<ApproveCenterApplicationResult>.Success(new ApproveCenterApplicationResult
        {
            Application = dto,
            CenterId = center.Id,
            InvitationSent = invitation.Sent,
            InvitationExpiresAtUtc = invitation.ExpiresAtUtc,
            InvitationProblemCode = invitation.Problem?.Code,
            InvitationProblem = invitation.Problem?.Message
        });
    }

    public async Task<Result<CenterApplicationDto>> RejectAsync(Guid id, Guid reviewerUserId, string reason,
        CancellationToken token)
    {
        var application = await store.FindAsync(id, token);
        if (application is null) return Result<CenterApplicationDto>.Failure(CenterApplicationErrors.NotFound);
        if (application.Status != CenterApplicationStatus.Submitted)
            return Result<CenterApplicationDto>.Failure(CenterApplicationErrors.NotAwaitingReview);
        var now = clock.UtcNow;
        application.Reject(reviewerUserId, reason, now);
        await store.SaveAsync([CenterApplicationEmails.Rejected(application)], token);
        var dto = CenterApplicationDto.From(application, now);
        await NameReviewersAsync([dto], token);
        return Result<CenterApplicationDto>.Success(dto);
    }

    private async Task NameReviewersAsync(IReadOnlyList<CenterApplicationDto> dtos, CancellationToken token)
    {
        var ids = dtos.Where(x => x.ReviewedByUserId.HasValue).Select(x => x.ReviewedByUserId!.Value).ToArray();
        if (ids.Length == 0) return;
        var names = await users.GetDisplayNamesAsync(ids, token);
        foreach (var dto in dtos)
            if (dto.ReviewedByUserId is { } id && names.TryGetValue(id, out var name)) dto.ReviewedByName = name;
    }

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Only hashes are stored, like invitation and password reset tokens.</summary>
    private static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim())));
}
