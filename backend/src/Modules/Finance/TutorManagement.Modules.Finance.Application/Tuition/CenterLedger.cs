using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Tuition;

/// <summary>
/// Everything tuition knows about one center, loaded at once: Academics facts (classes, sessions, enrollments,
/// students) and the finance rows. <see cref="Sync"/> bills the cycles that have started (docs/HOC-PHI.md).
/// Load it inside the center guard before changing anything.
/// </summary>
public sealed class CenterLedger
{
    private readonly Dictionary<Guid, TuitionStudentRow> _students;
    private readonly Dictionary<Guid, TuitionEnrollmentRow> _enrollmentsById;
    private readonly ILookup<Guid, TuitionSessionRow> _sessions;
    private readonly ILookup<Guid, TuitionMissedSessionRow> _missed;
    private readonly ILookup<Guid, TuitionAbsenceRow> _absences;
    private readonly List<ClassBillingAnchor> _newAnchors = [];
    private readonly List<TuitionCharge> _newCharges = [];

    private CenterLedger(Guid centerId, IReadOnlyList<TuitionClassRow> classes, List<ClassFee> fees,
        IReadOnlyList<ClassBillingAnchor> anchors, IReadOnlyList<TuitionSessionRow> sessions,
        IReadOnlyList<TuitionEnrollmentRow> enrollments, IReadOnlyList<TuitionStudentRow> students,
        IReadOnlyList<TuitionMissedSessionRow> missed, IReadOnlyList<TuitionAbsenceRow> absences,
        List<TuitionCharge> charges, List<TuitionDiscount> discounts, List<Receipt> receipts, FinanceSettings settings)
    {
        CenterId = centerId;
        Classes = classes.ToDictionary(x => x.Id);
        Fees = fees;
        Anchors = anchors.ToDictionary(x => x.ClassId, x => x.AnchorDate);
        _sessions = sessions.OrderBy(x => x.StartUtc).ToLookup(x => x.ClassId);
        Enrollments = enrollments;
        _enrollmentsById = enrollments.ToDictionary(x => x.Id);
        _students = students.ToDictionary(x => x.Id);
        _missed = missed.OrderBy(x => x.StartUtc).ToLookup(x => x.ClassId);
        _absences = absences.OrderBy(x => x.StartUtc).ToLookup(x => x.EnrollmentId);
        Charges = charges;
        Discounts = discounts;
        Receipts = receipts;
        Settings = settings;
    }

    public Guid CenterId { get; }
    public IReadOnlyDictionary<Guid, TuitionClassRow> Classes { get; }
    public List<ClassFee> Fees { get; }
    public Dictionary<Guid, DateOnly> Anchors { get; }
    public IReadOnlyList<TuitionEnrollmentRow> Enrollments { get; }
    public List<TuitionCharge> Charges { get; }
    public List<TuitionDiscount> Discounts { get; }
    public List<Receipt> Receipts { get; }
    public FinanceSettings Settings { get; }
    public IReadOnlyList<ClassBillingAnchor> NewAnchors => _newAnchors;
    public IReadOnlyList<TuitionCharge> NewCharges => _newCharges;

    /// <summary>
    /// True once this ledger changed money or ownership on a loaded row: spread or released money, voided a receipt,
    /// closed a cycle early or moved rows to a merged profile. With <see cref="NewAnchors"/> and
    /// <see cref="NewCharges"/> it says whether a sync has something to save, without asking the change tracker, so
    /// read-only screens can load untracked (R5 step 2).
    /// </summary>
    public bool Changed { get; private set; }

    /// <summary>
    /// Set for a ledger loaded by <see cref="LoadStudentAsync"/>: it holds only this student's rows (and those of the
    /// profiles merged into them), so it can take money for them but must never be shown as the whole center.
    /// </summary>
    public Guid? ScopeStudentId { get; private set; }

    /// <summary>
    /// A sync of a one-student ledger wanted to change rows other students share (a class's first billing anchor)
    /// or to move rows between profiles after a merge: redo the work under the center guard instead.
    /// </summary>
    public bool LeftScope => ScopeStudentId.HasValue && (_newAnchors.Count > 0 || _moved);

