namespace TutorManagement.Modules.Finance.Contracts.Tuition;

/// <summary>
/// Price of one cycle in VND (multiple of 1,000); <c>termMonths</c> (1, 2, 3, 6 or 12) is how long a cycle lasts, by
/// default as before or, for a first fee, the center's setting. Applies from the next cycle; the first fee also covers the running one.
/// <c>correctCurrentCycle</c> fixes a fee entered wrong: the running cycle is billed again at this fee, only while
/// nothing of it has been collected.
/// </summary>
public sealed record SetClassFeeRequest(long MonthlyFee, bool CorrectCurrentCycle = false, int? TermMonths = null);

/// <summary>
/// Money received from one student. <c>chargeIds</c> are paid first, then the oldest open charges; anything left is
/// credit. <c>requestId</c> makes a retried submit record one receipt.
/// </summary>
public sealed record RecordPaymentRequest(long Amount, string Method, Guid RequestId, DateOnly? ReceivedOn = null, string? PayerName = null,
    string? Note = null, IReadOnlyList<Guid>? ChargeIds = null);

/// <summary>The QR code covers these open charges, or every open charge when empty. The amount comes from the ledger.</summary>
public sealed record CreatePaymentIntentRequest(IReadOnlyList<Guid>? ChargeIds = null);

/// <summary>Money paid ahead: 10,000–20,000,000 VND, a multiple of 1,000. What is owed is paid first.</summary>
public sealed record CreateTopUpRequest(long Amount);

/// <summary>
/// Give unused balance back. <c>method</c> is Cash or BankTransfer; a transfer needs the parent's account, which is stored
/// encrypted. <c>requestId</c> makes a retried submit one request.
/// </summary>
public sealed record CreateRefundRequest(long Amount, string Method, string Reason, Guid RequestId, string? BankBin = null,
    string? AccountNumber = null, string? AccountName = null);

public sealed record ApproveRefundRequest(string CurrentPassword);

public sealed record RejectRefundRequest(string Reason);

/// <summary>After approval only the owner can withdraw, and <c>confirmNotTransferred</c> must be true.</summary>
public sealed record WithdrawRefundRequest(string Reason, bool ConfirmNotTransferred = false);

public sealed record ConfirmRefundPaidRequest(DateOnly PaidOn, string CurrentPassword, string? Note = null);

/// <summary>Needs the password of whoever voids it; every owner is emailed.</summary>
public sealed record VoidReceiptRequest(string Reason, string CurrentPassword);

/// <summary>Kind: Percent (value 1–100) or Amount (VND). Applies to cycles starting between fromDate and toDate.</summary>
public sealed record AddDiscountRequest(Guid ClassId, string Kind, long Value, DateOnly FromDate, DateOnly? ToDate,
    string Reason);

/// <summary>H18: reduce one cycle for missed sessions; amount 0 removes the reduction.</summary>
public sealed record AdjustChargeRequest(long Amount, int? Sessions, string? Reason);

/// <summary>H20: the student left mid-cycle; give back part of what was kept as credit. Amount 0 takes it back.</summary>
public sealed record LeavingCreditRequest(long Amount, string? Reason);

/// <summary>
/// Changing the bank account (D7) is owner only and needs <c>currentPassword</c>; due days, reminders and
/// <c>defaultTermMonths</c> (offered for a class's first fee; null keeps it) do not.
/// </summary>
public sealed record UpdateFinanceSettingsRequest(string? BankBin, string? BankAccountNumber, string? BankAccountName,
    int DueDays, bool EmailReminders, int ExpectedVersion, string? CurrentPassword = null,
    int? DefaultTermMonths = null);
