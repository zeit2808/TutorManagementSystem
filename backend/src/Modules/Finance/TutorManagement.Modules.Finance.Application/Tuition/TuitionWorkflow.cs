using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

/// <summary>
/// Center side of tuition (docs/HOC-PHI.md): class fees, charges, receipts, discounts and settings. Every change takes
/// the center guard and brings billing up to date first; reads use <see cref="ReadSyncedAsync"/>.
/// </summary>
public sealed class TuitionWorkflow(ITuitionStore store, ITuitionAcademicsReader reader, IUserDirectory users, IClock clock)
{
    // ---------------- queries ----------------

    public async Task<IReadOnlyList<ClassFeeRowDto>> ListClassFeesAsync(Guid centerId, CancellationToken token)
    {
        var (ledger, today) = await SyncedAsync(centerId, token);
        var names = await users.GetDisplayNamesAsync(ledger.Fees.Select(x => x.CreatedByUserId).Distinct(), token);
        return ledger.Classes.Values
            .Where(x => !x.IsArchived || ledger.Fees.Any(f => f.ClassId == x.Id))
            .Select(x => ClassRow(ledger, x, today, names))
            .OrderBy(x => x.IsArchived).ThenBy(x => x.ClassCode, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<TuitionPage<ChargeDto>> ListChargesAsync(Guid centerId, string? status, Guid? classId,
        Guid? studentId, string? search, int page, int pageSize, CancellationToken token)
    {
        var (ledger, today) = await SyncedAsync(centerId, token);
        var term = search?.Trim();
        var adjusters = await users.GetDisplayNamesAsync(ledger.Charges.Where(x => x.AdjustedByUserId.HasValue)
            .Select(x => x.AdjustedByUserId!.Value).Distinct(), token);
        var items = ledger.Charges
            .Where(x => classId is null || x.ClassId == classId)
            .Where(x => studentId is null || x.StudentId == studentId)
            .Select(x => TuitionViews.Charge(ledger, x, today, adjusters))
            .Where(x => status switch
            {
                "Open" => x.Remaining > 0,
                "Missed" => x.Missed.Count > 0,
                "Overdue" => x.Status == "Overdue",
                "Paid" => x.Status == "Paid",
                _ => true
            })
            .Where(x => string.IsNullOrEmpty(term) || x.StudentName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                x.StudentCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.ClassName.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(x => x.Status == "Paid").ThenBy(x => x.Status != "Overdue")
            .ThenByDescending(x => x.PeriodStart).ThenBy(x => x.StudentName, StringComparer.CurrentCulture)
            .ToArray();
        return new TuitionPage<ChargeDto>
        {
            Page = page, PageSize = pageSize, TotalCount = items.Length,
            Items = items.Skip((page - 1) * pageSize).Take(pageSize).ToList()
        };
    }

    public async Task<TuitionSummaryDto> SummaryAsync(Guid centerId, CancellationToken token)
    {
        var (ledger, today) = await SyncedAsync(centerId, token);
        var charges = ledger.Charges.Select(x => TuitionViews.Charge(ledger, x, today)).ToArray();
        var billedClasses = ledger.Fees.Select(x => x.ClassId).ToHashSet();
        return new TuitionSummaryDto
        {
            Owed = charges.Sum(x => x.Remaining),
            Overdue = charges.Where(x => x.Status == "Overdue").Sum(x => x.Remaining),
            OverdueStudents = charges.Where(x => x.Status == "Overdue").Select(x => x.StudentId).Distinct().Count(),
            UnpaidCharges = charges.Count(x => x.Remaining > 0),
            CollectedThisMonth = ledger.Receipts.Where(x => !x.IsVoided && x.ReceivedOn.Year == today.Year &&
                x.ReceivedOn.Month == today.Month).Sum(x => x.Amount),
            Credit = ledger.Receipts.Sum(x => x.Unallocated),
            ClassesWithoutFee = ledger.Classes.Values.Count(x => !x.IsArchived && !billedClasses.Contains(x.Id) &&
                ledger.Enrollments.Any(e => e.ClassId == x.Id && e.WithdrawnAtUtc is null)),
            Today = today
        };
    }

    public async Task<Result<StudentTuitionDto>> StudentAccountAsync(Guid centerId, Guid studentId, CancellationToken token)
    {
        var (ledger, today) = await SyncedAsync(centerId, token);
        var student = ledger.FindStudent(studentId);
        if (student is null) return Result<StudentTuitionDto>.Failure(TuitionErrors.NotFound);
        var names = await users.GetDisplayNamesAsync(TuitionViews.Actors(ledger), token);
        var centerName = (await reader.ReadCenterNamesAsync([centerId], token)).GetValueOrDefault(centerId) ?? string.Empty;
        return Result<StudentTuitionDto>.Success(TuitionViews.Student(ledger, student, centerName, today, names));
    }

    public async Task<TuitionPage<ReceiptDto>> ListReceiptsAsync(Guid centerId, DateOnly? from, DateOnly? to,
        string? method, string? search, bool includeVoided, int page, int pageSize, CancellationToken token)
    {
        var (ledger, _) = await SyncedAsync(centerId, token);
        var term = search?.Trim();
        var filtered = ledger.Receipts
            .Where(x => includeVoided || !x.IsVoided)
            .Where(x => from is null || x.ReceivedOn >= from)
            .Where(x => to is null || x.ReceivedOn <= to)
            .Where(x => method is null || x.Method.ToString() == method)
            .Where(x =>
            {
                if (string.IsNullOrEmpty(term)) return true;
                var student = ledger.FindStudent(x.StudentId);
                return Domain.Tuition.Receipt.FormatNumber(x.Number).Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (student?.FullName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                    (student?.Code.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (x.PayerName?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false);
            })
            .OrderByDescending(x => x.Number).ToArray();
        var pageItems = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        var names = await users.GetDisplayNamesAsync(pageItems.SelectMany(x =>
            x.VoidedByUserId is { } v ? [x.CreatedByUserId, v] : new[] { x.CreatedByUserId }).Distinct(), token);
        return new TuitionPage<ReceiptDto>
        {
            Page = page, PageSize = pageSize, TotalCount = filtered.Length,
            Items = pageItems.Select(x => TuitionViews.Receipt(ledger, x, names)).ToList()
        };
    }

    public async Task<Result<ReceiptDto>> GetReceiptAsync(Guid centerId, Guid receiptId, CancellationToken token)
    {
        var (ledger, _) = await SyncedAsync(centerId, token);
        var receipt = ledger.Receipts.FirstOrDefault(x => x.Id == receiptId);
        if (receipt is null) return Result<ReceiptDto>.Failure(TuitionErrors.NotFound);
        var names = await users.GetDisplayNamesAsync(TuitionViews.Actors(ledger), token);
        return Result<ReceiptDto>.Success(TuitionViews.Receipt(ledger, receipt, names));
    }

    public async Task<FinanceSettingsDto> GetSettingsAsync(Guid centerId, CancellationToken token) =>
        Settings(await store.FindSettingsAsync(centerId, token) ?? FinanceSettings.Default(centerId));

    // ---------------- commands ----------------

    /// <summary>
    /// H3: a new fee applies from the next cycle; the first fee of a class also covers the running cycle.
    /// H19: <paramref name="correctCurrentCycle"/> bills the running cycle again while nothing of it was collected.
    /// </summary>
    public async Task<Result<ClassFeeRowDto>> SetFeeAsync(Guid centerId, Guid classId, long monthlyFee,
        bool correctCurrentCycle, Guid actorId, CancellationToken token)
    {
        if (!TuitionMath.IsValidFee(monthlyFee)) return Result<ClassFeeRowDto>.Failure(TuitionErrors.InvalidFee);
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        if (!ledger.Classes.TryGetValue(classId, out var cls)) return Result<ClassFeeRowDto>.Failure(TuitionErrors.NotFound);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        var change = ChangeFee(ledger, classId, monthlyFee, correctCurrentCycle, actorId, today, now);
        if (change.IsFailure) return Result<ClassFeeRowDto>.Failure(change.Error);
        foreach (var fee in change.Value.Fees) await store.AddAsync(fee, token);
        if (change.Value.Corrected.Count > 0) await CancelIntentsAsync(centerId, change.Value.Corrected, now, token);
        await PersistAsync(ledger, token);
        await guard.CommitAsync(token);
        var names = await users.GetDisplayNamesAsync(ledger.Fees.Select(x => x.CreatedByUserId).Distinct(), token);
        return Result<ClassFeeRowDto>.Success(ClassRow(ledger, cls, today, names));
    }

    /// <summary>H19: what <see cref="SetFeeAsync"/> would do with the same values, worked out on a snapshot. Saves nothing.</summary>
    public async Task<Result<ClassFeePreviewDto>> PreviewFeeAsync(Guid centerId, Guid classId, long monthlyFee,
        bool correctCurrentCycle, Guid actorId, CancellationToken token)
    {
        if (!TuitionMath.IsValidFee(monthlyFee)) return Result<ClassFeePreviewDto>.Failure(TuitionErrors.InvalidFee);
        store.Detach();
        await using var snapshot = await store.BeginSnapshotAsync(token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        if (!ledger.Classes.TryGetValue(classId, out var cls)) return Result<ClassFeePreviewDto>.Failure(TuitionErrors.NotFound);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        ledger.Sync(today, now);
        var before = ledger.CurrentCharges(classId, today).ToDictionary(x => x.Id, x => x.Amount);
        var change = ChangeFee(ledger, classId, monthlyFee, correctCurrentCycle, actorId, today, now);
        if (change.IsFailure) return Result<ClassFeePreviewDto>.Failure(change.Error);
        var row = ClassRow(ledger, cls, today, new Dictionary<Guid, string>());
        var after = ledger.CurrentCharges(classId, today);
        var items = after.Where(x => !before.TryGetValue(x.Id, out var old) || old != x.Amount).Select(x =>
        {
            var student = ledger.FindStudent(x.StudentId);
            return new ClassFeePreviewChargeDto
            {
                StudentId = x.StudentId, StudentCode = student?.Code ?? string.Empty,
                StudentName = student?.FullName ?? string.Empty,
                AmountBefore = before.TryGetValue(x.Id, out var old) ? old : null, Amount = x.Amount,
                DiscountAmount = x.DiscountAmount, JoinSessions = x.JoinSessions, PeriodSessions = x.PeriodSessions,
                DueDate = x.DueDate, Overdue = ledger.ChargeStatus(x, today) == "Overdue"
            };
        }).OrderBy(x => x.StudentName, StringComparer.CurrentCulture).ToList();
        return Result<ClassFeePreviewDto>.Success(new ClassFeePreviewDto
        {
            ClassId = classId, ClassName = cls.Name, MonthlyFee = monthlyFee,
            CurrentFee = row.CurrentPeriodStart is null ? null : row.CurrentFee,
            AppliesFrom = row.CurrentPeriodStart is null ? null
                : row.CurrentFee == monthlyFee ? row.CurrentPeriodStart : row.CurrentPeriodEnd?.AddDays(1),
            CurrentPeriodStart = row.CurrentPeriodStart, CurrentPeriodEnd = row.CurrentPeriodEnd,
            NextFee = row.NextFee, NextFeeFrom = row.NextFeeFrom, ActiveStudents = row.ActiveStudents,
            TotalBefore = before.Values.Sum(), TotalAfter = after.Sum(x => x.Amount), Charges = items
        });
    }

    private static Result<(IReadOnlyList<ClassFee> Fees, IReadOnlyList<TuitionCharge> Corrected)> ChangeFee(
        CenterLedger ledger, Guid classId, long monthlyFee, bool correctCurrentCycle, Guid actorId, DateOnly today,
        DateTimeOffset now)
    {
        if (correctCurrentCycle)
        {
            // Bill up to today first, so a cycle that started since the last read is corrected too.
            ledger.Sync(today, now);
            return ledger.CorrectionBlock(classId, today) is { } block
                ? Result<(IReadOnlyList<ClassFee>, IReadOnlyList<TuitionCharge>)>.Failure(block)
                : Result<(IReadOnlyList<ClassFee>, IReadOnlyList<TuitionCharge>)>.Success(
                    ledger.CorrectCurrentFee(classId, monthlyFee, actorId, today, now));
        }
        ClassFee[] added = [];
        if (ClassFee.Latest(ledger.FeeHistory(classId))?.MonthlyFee != monthlyFee)
        {
            added = [ClassFee.Create(ledger.CenterId, classId, monthlyFee, today, actorId, now)];
            ledger.Fees.AddRange(added);
        }
        ledger.Sync(today, now);
        return Result<(IReadOnlyList<ClassFee>, IReadOnlyList<TuitionCharge>)>.Success((added, []));
    }

    /// <summary>QR codes made before a correction carry the wrong amount; money sent to them is still recognised.</summary>
    private async Task CancelIntentsAsync(Guid centerId, IReadOnlyList<TuitionCharge> charges, DateTimeOffset now,
        CancellationToken token)
    {
        var ids = charges.Select(x => x.Id).ToHashSet();
        var students = (await store.ListPendingIntentsOfCenterAsync(centerId, token))
            .Where(x => x.ChargeIds.Any(ids.Contains)).Select(x => x.StudentId).Distinct();
        foreach (var studentId in students)
            foreach (var intent in await store.ListPendingPaymentIntentsAsync(centerId, studentId, token))
                if (intent.ChargeIds.Any(ids.Contains)) intent.Cancel(now);
    }

    public async Task<Result<ReceiptDto>> RecordPaymentAsync(Guid centerId, Guid studentId, long amount, string? method,
        DateOnly? receivedOn, string? payerName, string? note, IReadOnlyList<Guid>? chargeIds, Guid? requestId,
        Guid actorId, CancellationToken token)
    {
        if (amount <= 0 || amount > 10 * TuitionMath.MaxFee || !Enum.TryParse<PaymentMethod>(method, false, out var how) ||
            !Enum.IsDefined(how) || !Receipt.IsValidText(payerName, Receipt.MaxPayerLength) ||
            !Receipt.IsValidText(note, Receipt.MaxNoteLength))
            return Result<ReceiptDto>.Failure(TuitionErrors.InvalidPayment);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        var day = receivedOn ?? today;
        if (day > today || day < today.AddDays(-366)) return Result<ReceiptDto>.Failure(TuitionErrors.InvalidReceivedOn);
        // T5/K10: with the bank feed in Auto, transfers book themselves; a hand-written one would count the money twice.
        if (how == PaymentMethod.BankTransfer &&
            (await store.FindProviderConfigAsync(centerId, Domain.Payments.PaymentProvider.Sepay, token))?.Mode ==
            Domain.Payments.PaymentProviderMode.Auto)
            return Result<ReceiptDto>.Failure(TuitionErrors.BankTransferIsAutomatic);

        // R5 step 4: only this student's rows, under their own lock, so payments for different students do not queue
        // behind each other or behind the whole center being loaded. Falls back to the center guard when billing this
        // student would touch shared rows or a merge is still being followed.
        var owner = CenterLedger.Resolve((await reader.ListStudentsAsync(centerId, token)).ToDictionary(x => x.Id), studentId);
        store.Detach();
        await using (var studentGuard = await store.BeginStudentGuardAsync(centerId, owner, token))
        {
            var scoped = await CenterLedger.LoadStudentAsync(centerId, owner, store, reader, token);
            if (scoped is not null)
            {
                scoped.Sync(today, now);
                if (!scoped.LeftScope)
                    return await BookPaymentAsync(scoped, studentGuard, studentId, amount, how, day, payerName, note,
                        chargeIds, requestId, actorId, now, token);
            }
        }

        store.Detach();
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        now = clock.UtcNow;
        ledger.Sync(FinanceTime.LocalDate(now), now);
        return await BookPaymentAsync(ledger, guard, studentId, amount, how, day, payerName, note, chargeIds, requestId,
            actorId, now, token);
    }

    private async Task<Result<ReceiptDto>> BookPaymentAsync(CenterLedger ledger, ITuitionGuard guard, Guid studentId,
        long amount, PaymentMethod how, DateOnly day, string? payerName, string? note, IReadOnlyList<Guid>? chargeIds,
        Guid? requestId, Guid actorId, DateTimeOffset now, CancellationToken token)
    {
        var centerId = ledger.CenterId;
        if (requestId is { } request && ledger.Receipts.FirstOrDefault(x => x.RequestId == request) is { } replay)
        {
            if (replay.StudentId != ledger.Resolve(studentId) || replay.Amount != amount)
                return Result<ReceiptDto>.Failure(TuitionErrors.ConcurrentChange);
            await PersistAsync(ledger, token);
            await guard.CommitAsync(token);
            return Result<ReceiptDto>.Success(await ReceiptViewAsync(ledger, replay, token));
        }
        var student = ledger.FindStudent(studentId);
        if (student is null) return Result<ReceiptDto>.Failure(TuitionErrors.NotFound);
        if (student.MergedIntoStudentId.HasValue) return Result<ReceiptDto>.Failure(TuitionErrors.StudentUnavailable);
        var first = chargeIds?.Distinct().ToArray() ?? [];
        var open = ledger.OpenCharges(studentId).Select(x => x.Id).ToHashSet();
        if (first.Any(id => !open.Contains(id))) return Result<ReceiptDto>.Failure(TuitionErrors.InvalidCharges);

        var number = await store.NextReceiptNumberAsync(centerId, token);
        var receipt = Receipt.Create(centerId, number, studentId, payerName, how, amount, day, note, requestId, actorId, now);
        ledger.Receipts.Add(receipt);
        await store.AddAsync(receipt, token);
        ledger.Spread(receipt, first, now);
        try { await PersistAsync(ledger, token); }
        catch (TuitionPersistenceException) { return Result<ReceiptDto>.Failure(TuitionErrors.ConcurrentChange); }
        await guard.CommitAsync(token);
        return Result<ReceiptDto>.Success(await ReceiptViewAsync(ledger, receipt, token));
    }

    /// <summary>H12: the receipt stays, its money stops counting; other credit of the student is spread again.</summary>
    public async Task<Result<ReceiptDto>> VoidReceiptAsync(Guid centerId, Guid receiptId, string? reason, Guid actorId,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > Receipt.MaxNoteLength)
            return Result<ReceiptDto>.Failure(TuitionErrors.InvalidReason);
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        var now = clock.UtcNow;
        ledger.Sync(FinanceTime.LocalDate(now), now);
        var receipt = ledger.Receipts.FirstOrDefault(x => x.Id == receiptId);
        if (receipt is null) return Result<ReceiptDto>.Failure(TuitionErrors.NotFound);
        if (receipt.IsVoided) return Result<ReceiptDto>.Failure(TuitionErrors.AlreadyVoided);
        ledger.VoidReceipt(receipt, reason, actorId, now);
        ledger.SpreadCredit(receipt.StudentId, now);
        // K16: the transfer is still real money; it goes back to the queue to be assigned again.
        if (receipt.BankTransactionId is { } transfer &&
            await store.FindBankTransactionAsync(transfer, token) is { } bank)
            bank.ReturnAfterVoid();
        await PersistAsync(ledger, token);
        await guard.CommitAsync(token);
        return Result<ReceiptDto>.Success(await ReceiptViewAsync(ledger, receipt, token));
    }

    /// <summary>
    /// H18: the center's own decision to reduce one cycle for missed sessions. If the cycle was already paid, the
    /// reduction becomes credit and pays the next cycle.
    /// </summary>
    public async Task<Result<ChargeDto>> AdjustChargeAsync(Guid centerId, Guid chargeId, long amount, int? sessions,
        string? reason, Guid actorId, CancellationToken token)
    {
        if (amount < 0 || amount % 1000 != 0 || sessions is < 0 or > 100 ||
            (amount > 0 && (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 3 or > TuitionCharge.MaxReasonLength)))
            return Result<ChargeDto>.Failure(TuitionErrors.InvalidAdjustment);
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        ledger.Sync(today, now);
        var charge = ledger.Charges.FirstOrDefault(x => x.Id == chargeId);
        if (charge is null) return Result<ChargeDto>.Failure(TuitionErrors.NotFound);
        if (charge.EndedOn is not null) return Result<ChargeDto>.Failure(TuitionErrors.ChargeEnded);
        if (amount > charge.ListAmount - charge.DiscountAmount) return Result<ChargeDto>.Failure(TuitionErrors.InvalidAdjustment);
        charge.Adjust(amount, sessions, reason, actorId, now);
        ledger.ReleaseExcess(charge);
        ledger.SpreadCredit(charge.StudentId, now);
        await PersistAsync(ledger, token);
        await guard.CommitAsync(token);
        var names = await users.GetDisplayNamesAsync([actorId], token);
        return Result<ChargeDto>.Success(TuitionViews.Charge(ledger, charge, today, names));
    }

    /// <summary>H8: also reprices the student's cycles of that class already billed from <paramref name="fromDate"/>.</summary>
    public async Task<Result<StudentTuitionDto>> AddDiscountAsync(Guid centerId, Guid studentId, Guid classId,
        string? kind, long value, DateOnly fromDate, DateOnly? toDate, string? reason, Guid actorId, CancellationToken token)
    {
        if (!Enum.TryParse<DiscountKind>(kind, false, out var how) || !Enum.IsDefined(how) ||
            !TuitionDiscount.IsValid(how, value, fromDate, toDate, reason))
            return Result<StudentTuitionDto>.Failure(TuitionErrors.InvalidDiscount);
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        ledger.Sync(today, now);
        var student = ledger.FindStudent(studentId);
        if (student is null || !ledger.Classes.ContainsKey(classId)) return Result<StudentTuitionDto>.Failure(TuitionErrors.NotFound);
        if (student.MergedIntoStudentId.HasValue) return Result<StudentTuitionDto>.Failure(TuitionErrors.StudentUnavailable);
        if (!ledger.Enrollments.Any(x => x.ClassId == classId && ledger.Resolve(x.StudentId) == studentId))
            return Result<StudentTuitionDto>.Failure(TuitionErrors.NotEnrolled);

        var discount = TuitionDiscount.Create(centerId, studentId, classId, how, value, fromDate, toDate, reason!, actorId, now);
        ledger.Discounts.Add(discount);
        await store.AddAsync(discount, token);
        var mine = ledger.Discounts.Where(x => x.StudentId == studentId && x.ClassId == classId).ToArray();
        foreach (var charge in ledger.Charges.Where(x => x.StudentId == studentId && x.ClassId == classId &&
                     discount.AppliesTo(x.PeriodStart)))
            if (charge.Reprice(mine)) ledger.ReleaseExcess(charge);
        ledger.SpreadCredit(studentId, now);
        await PersistAsync(ledger, token);
        await guard.CommitAsync(token);
        return await StudentViewAsync(ledger, student, today, token);
    }

    /// <summary>Stops a discount for cycles billed from now on; cycles already billed keep their amount.</summary>
    public async Task<Result<StudentTuitionDto>> RevokeDiscountAsync(Guid centerId, Guid discountId, Guid actorId,
        CancellationToken token)
    {
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        ledger.Sync(today, now);
        var discount = ledger.Discounts.FirstOrDefault(x => x.Id == discountId);
        if (discount is null) return Result<StudentTuitionDto>.Failure(TuitionErrors.NotFound);
        discount.Revoke(actorId, now);
        await PersistAsync(ledger, token);
        await guard.CommitAsync(token);
        var student = ledger.FindStudent(discount.StudentId);
        return student is null ? Result<StudentTuitionDto>.Failure(TuitionErrors.NotFound)
            : await StudentViewAsync(ledger, student, today, token);
    }

    // ---------------- helpers ----------------

    private Task<(CenterLedger Ledger, DateOnly Today)> SyncedAsync(Guid centerId, CancellationToken token) =>
        ReadSyncedAsync(centerId, store, reader, clock, token);

    /// <summary>
    /// The ledger a screen shows, billed up to today. Billing changes something only when a cycle starts or a
    /// payment/merge needs spreading, so a read first syncs a lock-free snapshot in memory; only if that would
    /// change anything does it take the center guard and sync for real. Readers therefore no longer queue
    /// behind each other on the guard, nor write on every page load.
    /// </summary>
    internal static async Task<(CenterLedger Ledger, DateOnly Today)> ReadSyncedAsync(Guid centerId, ITuitionStore store,
        ITuitionAcademicsReader reader, IClock clock, CancellationToken token)
    {
        // Read-only entry point: nothing tracked before it belongs to this call's change check.
        store.Detach();
        var now = clock.UtcNow;
        var today = FinanceTime.LocalDate(now);
        await using (await store.BeginSnapshotAsync(token))
        {
            var snapshot = await CenterLedger.LoadAsync(centerId, store, reader, token);
            snapshot.Sync(today, now);
            // The snapshot is loaded untracked (R5 step 2), so the ledger itself says whether syncing changed anything.
            if (snapshot.NewAnchors.Count == 0 && snapshot.NewCharges.Count == 0 && !snapshot.Changed)
                return (snapshot, today);
        }

        store.Detach();
        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var ledger = await CenterLedger.LoadAsync(centerId, store, reader, token);
        now = clock.UtcNow;
        today = FinanceTime.LocalDate(now);
        ledger.Sync(today, now);
        await PersistAsync(ledger, store, token);
        await guard.CommitAsync(token);
        return (ledger, today);
    }

    internal static async Task PersistAsync(CenterLedger ledger, ITuitionStore store, CancellationToken token)
    {
        foreach (var anchor in ledger.NewAnchors) await store.AddAsync(anchor, token);
        foreach (var charge in ledger.NewCharges) await store.AddAsync(charge, token);
        await store.SaveAsync(token);
    }

    private Task PersistAsync(CenterLedger ledger, CancellationToken token) => PersistAsync(ledger, store, token);

    private async Task<ReceiptDto> ReceiptViewAsync(CenterLedger ledger, Receipt receipt, CancellationToken token)
    {
        var names = await users.GetDisplayNamesAsync(
            receipt.VoidedByUserId is { } v ? [receipt.CreatedByUserId, v] : [receipt.CreatedByUserId], token);
        return TuitionViews.Receipt(ledger, receipt, names);
    }

    private async Task<Result<StudentTuitionDto>> StudentViewAsync(CenterLedger ledger, TuitionStudentRow student,
        DateOnly today, CancellationToken token)
    {
        var names = await users.GetDisplayNamesAsync(TuitionViews.Actors(ledger), token);
        var centerName = (await reader.ReadCenterNamesAsync([ledger.CenterId], token)).GetValueOrDefault(ledger.CenterId) ?? string.Empty;
        return Result<StudentTuitionDto>.Success(TuitionViews.Student(ledger, student, centerName, today, names));
    }

    private static ClassFeeRowDto ClassRow(CenterLedger ledger, TuitionClassRow cls, DateOnly today,
        IReadOnlyDictionary<Guid, string> names)
    {
        var history = ledger.FeeHistory(cls.Id).OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.CreatedAtUtc).ToArray();
        var cycle = ledger.CurrentCycle(cls.Id, today);
        var latest = history.FirstOrDefault();
        var current = cycle is { } c ? ClassFee.ForCycle(history, c.Start, c.End) : latest;
        // The same amount again is not a change (a corrected fee leaves such a row for the next cycle).
        var next = cycle is { } running && latest is not null && latest.EffectiveFrom > running.Start &&
            latest.MonthlyFee != current?.MonthlyFee ? latest : null;
        var block = ledger.CorrectionBlock(cls.Id, today);
        var billed = cycle is { } now ? ledger.Charges.Where(x => x.ClassId == cls.Id && x.PeriodStart == now.Start).ToArray() : [];
        return new ClassFeeRowDto
        {
            ClassId = cls.Id, ClassCode = cls.Code, ClassName = cls.Name, IsArchived = cls.IsArchived,
            CurrentFee = current?.MonthlyFee, NextFee = next?.MonthlyFee, NextFeeFrom = next is null ? null : cycle?.End.AddDays(1),
            FirstSessionDate = ledger.FirstSessionDate(cls.Id), CurrentPeriodStart = cycle?.Start, CurrentPeriodEnd = cycle?.End,
            ActiveStudents = ledger.Enrollments.Count(x => x.ClassId == cls.Id && x.WithdrawnAtUtc is null),
            CurrentCycleBilled = billed.Sum(x => x.Amount), CurrentCyclePaid = billed.Sum(x => Math.Min(x.Amount, ledger.PaidFor(x.Id))),
            CanCorrectCurrentFee = block is null, CorrectionBlock = block?.Code,
            History = history.Select(x => new ClassFeeHistoryDto
            {
                MonthlyFee = x.MonthlyFee, EffectiveFrom = x.EffectiveFrom, CreatedAtUtc = x.CreatedAtUtc,
                CreatedByName = names.GetValueOrDefault(x.CreatedByUserId)
            }).ToList()
        };
    }

    internal static FinanceSettingsDto Settings(FinanceSettings x) => new()
    {
        BankBin = x.BankBin, BankAccountNumber = x.BankAccountNumber, BankAccountName = x.BankAccountName,
        DueDays = x.DueDays, EmailReminders = x.EmailReminders, Version = x.Version
    };
}
