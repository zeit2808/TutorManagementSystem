namespace TutorManagement.Modules.Finance.Domain.Tuition;

/// <summary>Money and calendar rules shared by tuition (decisions H4, H7, H16 in docs/HOC-PHI.md).</summary>
public static class TuitionMath
{
    /// <summary>Largest fee of one cycle (100 million VND).</summary>
    public const long MaxFee = 100_000_000;

    /// <summary>H16: amounts are VND rounded to the nearest 1,000 (half away from zero).</summary>
    public static long RoundToThousand(decimal value) =>
        (long)Math.Round(value / 1000m, MidpointRounding.AwayFromZero) * 1000;

    /// <summary>fee × part ÷ whole, rounded to 1,000đ. A whole of zero gives zero.</summary>
    public static long Prorate(long fee, int part, int whole)
    {
        if (fee < 0 || part < 0 || whole < 0) throw new ArgumentOutOfRangeException(nameof(fee));
        if (whole == 0 || part == 0) return 0;
        if (part >= whole) return fee;
        return RoundToThousand(fee * (decimal)part / whole);
    }

    /// <summary>H4: the lengths, in months, a class's cycle may have.</summary>
    public static readonly IReadOnlyList<int> Terms = [1, 2, 3, 6, 12];

    public static bool IsValidTerm(int months) => Terms.Contains(months);

    public static bool IsValidFee(long fee) => fee is >= 0 and <= MaxFee && fee % 1000 == 0;
}
