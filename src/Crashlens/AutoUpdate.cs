using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace Crashlens;

/// <summary>
/// Updates from GitHub Releases (free, no server of our own), the way Kestrel does them: Crashlens asks GitHub for the
/// latest release (at most once a day on its own, or whenever "Check for updates" is pressed) and, if it is newer, offers
/// it. Nothing is installed until the user says "Update now". The installer is run only if its SHA-256 matches the digest
/// GitHub computed for the uploaded file. Only "Crashlens/version" is sent. The Microsoft Store copy never does any of
/// this: the Store updates it.
/// </summary>
static class AutoUpdate
{
    internal const string Repo = "mustafamelihcetin/Crashlens";

    /// <summary>A newer release: its version, the installer and the installer's SHA-256 (null when GitHub gave none).</summary>
    internal sealed record Release(Version Version, string? SetupUrl, string? Sha256, string PageUrl);

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens");
    static string PrefFile => Path.Combine(Folder, "updates.txt");
    internal static Version Current => Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    /// <summary>The setup copy updates from GitHub; the Store copy is updated by the Store.</summary>
    internal static bool Applies => !Autostart.IsPackaged;

    /// <summary>A newer release was found by the daily check; the window offers it.</summary>
    internal static event Action<Release>? Available;

    /// <summary>The Settings switch "Tell me when a new version is out". "off" in updates.txt stops the daily check.</summary>
    internal static bool IsEnabled
    {
        get
        {
            try { return !(File.Exists(PrefFile) && File.ReadAllText(PrefFile).Split('|')[0].Trim() == "off"); }
            catch (IOException) { return true; }
        }
        set
        {
            try { Directory.CreateDirectory(Folder); File.WriteAllText(PrefFile, value ? "on|" : "off|"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Update setting not saved: " + e.Message); }
        }
    }

    static bool _started;

    /// <summary>Daily check at startup and every few hours while Crashlens waits in the tray.</summary>
    internal static void Start()
    {
        if (_started || !Applies) return;
        _started = true;
        // Only an installed copy updates; a build run from the source tree never does.
        if (Environment.ProcessPath is not { } exe || !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Programs\\", StringComparison.OrdinalIgnoreCase)) return;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(4) };
        timer.Tick += (_, _) => _ = DailyCheck();
        timer.Start();
        _ = DailyCheck();
    }

    static async Task DailyCheck()
    {
        try
        {
            var pref = File.Exists(PrefFile) ? File.ReadAllText(PrefFile).Split('|') : [];
            if (pref.Length > 0 && pref[0].Trim() == "off") return;
            if (pref.Length > 1 && DateTime.TryParse(pref[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
            var rel = await LatestAsync();
            Directory.CreateDirectory(Folder);
            File.WriteAllText(PrefFile, "on|" + DateTime.UtcNow.ToString("O"));
            if (rel is not null && rel.Version > Trim(Current)) Available?.Invoke(rel);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write("Update check failed: " + ex.Message);
        }
    }

    internal static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Crashlens", Current.ToString(3)));
        return http;
    }

    /// <summary>The latest release on GitHub, or null when it has no usable version. Throws on network errors.</summary>
    internal static async Task<Release?> LatestAsync()
    {
        using var http = Client();
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
        if (!Version.TryParse(tag.Contains('.') ? tag : tag + ".0", out var latest)) return null;
        string page = doc.RootElement.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : $"https://github.com/{Repo}/releases/latest";
        string? url = null, sha = null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (!name.StartsWith("Crashlens-Setup-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            url = asset.GetProperty("browser_download_url").GetString();
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest["sha256:".Length..] : null;
        }
        if (url is not null && !url.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase)) url = null;
        return new Release(Trim(latest), url, sha, page);
    }

    /// <summary>
    /// "Update now": downloads the installer, checks its SHA-256 and runs it silently (it starts Crashlens again).
    /// Returns false when the download does not match the published file; it is then deleted, never run.
    /// </summary>
    internal static async Task<bool> InstallAsync(Release rel, IProgress<double> progress)
    {
        if (rel.SetupUrl is null || rel.Sha256 is null) return false;
        using var http = Client();
        var file = Path.Combine(Path.GetTempPath(), $"Crashlens-Setup-{rel.Version}.exe");
        var part = file + ".part";
        using (var resp = await http.GetAsync(rel.SetupUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(part);
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buffer)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                if (total > 0) progress.Report((double)done / total);
            }
        }
        string actual;
        await using (var check = File.OpenRead(part))
            actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(check));
        if (!string.Equals(actual, rel.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            Log.Write($"Update thrown away: SHA-256 {actual} does not match {rel.Sha256}.");
            return false;
        }
        File.Move(part, file, overwrite: true);
        Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
        return true;
    }
}
