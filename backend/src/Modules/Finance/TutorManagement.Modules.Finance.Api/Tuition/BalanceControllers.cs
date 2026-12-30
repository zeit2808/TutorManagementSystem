using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Contracts.Tuition;
using TutorManagement.Modules.IdentityAccess.Contracts.Authorization;
using TutorManagement.SharedKernel.Primitives;
using TutorManagement.WebApi.Extensions;
using TutorManagement.WebApi.Responses;

namespace TutorManagement.Modules.Finance.Api.Tuition;

public abstract class BalanceControllerBase : TuitionControllerBase
{
    protected IActionResult? InvalidHistoryQuery(string kind, DateOnly? from, DateOnly? to, int page, int pageSize) =>
        !IsValidPage(page, pageSize) ? InvalidQuery("page must be 1–1000000 and pageSize 1–100.", "page")
        : !BalanceHistoryQuery.IsValidKind(kind) ? InvalidQuery("kind must be All, Money, Tuition or Refunds.", "kind")
        : from > to || to == DateOnly.MaxValue ? InvalidQuery("to must be on or after from.", "to")
        : null;

    protected IActionResult CreatedRefund(Result<RefundDto> result) => result.IsSuccess
        ? StatusCode(StatusCodes.Status201Created, HttpContext.ToApiResponse(result.Value, "Refund requested."))
        : Failure(result.Error);
}

