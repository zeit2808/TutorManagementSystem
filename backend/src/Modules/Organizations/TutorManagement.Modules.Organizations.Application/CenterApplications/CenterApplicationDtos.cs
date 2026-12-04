using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Application.CenterApplications;

/// <summary>An application as platform administrators see it.</summary>
public sealed class CenterApplicationDto
{
    public Guid Id { get; set; }
    public string CenterName { get; set; } = string.Empty;
    public string Province { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Scale { get; set; } = string.Empty;
    public string? Note { get; set; }
    /// <summary>EmailPending, Submitted, Approved, Rejected or Expired.</summary>
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? EmailConfirmedAtUtc { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public string? ReviewedByName { get; set; }
    public string? ReviewNote { get; set; }
    public Guid? CenterId { get; set; }

    public static CenterApplicationDto From(CenterApplication x, DateTimeOffset now) => new()
    {
        Id = x.Id, CenterName = x.CenterName, Province = x.Province, ContactName = x.ContactName, Email = x.Email,
        Phone = x.Phone, Scale = x.Scale.ToString(), Note = x.Note, Status = StatusOf(x, now).ToString(),
        CreatedAtUtc = x.CreatedAtUtc, ExpiresAtUtc = x.ExpiresAtUtc, EmailConfirmedAtUtc = x.EmailConfirmedAtUtc,
        ReviewedAtUtc = x.ReviewedAtUtc, ReviewedByUserId = x.ReviewedByUserId, ReviewNote = x.ReviewNote,
        CenterId = x.CenterId
    };

    /// <summary>An unconfirmed application past its deadline shows as expired before anything marks it so.</summary>
    public static CenterApplicationStatus StatusOf(CenterApplication x, DateTimeOffset now) =>
        x.IsConfirmationExpired(now) ? CenterApplicationStatus.Expired : x.Status;
}

/// <summary>What the applicant sees on the private status page. No contact details: the link may be forwarded.</summary>
public sealed class CenterApplicationStatusDto
{
    public string CenterName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? EmailConfirmedAtUtc { get; set; }
    public DateTimeOffset? ReviewedAtUtc { get; set; }
    /// <summary>The reason, when the application was rejected.</summary>
    public string? RejectionReason { get; set; }
    /// <summary>
    /// Only in the answer to the confirm link, the first time: the private status token, so the page can link to
    /// the status page right away. It is also emailed.
    /// </summary>
    public string? StatusToken { get; set; }

    public static CenterApplicationStatusDto From(CenterApplication x, DateTimeOffset now) => new()
    {
        CenterName = x.CenterName, Status = CenterApplicationDto.StatusOf(x, now).ToString(),
        CreatedAtUtc = x.CreatedAtUtc, EmailConfirmedAtUtc = x.EmailConfirmedAtUtc, ReviewedAtUtc = x.ReviewedAtUtc,
        RejectionReason = x.Status == CenterApplicationStatus.Rejected ? x.ReviewNote : null
    };
}

public sealed record CenterApplicationCountsDto(int EmailPending, int Submitted, int Approved, int Rejected,
    int Expired);

/// <summary>The approved application, the new center and what happened to the owner invitation.</summary>
public sealed class ApproveCenterApplicationResult
{
    public CenterApplicationDto Application { get; set; } = new();
    public Guid CenterId { get; set; }
    /// <summary>False when the invitation could not be sent; the center exists and staff can invite from its page.</summary>
    public bool InvitationSent { get; set; }
    public DateTimeOffset? InvitationExpiresAtUtc { get; set; }
    public string? InvitationProblemCode { get; set; }
    public string? InvitationProblem { get; set; }
}
