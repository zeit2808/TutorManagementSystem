using TutorManagement.Modules.Finance.Application.Payments;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.IdentityAccess.Contracts.Authentication;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

/// <summary>
/// Q3: voiding a receipt makes recorded money disappear, so it asks for the password again and tells every owner.
/// The email is queued with the change: there is no voided receipt without it.
/// </summary>
public sealed class ReceiptVoiding(TuitionWorkflow workflow, ITuitionStore store, ICenterMemberDirectory members,
    IPasswordReauthenticator reauthenticator)
{
    public async Task<Result<ReceiptDto>> VoidAsync(Guid centerId, Guid receiptId, string? reason, string? currentPassword,
        Guid actorId, RequestOrigin origin, CancellationToken token)
    {
        var rejected = OwnerAlerts.Reject(await reauthenticator.VerifyAsync(actorId, currentPassword ?? string.Empty,
            origin.ClientIp, origin.UserAgent, origin.TraceId, token));
        if (rejected is not null) return Result<ReceiptDto>.Failure(rejected);
        return await workflow.VoidReceiptAsync(centerId, receiptId, reason, actorId, token, (receipt, student, now) =>
        {
            var number = Receipt.FormatNumber(receipt.Number);
            var how = receipt.Method == PaymentMethod.Cash ? "tiền mặt" : "chuyển khoản";
            return OwnerAlerts.QueueAsync(store, members, centerId, actorId,
                $"Biên lai {number} đã bị huỷ: {TuitionReminders.Money(receipt.Amount)}",
                "Một biên lai học phí vừa bị huỷ. Số tiền này không còn được tính cho học sinh.",
                [$"Biên lai: {number}, {how}, nhận ngày {receipt.ReceivedOn:dd/MM/yyyy}", $"Học sinh: {student}",
                 $"Số tiền: {TuitionReminders.Money(receipt.Amount)}", $"Lý do: {reason!.Trim()}"],
                "hỏi lại người huỷ và kiểm tiền thật, rồi xem Học phí → Biên lai.", now, token);
        });
    }
}
