using System.Text.Json;

namespace Crashlens.Core;

/// <summary>Remembers which crashes were already shown, so each is announced once.
/// Lives in %AppData%\Crashlens — never in the repository.</summary>
public sealed class SeenStore
{
    public HashSet<string> Seen { get; set; } = [];
    public bool FirstRunDone { get; set; }

    /// <summary>The window was closed once and the tray hint was shown; it is not shown again.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Show codes, drivers and the reasoning up front (the "Technical" switch).</summary>
    public bool Technical { get; set; }

    /// <summary>Show a notification after a new crash (Settings). On by default.</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Fixes the user said they tried, newest last.</summary>
    public List<Attempt> Attempts { get; set; } = [];

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Crashlens", "state.json");

    public static SeenStore Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<SeenStore>(File.ReadAllText(path)) ?? new SeenStore();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new SeenStore();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Returns the events not seen before and marks them seen.
    /// On the very first run everything is marked seen silently, so old history is not announced.</summary>
    public List<CrashEvent> TakeNew(IEnumerable<CrashEvent> events)
    {
        var fresh = events.Where(e => !Seen.Contains(e.Key)).ToList();
        foreach (var e in fresh) Seen.Add(e.Key);
        if (!FirstRunDone)
        {
            FirstRunDone = true;
            return [];
        }
        return fresh;
    }
}
