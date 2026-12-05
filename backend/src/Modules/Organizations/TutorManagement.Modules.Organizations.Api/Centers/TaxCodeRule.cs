namespace TutorManagement.Modules.Organizations.Api.Centers;

/// <summary>
/// Vietnamese tax codes the platform accepts for a center: 10 digits for a company, optionally with a 3-digit branch
/// suffix (0312345678-001), or 12 digits for a center registered as a household business (hộ kinh doanh), whose tax
/// code is the owner's citizen ID number since 01/07/2025. Every record is still a center.
/// </summary>
public static class TaxCodeRule
{
    public const string Pattern = @"^(?:\d{10}(?:-\d{3})?|\d{12})$";

    public const string Message =
        "Tax code must be 10 digits (optionally with a -XXX branch suffix) or 12 digits for a household business.";
}
