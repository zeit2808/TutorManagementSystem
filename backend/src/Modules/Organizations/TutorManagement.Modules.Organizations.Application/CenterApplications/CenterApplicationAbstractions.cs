using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Application.CenterApplications;

public interface ICenterApplicationStore
{
    Task AddAsync(CenterApplication application, CancellationToken token);
    Task<CenterApplication?> FindAsync(Guid id, CancellationToken token);
    Task<CenterApplication?> FindByConfirmTokenHashAsync(string hash, CancellationToken token);
    Task<CenterApplication?> FindByStatusTokenHashAsync(string hash, CancellationToken token);
    /// <summary>The application still waiting for email confirmation or for review, if any.</summary>
    Task<CenterApplication?> FindOpenByEmailAsync(string normalizedEmail, CancellationToken token);
    Task<(IReadOnlyList<CenterApplication> Items, int TotalCount)> ListPageAsync(CenterApplicationStatus? status,
        string? search, int page, int pageSize, DateTimeOffset now, CancellationToken token);
    Task<IReadOnlyDictionary<CenterApplicationStatus, int>> CountByStatusAsync(DateTimeOffset now, CancellationToken token);

    /// <summary>
    /// Saves every tracked change of the organization module (applications, a new center) and queues the
    /// emails in the same transaction, so a failed save sends nothing.
    /// </summary>
    Task SaveAsync(IReadOnlyList<ApplicationEmail> emails, CancellationToken token);
}

public sealed record ApplicationEmail(string Recipient, string Subject, string Body);

/// <summary>Bot check on the public form (Cloudflare Turnstile).</summary>
public interface IHumanVerifier
{
    Task<bool> VerifyAsync(string? token, string? clientIp, CancellationToken cancellationToken);
}

/// <summary>Links into the web app; null when <c>Frontend:BaseUrl</c> is not configured.</summary>
public interface ICenterApplicationLinks
{
    string? ConfirmUrl(string token);
    string? StatusUrl(string token);
    string? ReviewUrl(Guid applicationId);
}
