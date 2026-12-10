using Crashlens.Core;

namespace Crashlens.Tests;

public class SeenStoreTests
{
    private static readonly CrashEvent A = new(new DateTime(2026, 12, 1, 10, 0, 0), CrashKind.SuddenReset);
    private static readonly CrashEvent B = new(new DateTime(2026, 12, 6, 14, 0, 0), CrashKind.BlueScreen, 0x0A);

    [Fact]
    public void First_run_announces_nothing_then_only_new_ones()
    {
        var s = new SeenStore();
        Assert.Empty(s.TakeNew([A]));
        Assert.Equal([B], s.TakeNew([A, B]));
        Assert.Empty(s.TakeNew([A, B]));
    }

    [Fact]
    public void Survives_a_round_trip_and_a_broken_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"crashlens-{Guid.NewGuid():N}.json");
        try
        {
            var s = new SeenStore();
            s.TakeNew([A]);
            s.Save(path);
            Assert.Empty(SeenStore.Load(path).TakeNew([A]));

            File.WriteAllText(path, "{ not json");
            Assert.False(SeenStore.Load(path).FirstRunDone);
        }
        finally { File.Delete(path); }
    }
}
