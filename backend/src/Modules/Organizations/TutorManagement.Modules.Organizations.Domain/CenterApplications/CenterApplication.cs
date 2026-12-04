using TutorManagement.SharedKernel.Domain;

namespace TutorManagement.Modules.Organizations.Domain.CenterApplications;

public enum CenterApplicationStatus
{
    /// <summary>Sent from the public form; waits for the applicant to click the link in the email.</summary>
    EmailPending,
    /// <summary>Email confirmed; waits for a platform administrator.</summary>
    Submitted,
    Approved,
    Rejected,
    /// <summary>The email was not confirmed in time.</summary>
    Expired
}

/// <summary>How many students the center teaches, as the applicant estimates it.</summary>
public enum CenterApplicationScale
{
    Under30,
    From30To100,
    From100To300,
    Over300
}

/// <summary>
/// A request from a center owner to use the platform (docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md, mục 5, phương án A).
/// It is kept apart from <c>centers</c>: nothing here is checked until staff call the owner, so it must not show
/// up as a center. Approving it creates the center and invites the applicant as its owner.
/// </summary>
public sealed class CenterApplication : AggregateRoot<Guid>
{
    /// <summary>An unconfirmed application expires after this.</summary>
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromDays(7);
    /// <summary>Repeated submissions with the same email send at most this many emails, this far apart.</summary>
    public const int MaxEmailsSent = 5;
    public static readonly TimeSpan EmailCooldown = TimeSpan.FromMinutes(2);

    private CenterApplication() : base(Guid.Empty) { }

    private CenterApplication(Guid id) : base(id) { }

    public string CenterName { get; private set; } = string.Empty;
    public string Province { get; private set; } = string.Empty;
    public string ContactName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string Phone { get; private set; } = string.Empty;
    public CenterApplicationScale Scale { get; private set; }
    public string? Note { get; private set; }
    public CenterApplicationStatus Status { get; private set; }
    public string ConfirmTokenHash { get; private set; } = string.Empty;
    public string? StatusTokenHash { get; private set; }
    public int EmailsSent { get; private set; }
    public DateTimeOffset LastEmailSentAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? EmailConfirmedAtUtc { get; private set; }
    public DateTimeOffset? ReviewedAtUtc { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public string? ReviewNote { get; private set; }
    public Guid? CenterId { get; private set; }
    public string? ClientIp { get; private set; }

    public bool IsOpen => Status is CenterApplicationStatus.EmailPending or CenterApplicationStatus.Submitted;

    public static CenterApplication Submit(CenterApplicationDetails details, string confirmTokenHash, string? clientIp,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmTokenHash);
        var application = new CenterApplication(Guid.NewGuid())
        {
            Status = CenterApplicationStatus.EmailPending,
            CreatedAtUtc = now,
            ClientIp = clientIp
        };
        application.Apply(details);
        application.IssueConfirmation(confirmTokenHash, now);
        return application;
    }

    public bool IsConfirmationExpired(DateTimeOffset now) =>
        Status == CenterApplicationStatus.EmailPending && ExpiresAtUtc <= now;

    /// <summary>One more email may go out for this application (a repeated submission, a lost link).</summary>
    public bool CanSendEmail(DateTimeOffset now) =>
        EmailsSent < MaxEmailsSent && now - LastEmailSentAtUtc >= EmailCooldown;

    /// <summary>The applicant filled the form again before confirming: keep the latest answers and a fresh link.</summary>
    public void Resubmit(CenterApplicationDetails details, string confirmTokenHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (Status != CenterApplicationStatus.EmailPending)
            throw new InvalidOperationException("Only an unconfirmed application can be filled in again.");
        Apply(details);
        IssueConfirmation(confirmTokenHash, now);
    }

    public void Confirm(string statusTokenHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(statusTokenHash);
        if (Status != CenterApplicationStatus.EmailPending || IsConfirmationExpired(now))
            throw new InvalidOperationException("Only an unconfirmed, unexpired application can be confirmed.");
        Status = CenterApplicationStatus.Submitted;
        EmailConfirmedAtUtc = now;
        StatusTokenHash = statusTokenHash;
        UpdatedAtUtc = now;
    }

    /// <summary>A new private status link, for an applicant who lost the first one.</summary>
    public void ReissueStatusLink(string statusTokenHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(statusTokenHash);
        if (Status != CenterApplicationStatus.Submitted)
            throw new InvalidOperationException("Only a confirmed application waiting for review has a new status link.");
        StatusTokenHash = statusTokenHash;
        CountEmail(now);
    }

    public void Expire(DateTimeOffset now)
    {
        if (!IsConfirmationExpired(now))
            throw new InvalidOperationException("Only an unconfirmed application past its deadline can expire.");
        Status = CenterApplicationStatus.Expired;
        UpdatedAtUtc = now;
    }

    public void Approve(Guid reviewerUserId, Guid centerId, DateTimeOffset now)
    {
        if (Status != CenterApplicationStatus.Submitted)
            throw new InvalidOperationException("Only a confirmed application can be approved.");
        Status = CenterApplicationStatus.Approved;
        ReviewedByUserId = reviewerUserId;
        ReviewedAtUtc = now;
        ReviewNote = null;
        CenterId = centerId;
        UpdatedAtUtc = now;
    }

    public void Reject(Guid reviewerUserId, string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status != CenterApplicationStatus.Submitted)
            throw new InvalidOperationException("Only a confirmed application can be rejected.");
        Status = CenterApplicationStatus.Rejected;
        ReviewedByUserId = reviewerUserId;
        ReviewedAtUtc = now;
        ReviewNote = reason.Trim();
        UpdatedAtUtc = now;
    }

    private void Apply(CenterApplicationDetails details)
    {
        CenterName = details.CenterName.Trim();
        Province = details.Province.Trim();
        ContactName = details.ContactName.Trim();
        Email = details.Email.Trim();
        NormalizedEmail = NormalizeEmail(details.Email);
        Phone = details.Phone.Trim();
        Scale = details.Scale;
        Note = string.IsNullOrWhiteSpace(details.Note) ? null : details.Note.Trim();
    }

    private void IssueConfirmation(string confirmTokenHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmTokenHash);
        ConfirmTokenHash = confirmTokenHash;
        ExpiresAtUtc = now + ConfirmationLifetime;
        CountEmail(now);
    }

    private void CountEmail(DateTimeOffset now)
    {
        EmailsSent++;
        LastEmailSentAtUtc = now;
        UpdatedAtUtc = now;
    }

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();
}

public sealed record CenterApplicationDetails(string CenterName, string Province, string ContactName, string Email,
    string Phone, CenterApplicationScale Scale, string? Note);
