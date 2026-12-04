using Asp.Versioning;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TutorManagement.Modules.Organizations.Api.Centers;
using TutorManagement.Modules.Organizations.Application.CenterApplications;
using TutorManagement.Modules.Organizations.Contracts.CenterApplications;
using TutorManagement.Modules.Organizations.Domain.CenterApplications;
using TutorManagement.SharedKernel.Primitives;
using TutorManagement.WebApi.Extensions;
using TutorManagement.WebApi.Responses;

namespace TutorManagement.Modules.Organizations.Api.CenterApplications;

/// <summary>Public: a center owner applies to use the platform, confirms the email and follows the application.</summary>
[ApiController, ApiVersion(1.0), Tags("05 · Center applications")]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/center-applications")]
public sealed class CenterApplicationsController(
    CenterApplicationWorkflow workflow,
    IValidator<SubmitCenterApplicationRequest> submitValidator,
    IValidator<CenterApplicationTokenRequest> tokenValidator) : CenterControllerBase
{
    /// <summary>
    /// Sends a confirmation link to the email. Answers 202 the same way whether or not the email already has an
    /// application; what happens next is told only by email.
    /// </summary>
    [HttpPost, Consumes("application/json"), EnableRateLimiting("center-application")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Submit([FromBody] SubmitCenterApplicationRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await submitValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return ValidationFailure(validation);
        var details = new CenterApplicationDetails(request.CenterName, request.Province, request.ContactName,
            request.Email, request.Phone, Enum.Parse<CenterApplicationScale>(request.Scale), request.Note);
        var result = await workflow.SubmitAsync(new SubmitCenterApplication(details, request.CaptchaToken,
            HttpContext.Connection.RemoteIpAddress?.ToString()), cancellationToken);
        if (result.IsFailure) return BadRequestFor(result.Error);
        Response.Headers.CacheControl = "no-store";
        return Accepted(HttpContext.ToApiResponse<object?>(null,
            "Check the email inbox for a confirmation link."));
    }

    /// <summary>The link in the confirmation email. The first call answers with the private status token.</summary>
    [HttpPost("confirm"), Consumes("application/json"), EnableRateLimiting("password-reset")]
    [ProducesResponseType<ApiResponse<CenterApplicationStatusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Confirm([FromBody] CenterApplicationTokenRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await tokenValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return ValidationFailure(validation);
        var result = await workflow.ConfirmAsync(request.Token, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return result.IsSuccess ? Ok(HttpContext.ToApiResponse(result.Value)) : BadRequestFor(result.Error);
    }

    /// <summary>The private status link. POST keeps the token out of URLs and access logs of the API.</summary>
    [HttpPost("status"), Consumes("application/json"), EnableRateLimiting("password-reset")]
    [ProducesResponseType<ApiResponse<CenterApplicationStatusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Status([FromBody] CenterApplicationTokenRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await tokenValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return ValidationFailure(validation);
        var result = await workflow.StatusAsync(request.Token, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return result.IsSuccess ? Ok(HttpContext.ToApiResponse(result.Value)) : BadRequestFor(result.Error);
    }

    private BadRequestObjectResult BadRequestFor(Error error) => BadRequest(ApiResponse<object>.Failure(
        [new ApiError(error.Code, error.Message, error.Field)], HttpContext.TraceIdentifier, error.Message));
}

/// <summary>Platform administrators review the applications.</summary>
[ApiController, ApiVersion(1.0), Tags("90 · Platform centers")]
[Authorize(Roles = "PlatformAdmin")]
[Route("api/v{version:apiVersion}/platform/center-applications")]
public sealed class PlatformCenterApplicationsController(
    CenterApplicationWorkflow workflow,
    IValidator<ApproveCenterApplicationRequest> approveValidator,
    IValidator<RejectCenterApplicationRequest> rejectValidator) : CenterControllerBase
{
    /// <summary>
    /// Applications filtered by status (EmailPending, Submitted, Approved, Rejected, Expired) and by center name,
    /// email, contact name or phone prefix. Submitted ones come oldest first, the rest newest first.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<Application.Centers.OrganizationPage<CenterApplicationDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] string? status = null, [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken cancellationToken = default)
    {
        if (page is < 1 or > 1_000_000 || pageSize is < 1 or > 100 || search?.Length > 100)
            return BadRequest(ApiResponse<object>.Failure([new ApiError("invalid_pagination",
                "page must be 1–1000000, pageSize 1–100 and search at most 100 characters.")],
                HttpContext.TraceIdentifier, "Invalid query."));
        CenterApplicationStatus? parsed = null;
        if (status is not null)
        {
            if (!Enum.TryParse<CenterApplicationStatus>(status, true, out var value) || !Enum.IsDefined(value))
                return BadRequest(ApiResponse<object>.Failure([new ApiError("validation_error",
                    "status must be EmailPending, Submitted, Approved, Rejected or Expired.", "status")],
                    HttpContext.TraceIdentifier, "Invalid query."));
            parsed = value;
        }
        return Ok(HttpContext.ToApiResponse(
            await workflow.ListAsync(parsed, search, page, pageSize, cancellationToken)));
    }

    [HttpGet("counts")]
    [ProducesResponseType<ApiResponse<CenterApplicationCountsDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Counts(CancellationToken cancellationToken) =>
        Ok(HttpContext.ToApiResponse(await workflow.CountsAsync(cancellationToken)));

    [HttpGet("{applicationId:guid}")]
    [ProducesResponseType<ApiResponse<CenterApplicationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid applicationId, CancellationToken cancellationToken)
    {
        var result = await workflow.GetAsync(applicationId, cancellationToken);
        return result.IsSuccess ? Ok(HttpContext.ToApiResponse(result.Value)) : Fail(result.Error);
    }

    /// <summary>
    /// Creates the center from the legal details staff checked, already approved, and invites the applicant as its
    /// owner. <c>invitationSent</c> is false when the invitation could not go out; the center still exists.
    /// </summary>
    [HttpPost("{applicationId:guid}/approve"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<ApproveCenterApplicationResult>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Approve(Guid applicationId, [FromBody] ApproveCenterApplicationRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await approveValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return ValidationFailure(validation);
        if (!TryGetUserId(out var reviewerId)) return AuthenticationFailure();
        var result = await workflow.ApproveAsync(new ApproveCenterApplication(applicationId, reviewerId,
            request.LegalName, request.DisplayName, request.TaxCode, request.BusinessRegistrationNumber,
            request.Address, request.ContactPhone), cancellationToken);
        return result.IsSuccess
            ? Ok(HttpContext.ToApiResponse(result.Value, "Application approved."))
            : Fail(result.Error);
    }

    [HttpPost("{applicationId:guid}/reject"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<CenterApplicationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(Guid applicationId, [FromBody] RejectCenterApplicationRequest request,
        CancellationToken cancellationToken)
    {
        var validation = await rejectValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid) return ValidationFailure(validation);
        if (!TryGetUserId(out var reviewerId)) return AuthenticationFailure();
        var result = await workflow.RejectAsync(applicationId, reviewerId, request.Reason, cancellationToken);
        return result.IsSuccess
            ? Ok(HttpContext.ToApiResponse(result.Value, "Application rejected."))
            : Fail(result.Error);
    }

    private IActionResult Fail(Error error)
    {
        var response = ApiResponse<object>.Failure([new ApiError(error.Code, error.Message, error.Field)],
            HttpContext.TraceIdentifier, error.Message);
        if (error == CenterApplicationErrors.NotFound) return NotFound(response);
        // Already reviewed by someone else, or a duplicate tax code: 409. An email that cannot own a center: 422.
        if (error == CenterApplicationErrors.NotAwaitingReview ||
            error == Application.Centers.CenterErrors.TaxCodeAlreadyExists) return Conflict(response);
        return UnprocessableEntity(response);
    }
}
