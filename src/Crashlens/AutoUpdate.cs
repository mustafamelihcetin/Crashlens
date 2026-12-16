using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace Crashlens;

/// <summary>
/// Automatic updates from GitHub Releases (free, no server of our own). At most once every 20 hours, at startup and every
/// few hours while running, it quietly asks GitHub for the latest release; if there is a newer one it downloads the installer
/// from this repository only, and installs it silently: at once if Crashlens is only watching from the tray
/// (the installer starts it again in the tray), otherwise when the window is closed or Crashlens quits.
/// Nothing about the user is sent; the request carries only "Crashlens/version". Turn off with "off" in updates.txt.
/// The installer is run only if its SHA-256 matches the digest GitHub computed for the uploaded file; a download
/// changed on the way, or a release with no digest, is thrown away. The Microsoft Store copy never updates itself:
/// the Store does that.
/// </summary>
static class AutoUpdate
{
    const string Repo = "mustafamelihcetin/Crashlens";
    static string? _pending;

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens");
    static string PrefFile => Path.Combine(Folder, "updates.txt");
    static Version Current => Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    static bool _started;

    /// <summary>Called at startup, also when Crashlens starts hidden in the tray with Windows.</summary>
    internal static void Start()
    {
        if (_started) return;
        _started = true;
        if (Autostart.IsPackaged) return;
        // Only an installed copy updates itself; a build run from the source tree never does.
        if (Environment.ProcessPath is not { } exe || !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Programs\\", StringComparison.OrdinalIgnoreCase)) return;
        Application.Current.Exit += (_, _) => InstallPending();
        // Crashlens runs for days in the tray: ask again every few hours (the 20-hour limit still applies).
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(4) };
        timer.Tick += (_, _) => _ = RunCheck();
        timer.Start();
        foreach (Window w in Application.Current.Windows)
            w.IsVisibleChanged += (_, _) => { if (!AnyWindowVisible()) InstallPending(); };
        _ = RunCheck();
    }

    static async Task RunCheck()
    {
        await Task.Run(CheckAndDownload);
        // Nobody is looking at a window: install now instead of waiting for a quit that may never come.
        if (_pending is not null && !AnyWindowVisible()) InstallPending();
    }

    static bool AnyWindowVisible() => Application.Current.Windows.Cast<Window>().Any(w => w.IsVisible);

    static async Task CheckAndDownload()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var pref = File.Exists(PrefFile) ? File.ReadAllText(PrefFile).Split('|') : [];
            if (pref.Length > 0 && pref[0].Trim() == "off") return;
            if (pref.Length > 1 && DateTime.TryParse(pref[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
            if (_pending is not null) return;

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Crashlens", Current.ToString(3)));
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            // Remember the check only once GitHub answered, so an offline start tries again soon.
            File.WriteAllText(PrefFile, "on|" + DateTime.UtcNow.ToString("O"));
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
            if (!Version.TryParse(tag.Contains('.') ? tag : tag + ".0", out var latest)) return;
            var cur = new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build));
            if (new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build)) <= cur) return;

            string? url = null, digest = null;
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.StartsWith("Crashlens-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    url = asset.GetProperty("browser_download_url").GetString();
                    digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                }
            }
            if (url is null || !url.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase)) return;
            if (digest is null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("Update skipped: the release has no SHA-256 digest.");
                return;
            }

            var file = Path.Combine(Path.GetTempPath(), $"Crashlens-Setup-{latest}.exe");
            var part = file + ".part";
            await using (var src = await http.GetStreamAsync(url))
            await using (var dst = File.Create(part))
                await src.CopyToAsync(dst);
            string actual;
            await using (var check = File.OpenRead(part))
                actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(check));
            if (!string.Equals(actual, digest["sha256:".Length..], StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(part);
                Log.Write($"Update thrown away: SHA-256 {actual} does not match {digest}.");
                return;
            }
            File.Move(part, file, overwrite: true);
            _pending = file;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException
                                   or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException) { }
    }

    static void InstallPending()
    {
        if (_pending is null || !File.Exists(_pending)) return;
        var file = _pending;
        _pending = null; // start the installer once
        try
        {
            Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { }
    }
}
