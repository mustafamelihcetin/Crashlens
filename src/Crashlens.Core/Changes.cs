namespace Crashlens.Core;

public enum ChangeKind { Driver, Update }

/// <summary>Something that changed the system: a new kernel driver or an installed Windows update.</summary>
public sealed record ChangeEvent(DateTime Time, ChangeKind Kind, string Name);

/// <summary>A change after which crashes became clearly more frequent.</summary>
public sealed record ChangeSuspect(DateTime Day, IReadOnlyList<ChangeEvent> Changes, int Before, int After, double RateRatio, double P);

/// <summary>
/// Tests whether crashes became more frequent after a change. For each day with changes, crashes in the
/// window before and after are compared with a one-sided exact binomial test (the conditional test for two
/// Poisson rates, Przyborowski and Wilenski 1940). Because many days are tested, p-values are adjusted with
/// Benjamini–Hochberg: it keeps the share of false leads among those shown below 5 %, and unlike Bonferroni
/// it does not hide a real link just because the PC had many update days. Correlation, not proof.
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

        var adjusted = BenjaminiHochberg(tested.Select(x => x.P).ToList());
        return tested
            .Select((x, i) => new ChangeSuspect(x.Day, x.Items, x.A, x.B,
                RateRatio: (x.B / x.Tb) / Math.Max(x.A, 0.5) * x.Ta, // a=0 → continuity 0.5 to keep it finite
                P: adjusted[i]))
            .Where(s => s.After >= MinAfter && s.P < Alpha && s.RateRatio > 1)
            .OrderBy(s => s.P)
            .ToList();
    }

    /// <summary>Benjamini–Hochberg adjusted p-values, in the order given.</summary>
    public static double[] BenjaminiHochberg(IReadOnlyList<double> p)
    {
        int m = p.Count;
        var order = Enumerable.Range(0, m).OrderBy(i => p[i]).ToArray();
        var adj = new double[m];
        double running = 1;
        for (int r = m - 1; r >= 0; r--)
        {
            int i = order[r];
            running = Math.Min(running, p[i] * m / (r + 1));
            adj[i] = Math.Min(1, running);
        }
        return adj;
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

/// <summary>A point after which crashes became clearly more frequent, whether or not a logged change explains it.</summary>
public sealed record RateShift(DateTime Since, int Before, int After, double RateRatio, double P);

/// <summary>
/// Finds the one moment where the crash rate rose most clearly: every crash is tried as the start of a
/// more frequent period, each split is tested like a change day, and the best p-value is multiplied by the
/// number of splits tried (a scan over many splits would otherwise always find something).
/// </summary>
public static class RateShiftDetector
{
    public const int MinBeforeDays = 7, MinAfterDays = 3;

    public static RateShift? Find(IReadOnlyList<CrashEvent> crashes, DateTime historyStart, DateTime now)
    {
        var times = crashes.Where(c => c.Kind is CrashKind.BlueScreen or CrashKind.SuddenReset && c.Time >= historyStart && c.Time <= now)
                           .Select(c => c.Time).OrderBy(t => t).ToList();
        int n = times.Count;
        RateShift? best = null;
        int tried = 0;
        for (int k = 1; k < n; k++)
        {
            var at = times[k].AddMinutes(-1);
            double ta = (at - historyStart).TotalDays, tb = (now - at).TotalDays;
            if (ta < MinBeforeDays || tb < MinAfterDays) continue;
            int a = k, b = n - k;
            if (b < ChangeCorrelation.MinAfter) continue;
            tried++;
            double p = ChangeCorrelation.BinomialUpperTail(n, b, tb / (ta + tb));
            double ratio = (b / tb) / (a / ta);
            if (ratio > 1.5 && (best is null || p < best.P))
                best = new RateShift(times[k].Date, a, b, ratio, p);
        }
        if (best is null) return null;
        double corrected = Math.Min(1, best.P * tried);
        return corrected < ChangeCorrelation.Alpha ? best with { P = corrected } : null;
    }
}

/// <summary>Something the user tried to fix the crashes, and when.</summary>
public sealed record Attempt(DateTime Time, string What);

/// <summary>How the crash rate changed since an attempt, compared with the same length of time before it.</summary>
public sealed record AttemptResult(Attempt Attempt, double Days, int Before, int After)
{
    /// <summary>Less than a week is too short to say anything.</summary>
    public bool TooEarly => Days < 7;

    public static AttemptResult Of(Attempt a, IReadOnlyList<CrashEvent> crashes, DateTime historyStart, DateTime now)
    {
        double days = Math.Max(0, (now - a.Time).TotalDays);
        var from = a.Time.AddDays(-days) < historyStart ? historyStart : a.Time.AddDays(-days);
        var stops = crashes.Where(c => c.IsStop).ToList();
        return new AttemptResult(a, days,
            stops.Count(c => c.Time >= from && c.Time < a.Time),
            stops.Count(c => c.Time >= a.Time && c.Time <= now));
    }

    public string Text
    {
        get
        {
            string since = Attempt.Time.ToString("d MMMM");
            int d = (int)Math.Round(Days);
            string En(int n) => n == 1 ? "1 crash" : $"{n} crashes";
            if (TooEarly)
                return Loc.T($"You marked this step as tried on {since}. Whether it worked shows here after a week, on {Attempt.Time.AddDays(7):d MMMM}.",
                             $"Bu adımı denediğini {since} günü işaretledin. İşe yarayıp yaramadığı bir hafta sonra, {Attempt.Time.AddDays(7):d MMMM} günü burada görünecek.");
            if (After == 0 && Before == 0)
                return Loc.T($"No crashes in the {d} days since you tried this step, and none in the {d} days before either, so there is nothing to compare yet.",
                             $"Bu adımı denediğinden beri {d} günde çökme olmadı, ama önceki {d} günde de olmamıştı; karşılaştıracak bir şey yok.");
            if (After == 0)
                return Loc.T($"Since you tried this step: no crashes in {d} days, against {En(Before)} in the {d} days before. It looks like it worked.",
                             $"Bu adımı denediğinden beri {d} günde hiç çökme olmadı; önceki {d} günde {Before} çökme vardı. İşe yaramış görünüyor.");
            if (After < Before)
                return Loc.T($"Since you tried this step: {En(After)} in {d} days, against {Before} in the {d} days before. Fewer, but not gone.",
                             $"Bu adımı denediğinden beri {d} günde {After} çökme oldu; önceki {d} günde {Before} vardı. Azaldı ama bitmedi.");
            return Loc.T($"Since you tried this step: {En(After)} in {d} days, against {Before} in the {d} days before. It did not help; try the next step.",
                         $"Bu adımı denediğinden beri {d} günde {After} çökme oldu; önceki {d} günde {Before} vardı. İşe yaramamış görünüyor; sıradaki adımı dene.");
        }
    }
}
