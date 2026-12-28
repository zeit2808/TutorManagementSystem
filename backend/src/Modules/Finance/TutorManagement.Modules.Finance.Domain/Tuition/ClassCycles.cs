namespace TutorManagement.Modules.Finance.Domain.Tuition;

/// <summary>One cycle of a class. <see cref="End"/> is its last day, inclusive; <see cref="Fee"/> is null before any fee was set.</summary>
public sealed record ClassCycle(int Index, DateOnly Start, DateOnly End, ClassFee? Fee);

/// <summary>
/// H4: cycles follow each other from the class's first session. Each is as long as the fee it is billed at says
/// (<see cref="ClassFee.TermMonths"/>), one month before any fee was set. Fee rows only ever take effect from the
/// running cycle on, so the cycles already behind never move.
/// </summary>
public static class ClassCycles
{
    /// <summary>
    /// Every cycle that starts on or before <paramref name="day"/>. Months are counted from the anchor each time, which
    /// keeps the 31st on the 31st where the month has one (31/1 → 28/2 → 31/3).
    /// </summary>
    public static IReadOnlyList<ClassCycle> Until(DateOnly anchor, IReadOnlyList<ClassFee> history, DateOnly day)
    {
        var cycles = new List<ClassCycle>();
        var months = 0;
        for (var start = anchor; start <= day; start = anchor.AddMonths(months))
        {
            var fee = ClassFee.ForCycle(history, start, anchor.AddMonths(months + 1).AddDays(-1));
            months += fee?.TermMonths ?? 1;
            cycles.Add(new ClassCycle(cycles.Count, start, anchor.AddMonths(months).AddDays(-1), fee));
        }
        return cycles;
    }
}
