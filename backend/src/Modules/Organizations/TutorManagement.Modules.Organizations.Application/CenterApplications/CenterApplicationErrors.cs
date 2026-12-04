using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Organizations.Application.CenterApplications;

public static class CenterApplicationErrors
{
    public static readonly Error NotFound = new("center_application_not_found", "The application was not found.");
    public static readonly Error CaptchaFailed = new("captcha_failed",
        "The anti-bot check failed. Reload the page and try again.", "captchaToken");
    public static readonly Error InvalidToken = new("invalid_or_expired_token",
        "This link is invalid or has expired.", "token");
    public static readonly Error NotAwaitingReview = new("center_application_not_awaiting_review",
        "Only an application whose email was confirmed and that was not reviewed yet can be approved or rejected.");
}