    private bool _moved;

    public static async Task<CenterLedger> LoadAsync(Guid centerId, ITuitionStore store, ITuitionAcademicsReader reader,
        CancellationToken token)
    {
        var classes = await reader.ListClassesAsync(centerId, token);
        var fees = await store.ListFeesAsync(centerId, token);
        // Every class, not only billed ones: setting a first fee bills the running cycle in the same call.
        var billed = classes.Select(x => x.Id).ToArray();
        var sessions = billed.Length == 0 ? [] : await reader.ListSessionsAsync(centerId, billed, token);
        var enrollments = await reader.ListEnrollmentsAsync(centerId, classes.Select(x => x.Id).ToArray(), token);
        var students = await reader.ListStudentsAsync(centerId, token);
        var missed = billed.Length == 0 ? [] : await reader.ListMissedSessionsAsync(centerId, billed, token);
        var absences = billed.Length == 0 ? [] : await reader.ListAbsencesAsync(centerId, billed, token);
        return new CenterLedger(centerId, classes, [.. fees], await store.ListAnchorsAsync(centerId, token), sessions,
            enrollments, students, missed, absences, [.. await store.ListChargesAsync(centerId, token)],
            [.. await store.ListDiscountsAsync(centerId, token)], [.. await store.ListReceiptsAsync(centerId, token)],
            await store.FindSettingsAsync(centerId, token) ?? FinanceSettings.Default(centerId));
    }

    /// <summary>
    /// R5 step 4: what a payment for one student needs, without the rest of the center. Classes, fees, anchors and the
    /// student list are small and loaded whole (so <see cref="Resolve"/> works); enrollments, sessions, charges,
    /// discounts and receipts only for <paramref name="studentId"/> and the profiles merged into them. Missed sessions
    /// and absences are left out (they only feed screens). Load it inside the student guard of the same student.
    /// Null if <paramref name="studentId"/> is no longer the profile its rows belong to (merged meanwhile).
    /// </summary>
    public static async Task<CenterLedger?> LoadStudentAsync(Guid centerId, Guid studentId, ITuitionStore store,
        ITuitionAcademicsReader reader, CancellationToken token)
    {
        var students = await reader.ListStudentsAsync(centerId, token);
        var byId = students.ToDictionary(x => x.Id);
        if (Resolve(byId, studentId) != studentId) return null;
        var profiles = students.Where(x => Resolve(byId, x.Id) == studentId).Select(x => x.Id).Append(studentId)
            .Distinct().ToArray();
        var classes = await reader.ListClassesAsync(centerId, token);
        var enrollments = await reader.ListEnrollmentsOfStudentsAsync(centerId, profiles, token);
        var classIds = enrollments.Select(x => x.ClassId).Distinct().ToArray();
        var sessions = classIds.Length == 0 ? [] : await reader.ListSessionsAsync(centerId, classIds, token);
        var ledger = new CenterLedger(centerId, classes, [.. await store.ListFeesAsync(centerId, token)],
            await store.ListAnchorsAsync(centerId, token), sessions, enrollments, students, [], [],
            [.. await store.ListChargesOfStudentsAsync(centerId, profiles, enrollments.Select(x => x.Id).ToArray(), token)],
            [.. await store.ListDiscountsOfStudentsAsync(centerId, profiles, token)],
            [.. await store.ListReceiptsOfStudentsAsync(centerId, profiles, token)],
            await store.FindSettingsAsync(centerId, token) ?? FinanceSettings.Default(centerId));
        ledger.ScopeStudentId = studentId;
        return ledger;
    }

    public TuitionStudentRow? FindStudent(Guid studentId) => _students.GetValueOrDefault(studentId);

    public IEnumerable<TuitionStudentRow> Students => _students.Values;

    /// <summary>The profile that a merged profile now lives in (M3), or the profile itself.</summary>
    public Guid Resolve(Guid studentId) => Resolve(_students, studentId);

