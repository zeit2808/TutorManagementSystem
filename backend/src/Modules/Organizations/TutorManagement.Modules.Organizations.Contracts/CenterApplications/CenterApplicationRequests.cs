namespace TutorManagement.Modules.Organizations.Contracts.CenterApplications;

/// <summary>The public "xin dùng hệ thống" form. <c>Scale</c>: Under30, From30To100, From100To300 or Over300.</summary>
public sealed record SubmitCenterApplicationRequest(
    string CenterName,
    string Province,
    string ContactName,
    string Email,
    string Phone,
    string Scale,
    string? Note,
    string? CaptchaToken);

/// <summary>A token from an application email (confirm link or private status link).</summary>
public sealed record CenterApplicationTokenRequest(string Token);

/// <summary>
/// Approve an application: the legal details staff checked with the owner become the new center.
/// Display name and phone default to what the applicant entered.
/// </summary>
public sealed record ApproveCenterApplicationRequest(
    string LegalName,
    string? DisplayName,
    string TaxCode,
    string? BusinessRegistrationNumber,
    string Address,
    string? ContactPhone);

public sealed record RejectCenterApplicationRequest(string Reason);
