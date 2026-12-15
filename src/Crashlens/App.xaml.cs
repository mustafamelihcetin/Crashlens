using System.Threading;
using System.Windows;
using Crashlens.Core;
using Forms = System.Windows.Forms;

namespace Crashlens;

public partial class App : Application
{
    private const string MutexName = @"Local\Crashlens.SingleInstance";
    private const string ActivateEventName = @"Local\Crashlens.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _main;
    private TrayMenu? _menu;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Elevated helper run: copy the locked dumps and leave; no window, no single-instance check.
        if (e.Args.Contains("--copy-dumps", StringComparer.OrdinalIgnoreCase))
        {
            EventSource.CopyLockedDumps();
            Shutdown();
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
        CreateTray();
        AutoUpdate.Start();

        bool startHidden = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        if (!startHidden) ShowMain();

        // Look for crashes since the last run; announce only the new ones.
        Task.Run(() => (EventSource.Read(), EventSource.ReadChanges(), EventSource.HistoryStart())).ContinueWith(t =>
        {
            var (events, changes, start) = t.Result;
            _main.Show(events, changes, start);
            var store = SeenStore.Load(SeenStore.DefaultPath);
            var fresh = store.TakeNew(events);
            store.Save(SeenStore.DefaultPath);
            if (fresh.Count > 0) Announce(fresh);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void Announce(List<CrashEvent> fresh)
    {
        var last = fresh[^1];
        string what = last.BugCheckCode is { } c ? BugCheckCatalog.NameOf(c) : Loc.KindName(last.Kind);
        string title = fresh.Count == 1
            ? Loc.T("Your PC crashed", "Bilgisayarın çöktü")
            : Loc.T($"{fresh.Count} new crashes", $"{fresh.Count} yeni çökme");
        string text = $"{last.Time:g} · {what}\n" + Loc.T("Click to see why.", "Nedenini görmek için tıkla.");
        _tray!.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.Warning);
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
                    new("\uE8A7", Loc.T("Open Crashlens", "Crashlens'i aç"), ShowMain),
                    null,
                    new("\uE8BB", Loc.T("Quit Crashlens", "Crashlens'ten çık"), Quit),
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
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