    /// <summary>The same, over a student list loaded outside a ledger.</summary>
    public static Guid Resolve(IReadOnlyDictionary<Guid, TuitionStudentRow> students, Guid studentId)
    {
        var current = studentId;
        for (var hop = 0; hop < 10 && students.TryGetValue(current, out var row) && row.MergedIntoStudentId is { } next; hop++)
            current = next;
        return current;
    }

    public IReadOnlyList<ClassFee> FeeHistory(Guid classId) => Fees.Where(x => x.ClassId == classId).ToArray();

    public IEnumerable<TuitionSessionRow> SessionsOf(Guid classId) => _sessions[classId];

    /// <summary>
    /// H18: the sessions of a charge's cycle the student did not get — their own absences on submitted sheets and
    /// sessions the center cancelled or did not hold — shown so the center can decide on a reduction.
    /// </summary>
    public IReadOnlyList<MissedSessionDto> MissedFor(TuitionCharge charge)
    {
        if (!_enrollmentsById.TryGetValue(charge.EnrollmentId, out var enrollment)) return [];
        // H21: a student who came back in this cycle has their earlier absences on the charge that is still open.
        if (charge.EndedOn is not null && Charges.Any(x => x.Id != charge.Id && x.CycleIndex == charge.CycleIndex &&
                x.ClassId == charge.ClassId && x.StudentId == charge.StudentId &&
                _enrollmentsById.TryGetValue(x.EnrollmentId, out var later) && later.EnrolledAtUtc >= enrollment.WithdrawnAtUtc)) return [];
        var stays = EarlierSpells(enrollment, charge.CycleIndex).Select(x => _enrollmentsById[x.EnrollmentId]).Append(enrollment);
        var items = stays.SelectMany(stay =>
        {
            bool InCycle(DateTimeOffset start)
            {
                var day = FinanceTime.LocalDate(start);
                return day >= charge.PeriodStart && day <= charge.PeriodEnd && start >= stay.EnrolledAtUtc &&
                    start < (stay.WithdrawnAtUtc ?? DateTimeOffset.MaxValue);
            }
            return _absences[stay.Id].Where(x => InCycle(x.StartUtc))
                .Select(x => new MissedSessionDto { SessionId = x.SessionId, StartUtc = x.StartUtc, Kind = x.Mark })
                .Concat(_missed[charge.ClassId].Where(x => InCycle(x.StartUtc)).Select(x => new MissedSessionDto
                {
                    SessionId = x.SessionId, StartUtc = x.StartUtc, Kind = x.Kind, Reason = x.Reason, HasMakeup = x.HasMakeup
                }));
        });
        return items.OrderBy(x => x.StartUtc).ToArray();
    }

    /// <summary>Sessions of the cycle this student was billed for (the divisor of the per-session suggestion).</summary>
    public int BilledSessions(TuitionCharge charge)
    {
        if (charge.JoinSessions is { } joined) return joined;
        return InWindow(SessionsOf(charge.ClassId), charge.PeriodStart, charge.PeriodEnd).Length;
    }

    // ---------------- money ----------------

    /// <summary>
    /// What live receipts have spread over each charge, built once (R5 step 1, docs/DO-TOC-DO-HOC-PHI.md): summing every
    /// receipt again for each charge made screens cost charges × receipts. Kept exact by the only ways money moves:
    /// <see cref="Spread"/> and <see cref="ReleaseExcess"/> adjust it, <see cref="VoidReceipt"/> takes a receipt out,
    /// and a receipt added to <see cref="Receipts"/> rebuilds it on the next read.
    /// </summary>
    private Dictionary<Guid, long> Paid
    {
        get
        {
            if (_paid is not null && _paidReceiptCount == Receipts.Count) return _paid;
            var paid = new Dictionary<Guid, long>();
            foreach (var line in Receipts.Where(x => !x.IsVoided).SelectMany(x => x.Allocations))
                paid[line.ChargeId] = paid.GetValueOrDefault(line.ChargeId) + line.Amount;
            _paidReceiptCount = Receipts.Count;
            return _paid = paid;
        }
    }

    private Dictionary<Guid, long>? _paid;
    private int _paidReceiptCount;

    public long PaidFor(Guid chargeId) => Paid.GetValueOrDefault(chargeId);

