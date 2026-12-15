namespace Crashlens.Core;

public enum ChangeKind { Driver, Update }

/// <summary>Something that changed the system: a new kernel driver or an installed Windows update.</summary>
public sealed record ChangeEvent(DateTime Time, ChangeKind Kind, string Name);

/// <summary>A change after which crashes became clearly more frequent.</summary>
public sealed record ChangeSuspect(DateTime Day, IReadOnlyList<ChangeEvent> Changes, int Before, int After, double RateRatio, double P);

/// <summary>
/// Tests whether crashes became more frequent after a change. For each day with changes, crashes in the
/// window before and after are compared with a one-sided exact binomial test (the conditional test for two
/// Poisson rates); p-values are Bonferroni-corrected for the number of days tested. Correlation, not proof.
/// </summary>
public static class ChangeCorrelation
{
    public const int WindowDays = 14;
    public const int MinAfter = 3;
    public const double Alpha = 0.05;

    public static List<ChangeSuspect> Find(IReadOnlyList<CrashEvent> crashes, IReadOnlyList<ChangeEvent> changes,
                                           DateTime historyStart, DateTime now)
    {
        // A forced power-off is a reaction to a freeze, not a separate failure; count real incidents only.
        var times = crashes.Where(c => c.Kind is CrashKind.BlueScreen or CrashKind.SuddenReset)
                           .Select(c => c.Time).OrderBy(t => t).ToList();
        var days = changes.Where(c => c.Time >= historyStart && c.Time <= now)
                          .GroupBy(c => c.Time.Date).OrderBy(g => g.Key).ToList();

        var tested = new List<(DateTime Day, List<ChangeEvent> Items, int A, int B, double Ta, double Tb, double P)>();
        foreach (var g in days)
        {
            var at = g.Min(c => c.Time);
            var from = Max(historyStart, at.AddDays(-WindowDays));
            var to = Min(now, at.AddDays(WindowDays));
            double ta = (at - from).TotalDays, tb = (to - at).TotalDays;
            if (ta < 3 || tb < 3) continue; // too little time on one side to compare
            int a = times.Count(t => t >= from && t < at);
            int b = times.Count(t => t > at && t <= to);
            int n = a + b;
            if (n == 0) continue;
            tested.Add((g.Key, g.ToList(), a, b, ta, tb, BinomialUpperTail(n, b, tb / (ta + tb))));
        }

        int m = tested.Count;
        return tested
            .Select(x => new ChangeSuspect(x.Day, x.Items, x.A, x.B,
                RateRatio: (x.B / x.Tb) / Math.Max(x.A, 0.5) * x.Ta, // a=0 → continuity 0.5 to keep it finite
                P: Math.Min(1, x.P * m)))
            .Where(s => s.After >= MinAfter && s.P < Alpha && s.RateRatio > 1)
            .OrderBy(s => s.P)
            .ToList();
    }

    /// <summary>P(X ≥ k) for X ~ Binomial(n, p).</summary>
    public static double BinomialUpperTail(int n, int k, double p)
    {
        if (k <= 0) return 1;
        if (k > n) return 0;
        double sum = 0;
        for (int i = k; i <= n; i++)
            sum += Math.Exp(LogChoose(n, i) + i * Math.Log(p) + (n - i) * Math.Log(1 - p));
        return Math.Min(1, sum);
    }

    private static double LogChoose(int n, int k)
    {
        double r = 0;
        for (int i = 1; i <= k; i++) r += Math.Log(n - k + i) - Math.Log(i);
        return r;
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
