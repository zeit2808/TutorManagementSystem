using FluentValidation;
using TutorManagement.Modules.Organizations.Contracts.CenterApplications;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;

namespace TutorManagement.Modules.Organizations.Api.CenterApplications;

internal static class ApplicationRules
{
    public const string MobilePattern = @"^(?:\+84|0)(?:3|5|7|8|9)\d{8}$";
    public const string TaxCodePattern = @"^\d{10}(?:-\d{3})?$";
}

public sealed class SubmitCenterApplicationRequestValidator : AbstractValidator<SubmitCenterApplicationRequest>
{
    public SubmitCenterApplicationRequestValidator()
    {
        RuleFor(x => x.CenterName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Province).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ContactName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Phone).NotEmpty().Matches(ApplicationRules.MobilePattern)
            .WithMessage("Phone must be a valid Vietnamese mobile number.");
        RuleFor(x => x.Scale).NotEmpty()
            .Must(x => Enum.TryParse<CenterApplicationScale>(x, false, out var value) && Enum.IsDefined(value))
            .WithMessage("Scale must be Under30, From30To100, From100To300 or Over300.");
        RuleFor(x => x.Note).MaximumLength(1000);
        RuleFor(x => x.CaptchaToken).MaximumLength(2048);
    }
}

public sealed class CenterApplicationTokenRequestValidator : AbstractValidator<CenterApplicationTokenRequest>
{
    public CenterApplicationTokenRequestValidator() => RuleFor(x => x.Token).NotEmpty().Length(20, 200);
}

public sealed class ApproveCenterApplicationRequestValidator : AbstractValidator<ApproveCenterApplicationRequest>
{
    public ApproveCenterApplicationRequestValidator()
    {
        RuleFor(x => x.LegalName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DisplayName).MaximumLength(150);
        RuleFor(x => x.TaxCode).NotEmpty().Matches(ApplicationRules.TaxCodePattern)
            .WithMessage("Tax code must contain 10 digits, optionally followed by a 3-digit branch suffix.");
        RuleFor(x => x.BusinessRegistrationNumber).MaximumLength(50);
        RuleFor(x => x.Address).NotEmpty().MaximumLength(500);
        RuleFor(x => x.ContactPhone).Matches(ApplicationRules.MobilePattern)
            .When(x => !string.IsNullOrWhiteSpace(x.ContactPhone))
            .WithMessage("Contact phone must be a valid Vietnamese mobile number.");
    }
}

public sealed class RejectCenterApplicationRequestValidator : AbstractValidator<RejectCenterApplicationRequest>
{
    public RejectCenterApplicationRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
}