    private void AddPaid(Guid chargeId, long amount)
    {
        if (amount == 0) return;
        Changed = true;
        var paid = Paid;
        paid[chargeId] = paid.GetValueOrDefault(chargeId) + amount;
    }

    /// <summary>Voids a receipt of this ledger; its money stops counting towards the charges it paid.</summary>
    public void VoidReceipt(Receipt receipt, string reason, Guid actorId, DateTimeOffset now)
    {
        var paid = Paid;
        receipt.Void(reason, actorId, now);
        Changed = true;
        foreach (var line in receipt.Allocations)
            paid[line.ChargeId] = paid.GetValueOrDefault(line.ChargeId) - line.Amount;
    }

    /// <summary>The charge with this id, from an index rebuilt whenever billing has added charges.</summary>
    public TuitionCharge? FindCharge(Guid chargeId)
    {
        if (_chargeIndex is null || _chargeIndex.Count != Charges.Count) _chargeIndex = Charges.ToDictionary(x => x.Id);
        return _chargeIndex.GetValueOrDefault(chargeId);
    }

    private Dictionary<Guid, TuitionCharge>? _chargeIndex;

    public long Remaining(TuitionCharge charge) => Math.Max(0, charge.Amount - PaidFor(charge.Id));

    public long CreditOf(Guid studentId) =>
        Receipts.Where(x => x.StudentId == studentId && !x.IsVoided).Sum(x => x.Unallocated);

    public IEnumerable<TuitionCharge> OpenCharges(Guid studentId) => Charges
        .Where(x => x.StudentId == studentId && Remaining(x) > 0)
        .OrderBy(x => x.PeriodStart).ThenBy(x => x.DueDate).ThenBy(x => x.CreatedAtUtc);

    /// <summary>H11: spreads one receipt over the student's open charges, the chosen ones first, then the oldest.</summary>
    public void Spread(Receipt receipt, IReadOnlyList<Guid> firstChargeIds, DateTimeOffset now)
    {
        var open = OpenCharges(receipt.StudentId).ToList();
        var ordered = firstChargeIds.Select(id => open.FirstOrDefault(x => x.Id == id)).OfType<TuitionCharge>()
            .Concat(open.Where(x => !firstChargeIds.Contains(x.Id)));
        foreach (var charge in ordered)
        {
            if (receipt.Unallocated <= 0) break;
            AddPaid(charge.Id, receipt.Allocate(charge.Id, Remaining(charge), now));
        }
    }

    /// <summary>H11: credit left on older receipts pays charges billed later.</summary>
    public void SpreadCredit(Guid studentId, DateTimeOffset now)
    {
        foreach (var receipt in Receipts.Where(x => x.StudentId == studentId && x.Unallocated > 0)
                     .OrderBy(x => x.ReceivedOn).ThenBy(x => x.Number))
            Spread(receipt, [], now);
    }

    /// <summary>A charge now costs less than was spread over it: give the excess back as credit (newest money first).</summary>
    public void ReleaseExcess(TuitionCharge charge, BalanceCause cause, string? reason, Guid? actorId, DateTimeOffset now)
    {
        var excess = PaidFor(charge.Id) - charge.Amount;
        foreach (var receipt in Receipts.Where(x => !x.IsVoided && x.Allocations.Any(a => a.ChargeId == charge.Id))
                     .OrderByDescending(x => x.ReceivedOn).ThenByDescending(x => x.Number))
        {
            if (excess <= 0) break;
            var released = receipt.Release(charge.Id, excess, cause, reason, actorId, now);
            AddPaid(charge.Id, -released);
            excess -= released;
        }
    }

    public string ChargeStatus(TuitionCharge charge, DateOnly today)
    {
        var paid = PaidFor(charge.Id);
        if (paid >= charge.Amount) return "Paid";
        if (today > charge.DueDate) return "Overdue";
        return paid > 0 ? "Partial" : "Unpaid";
    }

    // ---------------- billing ----------------