/// <summary>Student balances for the center (docs/SO-DU-HOC-SINH-KE-HOACH.md): history, money paid ahead and refunds.</summary>
[ApiController, ApiVersion(1.0), Tags("16 · Tuition")]
[Route("api/v{version:apiVersion}/centers/{centerId:guid}")]
[Authorize(Policy = CenterAccessPolicyNames.Member)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
public sealed class StudentBalanceController(BalanceHistoryQuery history, PaymentIntentWorkflow intents, RefundWorkflow refunds)
    : BalanceControllerBase
{
    private static readonly string[] RefundFilters = ["All", "Requested", "Approved", "Done"];

    /// <summary>kind: All, Money (in, void, merge), Tuition (charged, given back) or Refunds. Newest first.</summary>
    [HttpGet("students/{studentId:guid}/balance")]
    [ProducesResponseType<ApiResponse<BalanceHistoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> History(Guid centerId, Guid studentId, [FromQuery] string kind = "All",
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25, CancellationToken token = default)
    {
        if (IsTeacher()) return Forbidden();
        return InvalidHistoryQuery(kind, from, to, page, pageSize)
            ?? Done(await history.ForCenterAsync(centerId, studentId, kind, from, to, page, pageSize, token));
    }

    /// <summary>The QR code for money paid ahead; what the student owes is paid first.</summary>
    [EnableRateLimiting("payment-intent"), HttpPost("students/{studentId:guid}/top-ups"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<PaymentIntentDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> TopUp(Guid centerId, Guid studentId, [FromBody] CreateTopUpRequest request, CancellationToken token)
    {
        if (IsTeacher()) return Forbidden();
        if (!TryGetActor(out var actor)) return InvalidIdentity();
        return Created(await intents.CreateTopUpForCenterAsync(centerId, studentId, request.Amount, actor, token));
    }

    /// <summary>Holds the amount until the owner approves or rejects it.</summary>
    [EnableRateLimiting("payment-intent"), HttpPost("students/{studentId:guid}/refunds"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestRefund(Guid centerId, Guid studentId, [FromBody] CreateRefundRequest request,
        CancellationToken token)
    {
        if (IsTeacher()) return Forbidden();
        if (!TryGetActor(out var actor)) return InvalidIdentity();
        return CreatedRefund(await refunds.CreateForCenterAsync(centerId, studentId, Input(request), actor, token));
    }

    /// <summary>status: All, Requested, Approved or Done (paid, rejected, withdrawn). Newest first.</summary>
    [HttpGet("refunds")]
    [ProducesResponseType<ApiResponse<TuitionPage<RefundDto>>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refunds(Guid centerId, [FromQuery] string status = "All", [FromQuery] Guid? studentId = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default)
    {
        if (IsTeacher()) return Forbidden();
        if (!IsValidPage(page, pageSize)) return InvalidQuery("page must be 1–1000000 and pageSize 1–100.", "page");
        if (!RefundFilters.Contains(status)) return InvalidQuery("status must be All, Requested, Approved or Done.", "status");
        return Ok(HttpContext.ToApiResponse(await refunds.ListAsync(centerId, status, studentId, page, pageSize, token)));
    }

    /// <summary>Owner only.</summary>
    [HttpPost("refunds/{refundId:guid}/approve")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Approve(Guid centerId, Guid refundId, CancellationToken token) =>
        IsTeacher() ? Forbidden() : TryGetActor(out var actor)
            ? Done(await refunds.ApproveAsync(centerId, refundId, actor, IsOwner(), token)) : InvalidIdentity();

    /// <summary>Owner only. The money goes back to the balance.</summary>
    [HttpPost("refunds/{refundId:guid}/reject"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(Guid centerId, Guid refundId, [FromBody] RejectRefundRequest request, CancellationToken token) =>
        IsTeacher() ? Forbidden() : TryGetActor(out var actor)
            ? Done(await refunds.RejectAsync(centerId, refundId, request.Reason, actor, IsOwner(), token)) : InvalidIdentity();

    /// <summary>Before approval by anyone who sees tuition; afterwards by the owner, who confirms that nothing was sent.</summary>
    [HttpPost("refunds/{refundId:guid}/withdraw"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Withdraw(Guid centerId, Guid refundId, [FromBody] WithdrawRefundRequest request,
        CancellationToken token) =>
        IsTeacher() ? Forbidden() : TryGetActor(out var actor)
            ? Done(await refunds.WithdrawAsync(centerId, refundId, request.Reason, request.ConfirmNotTransferred, actor, IsOwner(), token))
            : InvalidIdentity();

    /// <summary>Owner only: the parent's full account and the QR code to send the money, while the refund is approved.</summary>
    [HttpGet("refunds/{refundId:guid}/transfer")]
    [ProducesResponseType<ApiResponse<RefundTransferDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Transfer(Guid centerId, Guid refundId, CancellationToken token) =>
        IsTeacher() ? Forbidden() : Done(await refunds.TransferAsync(centerId, refundId, IsOwner(), token));

    /// <summary>Owner only, with the password: the money was handed over.</summary>
    [EnableRateLimiting("password-authenticated"), HttpPost("refunds/{refundId:guid}/paid"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Paid(Guid centerId, Guid refundId, [FromBody] ConfirmRefundPaidRequest request, CancellationToken token)
    {
        if (IsTeacher()) return Forbidden();
        if (!TryGetActor(out var actor)) return InvalidIdentity();
        var origin = new RequestOrigin(HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString(), HttpContext.TraceIdentifier);
        return Done(await refunds.ConfirmPaidAsync(centerId, refundId, request.PaidOn, request.Note, request.CurrentPassword, actor,
            IsOwner(), origin, token));
    }
}

/// <summary>The signed-in student's own balance; studentId is a profile from <c>GET me/tuition</c>.</summary>
[ApiController, ApiVersion(1.0), Tags("16 · Tuition")]
[Route("api/v{version:apiVersion}/me/tuition/students/{studentId:guid}")]
[Authorize(Roles = "Student")]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ApiResponse<object>>(StatusCodes.Status422UnprocessableEntity)]
public sealed class MyBalanceController(BalanceHistoryQuery history, PaymentIntentWorkflow intents, RefundWorkflow refunds)
    : BalanceControllerBase
{
    /// <summary>The same lines the center sees, without staff names, notes and bank references.</summary>
    [HttpGet("balance")]
    [ProducesResponseType<ApiResponse<BalanceHistoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> History(Guid studentId, [FromQuery] string kind = "All", [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default)
    {
        if (!TryGetActor(out var userId)) return InvalidIdentity();
        return InvalidHistoryQuery(kind, from, to, page, pageSize)
            ?? Done(await history.ForStudentAsync(userId, studentId, kind, from, to, page, pageSize, token));
    }

    [EnableRateLimiting("payment-intent"), HttpPost("top-ups"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<PaymentIntentDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> TopUp(Guid studentId, [FromBody] CreateTopUpRequest request, CancellationToken token) =>
        TryGetActor(out var userId)
            ? Created(await intents.CreateTopUpForStudentAsync(userId, studentId, request.Amount, token)) : InvalidIdentity();

    [HttpGet("refunds")]
    [ProducesResponseType<ApiResponse<TuitionPage<RefundDto>>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refunds(Guid studentId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default)
    {
        if (!TryGetActor(out var userId)) return InvalidIdentity();
        return IsValidPage(page, pageSize) ? Done(await refunds.ListForStudentAsync(userId, studentId, page, pageSize, token))
            : InvalidQuery("page must be 1–1000000 and pageSize 1–100.", "page");
    }

    [EnableRateLimiting("payment-intent"), HttpPost("refunds"), Consumes("application/json")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> RequestRefund(Guid studentId, [FromBody] CreateRefundRequest request, CancellationToken token) =>
        TryGetActor(out var userId)
            ? CreatedRefund(await refunds.CreateForStudentAsync(userId, studentId, Input(request), token)) : InvalidIdentity();

    /// <summary>Only while nobody has approved it.</summary>
    [HttpPost("refunds/{refundId:guid}/withdraw")]
    [ProducesResponseType<ApiResponse<RefundDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Withdraw(Guid studentId, Guid refundId, CancellationToken token) =>
        TryGetActor(out var userId)
            ? Done(await refunds.WithdrawForStudentAsync(userId, studentId, refundId, token)) : InvalidIdentity();
}
