namespace TutorManagement.Modules.IdentityAccess.Application.Authentication.Abstractions;

public interface IPlatformAdminReader
{
    Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Emails of active platform administrators with a verified email.</summary>
    Task<IReadOnlyList<string>> ListActiveEmailsAsync(CancellationToken cancellationToken);
}