    /// <summary>
    /// Bills every cycle that has started, closes the cycle a student left in (H7), follows merged profiles and then
    /// spreads available credit. Idempotent: an existing (enrollment, cycle) is never billed twice.
    /// </summary>
    public void Sync(DateOnly today, DateTimeOffset now)
    {
        var touched = new HashSet<Guid>();
        // Charges per enrollment, looked up for every (enrollment, cycle): scanning all charges each time cost
        // enrollments × cycles × charges (R5 step 1).
        var byEnrollment = Charges.GroupBy(x => x.EnrollmentId).ToDictionary(x => x.Key, x => x.ToList());
        // A one-student ledger leaves classes the student is not in to the center-wide sync.
        var classIds = Fees.Select(x => x.ClassId).Distinct()
            .Where(classId => !ScopeStudentId.HasValue || Enrollments.Any(x => x.ClassId == classId));
        foreach (var classId in classIds)
        {
            var sessions = SessionsOf(classId).ToArray();
            if (!Anchors.TryGetValue(classId, out var anchor))
            {
                if (sessions.Length == 0 || FinanceTime.LocalDate(sessions[0].StartUtc) > today) continue;
                anchor = FinanceTime.LocalDate(sessions[0].StartUtc);
                Anchors[classId] = anchor;
                _newAnchors.Add(ClassBillingAnchor.Create(CenterId, classId, anchor, now));
            }
            var cycles = ClassCycles.Until(anchor, FeeHistory(classId), today);
            // Oldest first: a student who left and came back has the earlier part closed before the new one is billed (H21).
            foreach (var enrollment in Enrollments.Where(x => x.ClassId == classId).OrderBy(x => x.EnrolledAtUtc))
                SyncEnrollment(enrollment, sessions, anchor, cycles, today, now, touched, byEnrollment);
        }

        foreach (var charge in Charges)
        {
            var enrollment = _enrollmentsById.GetValueOrDefault(charge.EnrollmentId);
            var owner = Resolve(enrollment?.StudentId ?? charge.StudentId);
            if (owner != charge.StudentId) { charge.MoveToStudent(owner); touched.Add(owner); Changed = _moved = true; }
        }
        foreach (var receipt in Receipts)
        {
            var owner = Resolve(receipt.StudentId);
            if (owner != receipt.StudentId) { receipt.MoveToStudent(owner, now); touched.Add(owner); Changed = _moved = true; }
        }
        foreach (var discount in Discounts)
        {
            var owner = Resolve(discount.StudentId);
            if (owner != discount.StudentId) { discount.MoveToStudent(owner); Changed = _moved = true; }
        }
        foreach (var studentId in touched.Concat(Receipts.Where(x => x.Unallocated > 0).Select(x => x.StudentId)).Distinct())
            SpreadCredit(studentId, now);
        // Whatever paid a charge this sync has just billed came from the balance: nobody has handed over money since.
        PaidFromBalance = [.. _newCharges.Select(x => (Charge: x, Amount: PaidFor(x.Id))).Where(x => x.Amount > 0)];
    }

    /// <summary>M8: new charges the last <see cref="Sync"/> paid from the student's balance, and how much.</summary>
    public IReadOnlyList<(TuitionCharge Charge, long Amount)> PaidFromBalance { get; private set; } = [];

    /// <summary>Charges of the cycle running today for a class.</summary>
    public TuitionCharge[] CurrentCharges(Guid classId, DateOnly today) => CurrentCycle(classId, today) is { } cycle
        ? Charges.Where(x => x.ClassId == classId && x.PeriodStart == cycle.Start).ToArray() : [];

    /// <summary>H19: why the running cycle's fee cannot be corrected, or null when it can.</summary>
    public Error? CorrectionBlock(Guid classId, DateOnly today)
    {
        if (CurrentCycle(classId, today)?.Fee is null) return TuitionErrors.CycleNotRunning;
        var charges = CurrentCharges(classId, today);
        if (charges.Any(x => PaidFor(x.Id) > 0)) return TuitionErrors.CyclePaid;
        return charges.Any(x => x.EndedOn is null && x.AdjustmentAmount > 0) ? TuitionErrors.CycleReduced : null;
    }

