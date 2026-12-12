using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;

namespace Crashlens;

/// <summary>
/// Automatic updates from GitHub Releases (free, no server of our own). At most once every 20 hours, after the first
/// window opens, it quietly asks GitHub for the latest release; if there is a newer one it downloads the installer
/// from this repository only, and installs it silently when Crashlens closes, so nothing is ever interrupted.
/// Nothing about the user is sent; the request carries only "Crashlens/version". Turn off with "off" in updates.txt.
/// </summary>
static class AutoUpdate
{
    const string Repo = "mustafamelihcetin/Crashlens";
    static string? _pending;

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens");
    static string PrefFile => Path.Combine(Folder, "updates.txt");
    static Version Current => Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    [ModuleInitializer]
    internal static void Hook() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((_, _) => Start()));

    static bool _started;
    static void Start()
    {
        if (_started) return;
        _started = true;
        // Only an installed copy updates itself; a build run from the source tree never does.
        if (Environment.ProcessPath is not { } exe || !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Programs\\", StringComparison.OrdinalIgnoreCase)) return;
        Application.Current.Exit += (_, _) => InstallPending();
        _ = Task.Run(CheckAndDownload);
    }

    static async Task CheckAndDownload()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var pref = File.Exists(PrefFile) ? File.ReadAllText(PrefFile).Split('|') : [];
            if (pref.Length > 0 && pref[0].Trim() == "off") return;
            if (pref.Length > 1 && DateTime.TryParse(pref[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                && DateTime.UtcNow - last < TimeSpan.FromHours(20)) return;
            File.WriteAllText(PrefFile, "on|" + DateTime.UtcNow.ToString("O"));

            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Crashlens", Current.ToString(3)));
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
            if (!Version.TryParse(tag.Contains('.') ? tag : tag + ".0", out var latest)) return;
            var cur = new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build));
            if (new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build)) <= cur) return;

            string? url = null;
            foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.StartsWith("Crashlens-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    url = asset.GetProperty("browser_download_url").GetString();
            }
            if (url is null || !url.StartsWith($"https://github.com/{Repo}/", StringComparison.OrdinalIgnoreCase)) return;

            var file = Path.Combine(Path.GetTempPath(), $"Crashlens-Setup-{latest}.exe");
            var part = file + ".part";
            await using (var src = await http.GetStreamAsync(url))
            await using (var dst = File.Create(part))
                await src.CopyToAsync(dst);
            File.Move(part, file, overwrite: true);
            _pending = file;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException
                                   or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException) { }
    }

    static void InstallPending()
    {
        if (_pending is null || !File.Exists(_pending)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_pending, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { }
    }
}
