using Microsoft.Extensions.Configuration;
using TutorManagement.Modules.Organizations.Application.CenterApplications;

namespace TutorManagement.Modules.Organizations.Infrastructure.CenterApplications;

/// <summary>Reads <c>Frontend:BaseUrl</c>, like the account emails. Without it, emails carry the code only.</summary>
public sealed class CenterApplicationLinks(IConfiguration configuration) : ICenterApplicationLinks
{
    private readonly string? baseUrl =
        Uri.TryCreate(configuration["Frontend:BaseUrl"]?.Trim(), UriKind.Absolute, out var uri) &&
        uri.Scheme is "https" or "http"
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;

    public string? ConfirmUrl(string token) =>
        baseUrl is null ? null : $"{baseUrl}/apply/confirm?token={Uri.EscapeDataString(token)}";

    public string? StatusUrl(string token) =>
        baseUrl is null ? null : $"{baseUrl}/apply/status?token={Uri.EscapeDataString(token)}";

    public string? ReviewUrl(Guid applicationId) =>
        baseUrl is null ? null : $"{baseUrl}/platform/applications/{applicationId}";
}