    /// <summary>
    /// H3: the fee and cycle length from the next cycle on, or from the running cycle when it is the class's first fee.
    /// Rows take effect on the first day of a cycle, never inside one, so a billed cycle keeps its length. Replaces a
    /// change that was set for later. Returns the rows to store.
    /// </summary>
    public IReadOnlyList<ClassFee> ChangeFee(Guid classId, long monthlyFee, int termMonths, Guid actorId, DateOnly today,
        DateTimeOffset now)
    {
        var history = FeeHistory(classId);
        var latest = ClassFee.Latest(history);
        var from = CurrentCycle(classId, today) is not { } cycle ? today
            : cycle.Fee is null ? cycle.Start : cycle.End.AddDays(1);
        if (latest is not null && latest.Is(monthlyFee, termMonths) &&
            ClassFee.ForCycle(history, from, from)!.Is(monthlyFee, termMonths)) return [];
        var rows = new List<ClassFee> { ClassFee.Create(CenterId, classId, monthlyFee, from, actorId, now, termMonths) };
        if (latest is not null && latest.EffectiveFrom > from)
            rows.Add(ClassFee.Create(CenterId, classId, monthlyFee, latest.EffectiveFrom, actorId, now, termMonths));
        Fees.AddRange(rows);
        return rows;
    }

    /// <summary>
    /// H19: the running cycle was billed at a fee, or for a length, entered wrong. Adds fee rows (history is never
    /// edited) so this cycle uses the right one, and rewrites its open charges. A different fee already set for later
    /// stays. Charges of students who left owe nothing and are left alone. Call after <see cref="Sync"/> and only when
    /// <see cref="CorrectionBlock"/> is null, then sync again; returns the rows to store and the charges changed.
    /// </summary>
    public Result<(IReadOnlyList<ClassFee> Fees, IReadOnlyList<TuitionCharge> Charges)> CorrectCurrentFee(Guid classId,
        long monthlyFee, int termMonths, Guid actorId, DateOnly today, DateTimeOffset now)
    {
        var before = CurrentCycle(classId, today);
        if (before?.Fee is not { } wrong) throw new InvalidOperationException("No running cycle with a fee.");
        if (wrong.Is(monthlyFee, termMonths)) return Changes([], []);
        var charges = CurrentCharges(classId, today).Where(x => x.EndedOn is null).ToArray();
        var history = FeeHistory(classId);
        var rows = new List<ClassFee> { ClassFee.Create(CenterId, classId, monthlyFee, before.Start, actorId, now, termMonths) };
        // Rows dated inside this cycle or later that repeat the wrong fee would bring it back in a later cycle.
        foreach (var day in history.Where(x => x.EffectiveFrom > before.Start).Select(x => x.EffectiveFrom).Distinct())
            if (ClassFee.ForCycle(history, day, day)!.Is(wrong.MonthlyFee, wrong.TermMonths))
                rows.Add(ClassFee.Create(CenterId, classId, monthlyFee, day, actorId, now, termMonths));
        var cycles = ClassCycles.Until(Anchors[classId], [.. history, .. rows], today);
        // A shorter cycle that is already over would leave students who joined after it with a charge for nothing.
        if (cycles[^1].Index != before.Index)
            return Result<(IReadOnlyList<ClassFee>, IReadOnlyList<TuitionCharge>)>.Failure(TuitionErrors.CycleTooShort);

        Fees.AddRange(rows);
        var end = cycles[^1].End;
        var window = InWindow(SessionsOf(classId), before.Start, end);
        foreach (var charge in charges)
        {
            var (join, whole) = (charge.JoinSessions, charge.PeriodSessions);
            if (end != charge.PeriodEnd)
            {
                var enrollment = _enrollmentsById[charge.EnrollmentId];
                var part = Math.Min(window.Length, window.Count(x => x.StartUtc >= enrollment.EnrolledAtUtc) +
                    AttendedBefore(EarlierSpells(enrollment, charge.CycleIndex)));
                join = part < window.Length ? part : null;
                whole = part < window.Length ? window.Length : null;
            }
            charge.CorrectFee(monthlyFee, end, join, whole,
                Discounts.Where(x => x.StudentId == charge.StudentId && x.ClassId == classId));
        }
        foreach (var studentId in charges.Select(x => x.StudentId).Distinct()) SpreadCredit(studentId, now);
        Changed = true;
        return Changes(rows, charges);

        static Result<(IReadOnlyList<ClassFee> Fees, IReadOnlyList<TuitionCharge> Charges)> Changes(
            IReadOnlyList<ClassFee> fees, IReadOnlyList<TuitionCharge> charges) =>
            Result<(IReadOnlyList<ClassFee>, IReadOnlyList<TuitionCharge>)>.Success((fees, charges));
    }

