using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

public static class TuitionErrors
{
    public static readonly Error NotFound = new("tuition_not_found", "The class, student, receipt or discount was not found.");
    public static readonly Error InvalidFee = new("validation_error",
        "monthlyFee must be 0–100,000,000 VND and a multiple of 1,000.", "monthlyFee");
    public static readonly Error InvalidPayment = new("validation_error",
        "amount must be positive, method Cash or BankTransfer, payerName ≤ 150 and note ≤ 300 characters.", "amount");
    public static readonly Error RequestIdRequired = new("validation_error",
        "requestId is required, so that a retried submit is not booked twice.", "requestId");
    public static readonly Error InvalidReceivedOn = new("validation_error",
        "receivedOn cannot be in the future or more than a year back.", "receivedOn");
    public static readonly Error InvalidDiscount = new("validation_error",
        "Percent 1–100 or an amount that is a multiple of 1,000; toDate on or after fromDate; reason 3–300 characters.",
        "value");
    public static readonly Error InvalidReason = new("validation_error", "A reason of 3–300 characters is required.", "reason");
    public static readonly Error InvalidSettings = new("validation_error",
        "Give all three bank fields (6-digit BIN, 4–20 letter/digit account, name 2–100) or none; dueDays 0–60.",
        "bankBin");
    public static readonly Error InvalidCharges = new("validation_error",
        "chargeIds must be open charges of this student.", "chargeIds");
    public static readonly Error InvalidAdjustment = new("validation_error",
        "amount must be 0 or a multiple of 1,000 not above the cycle's amount; sessions 0–100; reason 3–300 characters.",
        "amount");
    public static readonly Error ChargeEnded = new("tuition_charge_ended",
        "The student left during this cycle; its amount is already settled.");
    public static readonly Error InvalidTerm = new("validation_error", "termMonths must be 1, 2, 3, 6 or 12.", "termMonths");
    public static readonly Error InvalidDefaultTerm = new("validation_error",
        "defaultTermMonths must be 1, 2, 3, 6 or 12.", "defaultTermMonths");
    public static readonly Error CycleTooShort = new("tuition_cycle_too_short",
        "A cycle of that length would already be over; set it from the next cycle instead.", "termMonths");
    public static readonly Error NotLeft = new("tuition_not_left",
        "The student did not leave during this cycle; there is nothing to give back.");
    public static readonly Error LeavingCreditSpent = new("tuition_leaving_credit_spent",
        "The credit given back was already used for other charges; it can no longer be lowered by that much.", "amount");
    public static readonly Error InvalidLeavingCredit = new("validation_error",
        "amount must be 0, a multiple of 1,000 or everything kept, not above what was kept; reason 3–300 characters.",
        "amount");
    public static readonly Error CycleNotRunning = new("tuition_cycle_not_running",
        "The class has no running cycle with a fee to correct.", "correctCurrentCycle");
    public static readonly Error CyclePaid = new("tuition_cycle_paid",
        "Money was already collected for the running cycle; its fee can no longer be corrected.", "correctCurrentCycle");
    public static readonly Error CycleReduced = new("tuition_cycle_reduced",
        "A charge of the running cycle was reduced for missed sessions; remove the reduction first.", "correctCurrentCycle");
    public static readonly Error StudentUnavailable = new("tuition_student_merged",
        "The profile was merged into another one; record money on the kept profile.");
    public static readonly Error NotEnrolled = new("tuition_not_enrolled", "The student has never been in this class.");
    public static readonly Error BankNotConfigured = new("tuition_bank_not_configured",
        "The center has not set up a bank account for transfers.");
    public static readonly Error NothingToPay = new("tuition_nothing_to_pay", "The student has no open charges.");
    public static readonly Error InvalidTopUp = new("validation_error",
        "amount must be 10,000–20,000,000 VND and a multiple of 1,000.", "amount");
    public static readonly Error ReceiptRefunded = new("receipt_refunded",
        "Part of this receipt is held for a refund or was refunded, so it cannot be voided. Reject or withdraw the refund first.");
    public static readonly Error AlreadyVoided = new("receipt_already_voided", "The receipt is already void.");
    public static readonly Error ConcurrentChange = new("tuition_concurrent_change",
        "Tuition data was changed by another request. Reload and try again.");
    public static readonly Error SettingsVersion = new("tuition_concurrent_change",
        "The settings were changed by another request. Reload and try again.", "expectedVersion");
    public static readonly Error TeacherForbidden = new("tuition_forbidden", "Teachers cannot see tuition.");
    public static readonly Error BankTransferIsAutomatic = new("tuition_bank_transfer_automatic",
        "Bank transfers are booked automatically from SePay for this center; record only cash here.", "method");
    public static readonly Error BankChangeOwnerOnly = new("tuition_bank_owner_only",
        "Only the center owner can change the bank account that receives tuition.", "bankAccountNumber");
}
