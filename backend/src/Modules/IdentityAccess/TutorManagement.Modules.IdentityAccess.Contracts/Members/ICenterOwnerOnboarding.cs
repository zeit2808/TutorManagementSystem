namespace TutorManagement.Modules.IdentityAccess.Contracts.Members;

/// <summary>
/// What the center application flow (Organizations) needs from accounts: whether an email may become a center
/// owner, the owner invitation itself, and who to tell about a new application.
/// </summary>
public interface ICenterOwnerOnboarding
{
    /// <summary>The reason this email cannot be invited as a center owner, or null when it can.</summary>
    Task<CenterOwnerInvitationProblem?> FindProblemAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Invites the email as owner of an approved center (same rules as the platform screen). With
    /// <paramref name="approvedApplicantName"/> the invitation email doubles as the "application approved" email,
    /// so the applicant gets one message that carries the link.
    /// </summary>
    Task<CenterOwnerInvitationOutcome> InviteAsync(Guid centerId, string email, Guid invitedByUserId,
        CancellationToken cancellationToken, string? approvedApplicantName = null);

    /// <summary>Emails of active, verified platform administrators.</summary>
    Task<IReadOnlyList<string>> ListPlatformAdminEmailsAsync(CancellationToken cancellationToken);
}

public sealed record CenterOwnerInvitationProblem(string Code, string Message);

public sealed record CenterOwnerInvitationOutcome(bool Sent, DateTimeOffset? ExpiresAtUtc,
    CenterOwnerInvitationProblem? Problem);