    private void SyncEnrollment(TuitionEnrollmentRow enrollment, TuitionSessionRow[] sessions, DateOnly anchor,
        IReadOnlyList<ClassCycle> cycles, DateOnly today, DateTimeOffset now, HashSet<Guid> touched,
        Dictionary<Guid, List<TuitionCharge>> byEnrollment)
    {
        if (!byEnrollment.TryGetValue(enrollment.Id, out var billed)) byEnrollment[enrollment.Id] = billed = [];
        var studentId = Resolve(enrollment.StudentId);
        var own = sessions.Where(x => x.StartUtc >= enrollment.EnrolledAtUtc).ToArray();
        if (own.Length == 0) return;
        // Left before their first session: never billed. If a charge was already made when they joined, it is closed below.
        if (enrollment.WithdrawnAtUtc is { } left && own[0].StartUtc >= left && billed.Count == 0) return;
        // Billing starts the day the student joins (or the class starts), so a mid-cycle join is billed at once.
        var joinedOn = FinanceTime.LocalDate(enrollment.EnrolledAtUtc);
        var startDay = joinedOn > anchor ? joinedOn : anchor;
        if (startDay > today) return;
        var lastDay = enrollment.WithdrawnAtUtc is { } withdrawn && FinanceTime.LocalDate(withdrawn) < today
            ? FinanceTime.LocalDate(withdrawn) : today;
        foreach (var (index, start, end, fee) in cycles.Where(x => x.End >= startDay && x.Start <= lastDay))
        {
            if (fee is null) continue;                   // no fee yet for this cycle
            if (billed.Exists(x => x.CycleIndex == index)) continue;
            var window = InWindow(sessions, start, end);
            if (window.Length == 0) continue;            // H6: nothing taught in this cycle
            var part = window.Count(x => x.StartUtc >= enrollment.EnrolledAtUtc);
            if (part == 0) continue;
            var earlier = EarlierSpells(enrollment, index);
            if (earlier.Any(x => x.EndedOn is null)) continue;   // the cycle is already due in full from before they left
            part = Math.Min(window.Length, part + AttendedBefore(earlier));
            var joined = part < window.Length;
            var dueBase = joined && joinedOn > start ? joinedOn : start;
            // Coming back is no extension: the cycle stays due when it first was.
            var due = earlier.Length > 0 ? earlier.Min(x => x.DueDate) : dueBase.AddDays(Settings.DueDays);
            var charge = TuitionCharge.Create(CenterId, enrollment.ClassId, studentId, enrollment.Id, index, start, end,
                fee.MonthlyFee, joined ? part : null, joined ? window.Length : null,
                Discounts.Where(x => x.StudentId == studentId && x.ClassId == enrollment.ClassId),
                due, now);
            Charges.Add(charge);
            billed.Add(charge);
            _newCharges.Add(charge);
            touched.Add(studentId);
            MoveKeptMoney(earlier, charge, studentId, now);
        }

        if (enrollment.WithdrawnAtUtc is not { } leftAt) return;
        var leftOn = FinanceTime.LocalDate(leftAt);
        var current = billed.FirstOrDefault(x => x.EndedOn is null &&
            x.PeriodStart <= leftOn && x.PeriodEnd >= leftOn);
        if (current is null) return;
        var mine = InWindow(sessions, current.PeriodStart, current.PeriodEnd)
            .Where(x => x.StartUtc >= enrollment.EnrolledAtUtc).ToArray();
        var attended = mine.Count(x => x.StartUtc < leftAt);
        if (attended >= mine.Length) return;             // the whole cycle was taught: the month is due in full
        var before = AttendedBefore(EarlierSpells(enrollment, current.CycleIndex));
        current.EndEarly(leftOn, attended + before, mine.Length + before, PaidFor(current.Id));
        Changed = true;
        touched.Add(studentId);
    }

