using TutorManagement.Application.Abstractions.Messaging;
using TutorManagement.Modules.IdentityAccess.Application.Authentication;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.Abstractions;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.InviteCenterOwner;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;

namespace TutorManagement.Modules.IdentityAccess.Application.Members;

public sealed class CenterOwnerOnboarding(
    IUserRepository users,
    ICenterMemberStore owners,
    IPlatformAdminReader admins,
    ICommandHandler<InviteCenterOwnerCommand, CenterInvitationResult> invite) : ICenterOwnerOnboarding
{
    public async Task<CenterOwnerInvitationProblem?> FindProblemAsync(string email, CancellationToken cancellationToken)
    {
        var existing = await users.FindByNormalizedEmailAsync(RegistrationInput.NormalizeEmail(email), cancellationToken);
        if (existing is null) return null;
        if (existing.IsStudentAccount) return Problem(IdentityErrors.StudentAccountNotAllowed);
        return await owners.IsActiveOwnerOfAnyCenterAsync(existing.Id, cancellationToken)
            ? Problem(IdentityErrors.AlreadyCenterOwner)
            : null;
    }

    public async Task<CenterOwnerInvitationOutcome> InviteAsync(Guid centerId, string email, Guid invitedByUserId,
        CancellationToken cancellationToken, string? approvedApplicantName = null)
    {
        var result = await invite.HandleAsync(
            new InviteCenterOwnerCommand(centerId, email, invitedByUserId, approvedApplicantName), cancellationToken);
        return result.IsSuccess
            ? new CenterOwnerInvitationOutcome(true, result.Value.ExpiresAtUtc, null)
            : new CenterOwnerInvitationOutcome(false, null, Problem(result.Error));
    }

    public Task<IReadOnlyList<string>> ListPlatformAdminEmailsAsync(CancellationToken cancellationToken) =>
        admins.ListActiveEmailsAsync(cancellationToken);

    private static CenterOwnerInvitationProblem Problem(TutorManagement.SharedKernel.Primitives.Error error) =>
        new(error.Code, error.Message);
}
