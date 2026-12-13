using TutorManagement.Modules.IdentityAccess.Domain.Authentication;

namespace TutorManagement.Modules.IdentityAccess.Application.Authentication.Abstractions;

public interface ICenterInvitationRepository
{
    Task<CenterInvitation?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken);
    Task<bool> HasActiveInvitationAsync(
        Guid centerId,
        string normalizedEmail,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
    /// <summary>
    /// The newest invitation for this email that nobody accepted or revoked, expired or not, limited to owner
    /// invitations or to member invitations. Inviting the email again sends this one again instead of adding a row.
    /// </summary>
    Task<CenterInvitation?> FindLatestOpenAsync(
        Guid centerId,
        string normalizedEmail,
        bool ownerInvitation,
        CancellationToken cancellationToken);
    Task AddAsync(CenterInvitation invitation, CancellationToken cancellationToken);
}
