using System.Diagnostics.Eventing.Reader;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Crashlens.Core;
using Forms = System.Windows.Forms;

namespace Crashlens;

/// <summary>Everything one read of the System log gives.</summary>
public sealed record Snapshot(List<CrashEvent> Events, List<ChangeEvent> Changes, DateTime HistoryStart, List<MemoryTest> MemoryTests)
{
    public static Snapshot Read() =>
        new(EventSource.Read(), EventSource.ReadChanges(), EventSource.HistoryStart(), EventSource.ReadMemoryTests());
}

public partial class App : Application
{
    private const string MutexName = @"Local\Crashlens.SingleInstance";
    private const string ActivateEventName = @"Local\Crashlens.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _main;
    private TrayMenu? _menu;
    private EventLogWatcher? _watcher;
    private DispatcherTimer? _settle;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) =>
        {
            Log.Write("Unhandled: " + x.Exception);
            x.Handled = true; // keep watching; a broken refresh is better than no Crashlens at all
        };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log.Write("Fatal: " + x.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write("Background: " + x.Exception); x.SetObserved(); };

        // Elevated helper run (setup copy only): copy the locked dumps and leave; no window, no single-instance check.
        if (e.Args.Contains("--copy-dumps", StringComparer.OrdinalIgnoreCase))
        {
            EventSource.CopyLockedDumps();
            Shutdown();
            return;
        }

        // Store screenshots: the example data, rendered to a PNG, then quit. No tray, no log reading, no state written.
        //   Crashlens.exe --shot file.png [--lang en|tr] [--size 1400x900]
        int shotAt = Array.FindIndex(e.Args, a => a.Equals("--shot", StringComparison.OrdinalIgnoreCase));
        if (shotAt >= 0 && shotAt + 1 < e.Args.Length)
        {
            int langAt = Array.FindIndex(e.Args, a => a.Equals("--lang", StringComparison.OrdinalIgnoreCase));
            if (langAt >= 0 && langAt + 1 < e.Args.Length) { Loc.IsTurkish = e.Args[langAt + 1].Equals("tr", StringComparison.OrdinalIgnoreCase); System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(Loc.IsTurkish ? "tr-TR" : "en-US"); }
            int themeAt = Array.FindIndex(e.Args, a => a.Equals("--theme", StringComparison.OrdinalIgnoreCase));
            if (themeAt >= 0 && themeAt + 1 < e.Args.Length) ThemeMode = e.Args[themeAt + 1] == "light" ? ThemeMode.Light : ThemeMode.Dark;
            var shot = new MainWindow { ShowInTaskbar = false };
            int sizeAt = Array.FindIndex(e.Args, a => a.Equals("--size", StringComparison.OrdinalIgnoreCase));
            if (sizeAt >= 0 && sizeAt + 1 < e.Args.Length && e.Args[sizeAt + 1].Split('x') is [var sw, var sh]
                && double.TryParse(sw, out var w) && double.TryParse(sh, out var h)) { shot.Width = w; shot.Height = h; }
            shot.ContentRendered += async (_, _) =>
            {
                await Task.Delay(800);
                // --screen: what the screen shows, with the title bar Windows draws (caption buttons, backdrop).
                if (e.Args.Contains("--screen", StringComparer.OrdinalIgnoreCase)) { shot.Left = 0; shot.Top = 0; shot.Topmost = true; await Task.Delay(400); shot.SaveScreen(e.Args[shotAt + 1]); }
                else shot.SaveShot(e.Args[shotAt + 1]);
                shot.AllowClose = true;
                Shutdown();
            };
            shot.Show();
            shot.UseWording(e.Args.Contains("--tech", StringComparer.OrdinalIgnoreCase));
            shot.ShowDemo();
            int pageAt = Array.FindIndex(e.Args, a => a.Equals("--page", StringComparison.OrdinalIgnoreCase));
            if (pageAt >= 0 && pageAt + 1 < e.Args.Length && int.TryParse(e.Args[pageAt + 1], out int page)) shot.ShowPage(page);
            return;
        }

        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ActivateEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        new Thread(() => { while (_activate.WaitOne()) Dispatcher.BeginInvoke(ShowMain); })
            { IsBackground = true, Name = "Crashlens.Activate" }.Start();

        _main = new MainWindow();
        _main.HiddenToTray += OnHiddenToTray;
        CreateTray();
        AutoUpdate.Start();

        bool startHidden = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase) || Autostart.StartedAtSignIn;
        if (!startHidden) ShowMain();
        if (e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase)) _main.ShowDemo();

        _ = Load(announce: true);
        _watcher = EventSource.Watch(() => Dispatcher.BeginInvoke(Settle));
    }

    /// <summary>Several records arrive together (a WHEA burst, a 4101 and its live dump): read once they settle.</summary>
    private void Settle()
    {
        _settle ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _settle.Stop();
        _settle.Tick -= OnSettled;
        _settle.Tick += OnSettled;
        _settle.Start();
    }

    private void OnSettled(object? sender, EventArgs e)
    {
        _settle!.Stop();
        _ = Load(announce: true);
    }

    /// <summary>Reads the log, shows it, and announces what is new since the last run.</summary>
    private async Task Load(bool announce)
    {
        Snapshot snap;
        try { snap = await Task.Run(Snapshot.Read); }
        catch (Exception ex)
        {
            Log.Write("Reading the log failed: " + ex);
            snap = new Snapshot([], [], DateTime.Now.AddDays(-EventSource.Days), []);
        }
        _main!.ShowSnapshot(snap);
        if (!announce) return;
        var store = SeenStore.Load(SeenStore.DefaultPath);
        var fresh = store.TakeNew(snap.Events);
        try { store.Save(SeenStore.DefaultPath); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Write("State not saved: " + ex.Message); }
        // Stops and graphics resets are worth a notification; corrected errors and disk warnings wait in the window.
        var worth = fresh.Where(f => f.IsStop || f.Kind == CrashKind.GpuReset).ToList();
        if (worth.Count > 0 && store.Notifications) Announce(worth);
    }

    private void Announce(List<CrashEvent> fresh)
    {
        var last = fresh[^1];
        string what = last.BugCheckCode is { } c ? BugCheckCatalog.NameOf(c) : Loc.KindName(last.Kind);
        string title = fresh.Count == 1
            ? (last.IsStop ? Loc.T("Your PC crashed", "Bilgisayarın çöktü") : Loc.T("The graphics driver was reset", "Ekran kartı sürücüsü sıfırlandı"))
            : Loc.T($"{fresh.Count} new crashes", $"{fresh.Count} yeni çökme");
        string text = $"{last.Time:g} · {what}\n" + Loc.T("Click to see why.", "Nedenini görmek için tıkla.");
        _tray!.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.Warning);
    }

    /// <summary>The first time the window is closed, say once that Crashlens keeps watching from the tray.</summary>
    private void OnHiddenToTray()
    {
        var store = SeenStore.Load(SeenStore.DefaultPath);
        if (store.TrayHintShown) return;
        store.TrayHintShown = true;
        try { store.Save(SeenStore.DefaultPath); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        _tray?.ShowBalloonTip(8000, Loc.T("Crashlens is still watching", "Crashlens izlemeye devam ediyor"),
            Loc.T("It stays in the notification area to catch the next crash. To quit, right-click its icon › Quit Crashlens.",
                  "Bir sonraki çökmeyi yakalamak için bildirim alanında kalıyor. Kapatmak için simgesine sağ tıkla › Crashlens'ten çık."),
            Forms.ToolTipIcon.Info);
    }

    private void CreateTray()
    {
        var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/crashlens.ico")).Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Crashlens",
            Visible = true,
        };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowMain();
            else if (e.Button == Forms.MouseButtons.Right) TrayMenu.Open(ref _menu, new TrayMenu("Crashlens", "pack://application:,,,/Assets/crashlens.ico",
                Loc.T("Watching for crashes", "Çökmeleri izliyor"),
                [
                    new("", Loc.T("Open Crashlens", "Crashlens'i aç"), ShowMain),
                    null,
                    new("", Loc.T("Quit Crashlens", "Crashlens'ten çık"), Quit),
                ]));
        };
        _tray.BalloonTipClicked += (_, _) => ShowMain();
    }

    private void ShowMain()
    {
        if (_main is null) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private void Quit()
    {
        if (_main is not null) { _main.AllowClose = true; _main.Close(); }
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _watcher?.Dispose();
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
