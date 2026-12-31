namespace TutorManagement.Modules.Finance.Application.Tuition;

// DTOs are classes with settable members: the XML formatter needs a parameterless constructor for nested types.

public sealed class TuitionPage<T>
{
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
    public List<T> Items { get; set; } = [];
}

public sealed class ChargeDto
{
    public Guid Id { get; set; }
    public Guid ClassId { get; set; }
    public string ClassCode { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    /// <summary>1-based cycle number of the class ("Kỳ 3").</summary>
    public int CycleNumber { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long MonthlyFee { get; set; }
    public long ListAmount { get; set; }
    public long DiscountAmount { get; set; }
    public long Amount { get; set; }
    public long Paid { get; set; }
    public long Remaining { get; set; }
    public DateOnly DueDate { get; set; }
    /// <summary>Paid, Partial, Unpaid or Overdue.</summary>
    public string Status { get; set; } = string.Empty;
    public int? JoinSessions { get; set; }
    public int? PeriodSessions { get; set; }
    public DateOnly? EndedOn { get; set; }
    public int? EndedSessionsAttended { get; set; }
    public int? EndedSessionsTotal { get; set; }
    public long? EndedValue { get; set; }
    public long WaivedAmount { get; set; }
    public DateTimeOffset? RemindedAtUtc { get; set; }
    /// <summary>H18: sessions of this cycle the student missed or the center did not hold.</summary>
    public List<MissedSessionDto> Missed { get; set; } = [];
    public int BilledSessions { get; set; }
    /// <summary>Suggested reduction per missed session: (amount before reduction) ÷ billed sessions, rounded to 1,000đ.</summary>
    public long PerSessionAmount { get; set; }
    public long AdjustmentAmount { get; set; }
    public int? AdjustmentSessions { get; set; }
    public string? AdjustmentReason { get; set; }
    public DateTimeOffset? AdjustedAtUtc { get; set; }
    public string? AdjustedByName { get; set; }
    /// <summary>H20: what was paid and kept when the student left mid-cycle, before any credit given back.</summary>
    public long KeptOnLeaving { get; set; }
    /// <summary>Kept money for sessions not attended: the amount suggested to give back.</summary>
    public long SuggestedLeavingCredit { get; set; }
    public long LeavingCredit { get; set; }
    public string? LeavingCreditReason { get; set; }
    public DateTimeOffset? LeavingCreditAtUtc { get; set; }
    public string? LeavingCreditByName { get; set; }
}

public sealed class MissedSessionDto
{
    public Guid SessionId { get; set; }
    public DateTimeOffset StartUtc { get; set; }
    /// <summary>ExcusedAbsent, UnexcusedAbsent (the student) or Cancelled, NotHeld (the center).</summary>
    public string Kind { get; set; } = string.Empty;
    public string? Reason { get; set; }
    /// <summary>Cancelled / not held and a makeup session was scheduled for it.</summary>
    public bool HasMakeup { get; set; }
}

public sealed class ReceiptLineDto
{
    public Guid ChargeId { get; set; }
    public string ClassCode { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public int CycleNumber { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public long Amount { get; set; }
}

public sealed class ReceiptDto
{
    public Guid Id { get; set; }
    public int Number { get; set; }
    public string NumberText { get; set; } = string.Empty;
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public string? PayerName { get; set; }
    /// <summary>Manual, or Auto when the bank feed booked it.</summary>
    public string Source { get; set; } = "Manual";
    /// <summary>The bank transfer it records; after a void the transfer is back in the queue to be assigned again.</summary>
    public Guid? BankTransactionId { get; set; }
    /// <summary>Cash or BankTransfer.</summary>
    public string Method { get; set; } = string.Empty;
    public long Amount { get; set; }
    public long Allocated { get; set; }
    /// <summary>Part kept as the student's credit.</summary>
    public long Credit { get; set; }
    /// <summary>Set aside for refunds not paid out yet.</summary>
    public long Held { get; set; }
    public long Refunded { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? CreatedByName { get; set; }
    public DateTimeOffset? VoidedAtUtc { get; set; }
    public string? VoidedByName { get; set; }
    public string? VoidReason { get; set; }
    public List<ReceiptLineDto> Lines { get; set; } = [];
}

public sealed class DiscountDto
{
    public Guid Id { get; set; }
    public Guid StudentId { get; set; }
    public Guid ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    /// <summary>Percent or Amount.</summary>
    public string Kind { get; set; } = string.Empty;
    public long Value { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? CreatedByName { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class StudentClassCycleDto
{
    public Guid ClassId { get; set; }
    public string ClassCode { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public bool Active { get; set; }
    /// <summary>The cycle running today (null before the class starts).</summary>
    public DateOnly? CurrentPeriodStart { get; set; }
    public DateOnly? CurrentPeriodEnd { get; set; }
    public DateOnly? NextPeriodStart { get; set; }
    /// <summary>Price of the running cycle, which lasts <see cref="TermMonths"/> months.</summary>
    public long? MonthlyFee { get; set; }
    public int? TermMonths { get; set; }
}

public sealed class BankAccountDto
{
    public string BankBin { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
}

public sealed class StudentTuitionDto
{
    public Guid CenterId { get; set; }
    public string CenterName { get; set; } = string.Empty;
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public string? ParentName { get; set; }
    public string? ParentPhone { get; set; }
    public bool HasAccount { get; set; }
    public long Owed { get; set; }
    public long Overdue { get; set; }
    /// <summary>Balance that can pay tuition or be refunded.</summary>
    public long Credit { get; set; }
    /// <summary>Balance set aside for refunds in progress.</summary>
    public long Held { get; set; }
    /// <summary>VietQR transfer content for this student ("HS000123 HOC PHI").</summary>
    public string TransferContent { get; set; } = string.Empty;
    public BankAccountDto? Bank { get; set; }
    /// <summary>Center views only: transfers book themselves, so staff cannot record one by hand.</summary>
    public bool TransfersAreAutomatic { get; set; }
    public List<StudentClassCycleDto> Classes { get; set; } = [];
    public List<ChargeDto> Charges { get; set; } = [];
    public List<ReceiptDto> Receipts { get; set; } = [];
    public List<DiscountDto> Discounts { get; set; } = [];
}

/// <summary>A QR code ready to show: <c>qrPayload</c> is the EMVCo text the client draws as the code.</summary>
public sealed class PaymentIntentDto
{
    public Guid Id { get; set; }
    public Guid StudentId { get; set; }
    public string Code { get; set; } = string.Empty;
    public long Amount { get; set; }
    public string TransferContent { get; set; } = string.Empty;
    public string QrPayload { get; set; } = string.Empty;
    public BankAccountDto Bank { get; set; } = new();
    /// <summary>Charges, or TopUp for money paid ahead.</summary>
    public string Purpose { get; set; } = string.Empty;
    public List<Guid> ChargeIds { get; set; } = [];
    public DateTimeOffset ExpiresAtUtc { get; set; }
}

public sealed class ClassFeeHistoryDto
{
    /// <summary>Price of one cycle, which lasts <see cref="TermMonths"/> months.</summary>
    public long MonthlyFee { get; set; }
    public int TermMonths { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? CreatedByName { get; set; }
}

public sealed class ClassFeeRowDto
{
    public Guid ClassId { get; set; }
    public string ClassCode { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    /// <summary>Fee of the cycle running today, or the latest fee before the class starts.</summary>
    public long? CurrentFee { get; set; }
    public int? CurrentTermMonths { get; set; }
    /// <summary>A newer fee that starts with the next cycle.</summary>
    public long? NextFee { get; set; }
    public int? NextTermMonths { get; set; }
    public DateOnly? NextFeeFrom { get; set; }
    public DateOnly? FirstSessionDate { get; set; }
    public DateOnly? CurrentPeriodStart { get; set; }
    public DateOnly? CurrentPeriodEnd { get; set; }
    public int ActiveStudents { get; set; }
    public long CurrentCycleBilled { get; set; }
    public long CurrentCyclePaid { get; set; }
    /// <summary>H19: the running cycle's fee can still be corrected.</summary>
    public bool CanCorrectCurrentFee { get; set; }
    /// <summary>Why it cannot: the error code setting it would return.</summary>
    public string? CorrectionBlock { get; set; }
    public List<ClassFeeHistoryDto> History { get; set; } = [];
}

/// <summary>What setting a class fee would do, before anything is saved (H19).</summary>
public sealed class ClassFeePreviewDto
{
    public Guid ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public long MonthlyFee { get; set; }
    public int TermMonths { get; set; }
    /// <summary>Fee of the running cycle after the change; null when the class has not started.</summary>
    public long? CurrentFee { get; set; }
    public int? CurrentTermMonths { get; set; }
    /// <summary>First day of the first cycle billed at this fee; null when the class has not started.</summary>
    public DateOnly? AppliesFrom { get; set; }
    public DateOnly? CurrentPeriodStart { get; set; }
    public DateOnly? CurrentPeriodEnd { get; set; }
    /// <summary>
    /// The last session scheduled in the running cycle. Joining mid-cycle is billed by the sessions scheduled, so a
    /// timetable shorter than the cycle makes that share wrong.
    /// </summary>
    public DateOnly? LastSessionInPeriod { get; set; }
    /// <summary>A different fee or cycle length that starts later.</summary>
    public long? NextFee { get; set; }
    public int? NextTermMonths { get; set; }
    public DateOnly? NextFeeFrom { get; set; }
    public int ActiveStudents { get; set; }
    public long TotalBefore { get; set; }
    public long TotalAfter { get; set; }
    /// <summary>Charges of the running cycle that would be created or changed.</summary>
    public List<ClassFeePreviewChargeDto> Charges { get; set; } = [];
}

public sealed class ClassFeePreviewChargeDto
{
    public Guid StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    /// <summary>Null for a charge that does not exist yet.</summary>
    public long? AmountBefore { get; set; }
    public long Amount { get; set; }
    public long DiscountAmount { get; set; }
    public int? JoinSessions { get; set; }
    public int? PeriodSessions { get; set; }
    public DateOnly DueDate { get; set; }
    public bool Overdue { get; set; }
}

public sealed class TuitionSummaryDto
{
    public long Owed { get; set; }
    public long Overdue { get; set; }
    public int OverdueStudents { get; set; }
    public int UnpaidCharges { get; set; }
    public long CollectedThisMonth { get; set; }
    public long Credit { get; set; }
    /// <summary>Set aside for refunds in progress.</summary>
    public long Held { get; set; }
    public long RefundedThisMonth { get; set; }
    public int ClassesWithoutFee { get; set; }
    public DateOnly Today { get; set; }
}

public sealed class FinanceSettingsDto
{
    public string? BankBin { get; set; }
    public string? BankAccountNumber { get; set; }
    public string? BankAccountName { get; set; }
    public int DueDays { get; set; }
    public bool EmailReminders { get; set; }
    public int DefaultTermMonths { get; set; }
    public int Version { get; set; }
}

public sealed class MyTuitionDto
{
    public List<StudentTuitionDto> Centers { get; set; } = [];
}