    /// <summary>
    /// H21: charges of the same class cycle from earlier enrollments of this student, who left and came back. Coming
    /// back continues the cycle: it is billed for the sessions attended before leaving plus those from now on.
    /// </summary>
    private TuitionCharge[] EarlierSpells(TuitionEnrollmentRow enrollment, int cycleIndex)
    {
        _enrollmentsByStudent ??= Enrollments.ToLookup(x => (x.ClassId, Resolve(x.StudentId)));
        var ids = _enrollmentsByStudent[(enrollment.ClassId, Resolve(enrollment.StudentId))]
            .Where(x => x.Id != enrollment.Id && x.WithdrawnAtUtc <= enrollment.EnrolledAtUtc).Select(x => x.Id).ToHashSet();
        return ids.Count == 0 ? [] : Charges.Where(x => x.CycleIndex == cycleIndex && ids.Contains(x.EnrollmentId)).ToArray();
    }

    private ILookup<(Guid ClassId, Guid StudentId), TuitionEnrollmentRow>? _enrollmentsByStudent;

    /// <summary>Each ended charge already counts the sessions of the ones before it.</summary>
    private static int AttendedBefore(TuitionCharge[] earlier) =>
        earlier.Length == 0 ? 0 : earlier.Max(x => x.EndedSessionsAttended ?? 0);

    /// <summary>H21: what was kept when the student left pays the new charge first; anything above it stays kept (H7).</summary>
    private void MoveKeptMoney(TuitionCharge[] earlier, TuitionCharge charge, Guid studentId, DateTimeOffset now)
    {
        foreach (var old in earlier)
        {
            var amount = Math.Min(old.Amount, Remaining(charge));
            if (amount <= 0) continue;
            old.MoveKeptToRejoin(amount);
            ReleaseExcess(old, BalanceCause.Rejoin, null, null, now);
            foreach (var receipt in Receipts.Where(x => Resolve(x.StudentId) == studentId && !x.IsVoided && x.Unallocated > 0)
                         .OrderBy(x => x.ReceivedOn).ThenBy(x => x.Number))
                if (Remaining(charge) is > 0 and var due) AddPaid(charge.Id, receipt.Allocate(charge.Id, due, now));
            Changed = true;
        }
    }

    public static TuitionSessionRow[] InWindow(IEnumerable<TuitionSessionRow> sessions, DateOnly start, DateOnly end) =>
        sessions.Where(x =>
        {
            var day = FinanceTime.LocalDate(x.StartUtc);
            return day >= start && day <= end;
        }).ToArray();

    /// <summary>The cycle running today for a class, or null before its first session.</summary>
    public ClassCycle? CurrentCycle(Guid classId, DateOnly today) =>
        FirstSessionDate(classId) is { } anchor && anchor <= today
            ? ClassCycles.Until(anchor, FeeHistory(classId), today)[^1] : null;

    /// <summary>The first cycle after today billed at a different price or length than the running one, if one is set.</summary>
    public ClassCycle? NextChange(Guid classId, DateOnly today)
    {
        if (CurrentCycle(classId, today) is not { Fee: { } current } cycle || FirstSessionDate(classId) is not { } anchor) return null;
        var history = FeeHistory(classId);
        var last = history.Max(x => x.EffectiveFrom);
        // The last change takes effect at the first cycle that starts on or after its date: at most one cycle later.
        return ClassCycles.Until(anchor, history, (last > cycle.End ? last : cycle.End).AddMonths(TuitionMath.Terms[^1]))
            .FirstOrDefault(x => x.Index > cycle.Index && !x.Fee!.Is(current.MonthlyFee, current.TermMonths));
    }

    public DateOnly? FirstSessionDate(Guid classId) => Anchors.TryGetValue(classId, out var anchor) ? anchor
        : SessionsOf(classId).Select(x => (DateOnly?)FinanceTime.LocalDate(x.StartUtc)).FirstOrDefault();
}
