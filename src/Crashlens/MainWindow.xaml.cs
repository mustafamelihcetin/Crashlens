using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using Crashlens.Core;

namespace Crashlens;

public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    /// <summary>A list row. Kind is told by icon and text, not by colour alone (WCAG 1.4.1).</summary>
    private sealed record Row(CrashEvent Event, string Title, string When, string Glyph, Brush Tint)
    {
        public string Spoken => $"{Title}, {When}";
    }

    private IReadOnlyList<WeekBucket> _weeks = [];

    private static readonly Brush Red = Frozen(Color.FromRgb(0xE5, 0x48, 0x3D));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xE0, 0x9B, 0x2D));
    private static readonly Brush Violet = Frozen(Color.FromRgb(0x8A, 0x6C, 0xE0));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x3F, 0xA8, 0x5C));

    public MainWindow()
    {
        InitializeComponent();
        Subtitle.Text = Loc.T("Reading the Windows log…", "Windows günlüğü okunuyor…");
        DMeaningLabel.Text = Loc.T("What it means", "Ne anlama gelir");
        DAdviceLabel.Text = Loc.T("What to try", "Ne denenmeli");
        DCauseLabel.Text = Loc.T("Likely cause, from the crash dump", "Olası neden (döküm dosyasından)");
        DTechLabel.Text = Loc.T("Technical details", "Teknik ayrıntılar");
        FirstStepLabel.Text = Loc.T("First step:", "İlk adım:");
        Why.Header = Loc.T("Why Crashlens thinks so", "Crashlens neden böyle düşünüyor");
        TimelineLabel.Text = Loc.T("Unplanned stops per week", "Haftalık plansız kapanmalar");
        Legend.Children.Add(LegendItem(Red, Loc.T("Blue screen", "Mavi ekran")));
        Legend.Children.Add(LegendItem(Amber, Loc.T("Sudden reset", "Ani kapanma")));
        Legend.Children.Add(LegendItem(Violet, Loc.T("Other", "Diğer")));
        AutoStart.Content = Loc.T("Start with Windows and warn me after a crash", "Windows ile başlat, çökmeden sonra beni uyar");
        Refresh.Content = Loc.T("Refresh", "Yenile");
        DDump.Content = Loc.T("Show crash dump", "Döküm dosyasını göster");
        AutoStart.IsChecked = Autostart.IsOn;
        Detail.Visibility = Visibility.Hidden;
    }

    public void Show(IReadOnlyList<CrashEvent> events, IReadOnlyList<ChangeEvent> changes, DateTime historyStart)
    {
        var sorted = events.OrderByDescending(e => e.Time).ToList();
        var now = DateTime.Now;
        var linked = ChangeCorrelation.Find(sorted, changes, historyStart, now);
        Notes.ItemsSource = Diagnosis.Explain(sorted, now).Concat(Diagnosis.ChangeNotes(linked)).ToList();
        ShowVerdict(Summary.Decide(sorted, now));
        ShowTiles(sorted, now);
        _weeks = Summary.Weekly(sorted, historyStart, now);
        DrawTimeline();
        // Say how far back the record goes: the System log is a ring and often holds much less than 6 months.
        string since = historyStart.ToString("d MMMM yyyy");
        Subtitle.Text = sorted.Count == 0
            ? Loc.T($"No crashes since {since} (as far back as Windows keeps records).", $"{since} tarihinden beri çökme yok (Windows'un kaydı bu tarihe kadar gidiyor).")
            : Loc.T($"{sorted.Count} unplanned stops since {since} (as far back as Windows keeps records)", $"{since} tarihinden beri {sorted.Count} plansız kapanma (Windows'un kaydı bu tarihe kadar gidiyor)");
        List.ItemsSource = sorted.Select(ToRow).ToList();
        int locked = EventSource.LockedDumps;
        Unlock.Visibility = locked > 0 ? Visibility.Visible : Visibility.Collapsed;
        Unlock.Content = Loc.T($"Read {locked} locked crash dump{(locked == 1 ? "" : "s")} (admin)", $"Kilitli {locked} döküm dosyasını oku (yönetici)");
        Unlock.ToolTip = Loc.T("Windows lets only administrators open these. Crashlens copies them once to your own AppData folder and reads them there; nothing leaves this PC.",
                               "Windows bunları yalnızca yöneticilere açıyor. Crashlens onları bir kez kendi AppData klasörüne kopyalayıp orada okur; hiçbir şey bu bilgisayardan çıkmaz.");
        if (sorted.Count > 0) List.SelectedIndex = 0;
    }

    private static Row ToRow(CrashEvent e)
    {
        string title = e.BugCheckCode is { } c
            ? $"{Loc.KindName(e.Kind)} · {BugCheckCatalog.NameOf(c)}"
            : Loc.KindName(e.Kind);
        return new Row(e, title, e.Time.ToString("dddd, d MMMM yyyy · HH:mm"), GlyphOf(e.Kind), TintOf(e.Kind));
    }

    // Segoe Fluent Icons: error badge, lightning, power button, warning.
    private static string GlyphOf(CrashKind k) => k switch
    {
        CrashKind.BlueScreen => "\uEA39", CrashKind.SuddenReset => "\uE945", CrashKind.PowerButton => "\uE7E8", _ => "\uE7BA",
    };

    private static Brush TintOf(CrashKind k) => k switch
    {
        CrashKind.BlueScreen => Red, CrashKind.SuddenReset => Amber, _ => Violet,
    };

    private void ShowVerdict(Verdict v)
    {
        VerdictHeadline.Text = v.Headline;
        FirstStep.Text = v.FirstStep;
        (VerdictIcon.Text, var tint) = v.Level switch
        {
            VerdictLevel.Calm => ("\uE73E", Green),
            VerdictLevel.Warning => ("\uE7BA", Amber),
            _ => ("\uEA39", Red),
        };
        VerdictIcon.Foreground = VerdictStrip.Background = tint;
        AutomationProperties.SetName(VerdictHeadline, v.Headline);
    }

    private void ShowTiles(IReadOnlyList<CrashEvent> events, DateTime now)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-30)).ToList();
        Tiles.Children.Clear();
        foreach (var (kind, label) in new[]
        {
            (CrashKind.BlueScreen, Loc.T("Blue screens", "Mavi ekran")),
            (CrashKind.SuddenReset, Loc.T("Sudden resets", "Ani kapanma")),
            (CrashKind.PowerButton, Loc.T("Forced power-offs", "Zorla kapatma")),
            (CrashKind.HardwareError, Loc.T("Hardware errors", "Donanım hatası")),
        })
        {
            int n = recent.Count(e => e.Kind == kind);
            var number = new TextBlock { Text = n.ToString(), FontSize = 26, FontWeight = FontWeights.SemiBold };
            var caption = new TextBlock { Text = label, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock
            {
                Text = GlyphOf(kind), Foreground = TintOf(kind), FontSize = 14, Margin = new Thickness(0, 0, 6, 0),
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center,
            });
            head.Children.Add(caption);
            var body = new StackPanel();
            body.Children.Add(head);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(number);
            var period = new TextBlock { Text = Loc.T("last 30 days", "son 30 gün"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 0, 6) };
            period.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            row.Children.Add(period);
            body.Children.Add(row);
            var tile = new Border { Child = body, Style = (Style)FindResource("Tile") };
            AutomationProperties.SetName(tile, Loc.T($"{label} in the last 30 days: {n}", $"Son 30 günde {label.ToLower(new System.Globalization.CultureInfo("tr-TR"))}: {n}"));
            Tiles.Children.Add(tile);
        }
        Tiles.ToolTip = Loc.T("Last 30 days", "Son 30 gün");
    }

    private void OnTimelineSize(object sender, SizeChangedEventArgs e) => DrawTimeline();

    /// <summary>Stacked weekly bars; month names under the first week of each month; a tooltip per week.</summary>
    private void DrawTimeline()
    {
        Timeline.Children.Clear();
        double w = Timeline.ActualWidth, h = Timeline.ActualHeight;
        if (_weeks.Count == 0 || w <= 0) return;
        const double axis = 18;
        int max = Math.Max(1, _weeks.Max(x => x.Total));
        double slot = w / _weeks.Count, bar = Math.Max(3, Math.Min(22, slot * 0.62)), plot = h - axis;
        string? lastMonth = null;
        for (int i = 0; i < _weeks.Count; i++)
        {
            var wk = _weeks[i];
            double x = i * slot + (slot - bar) / 2, y = plot;
            foreach (var (n, brush) in new[] { (wk.BlueScreens, Red), (wk.Resets, Amber), (wk.Other, Violet) })
            {
                if (n == 0) continue;
                double bh = n / (double)max * (plot - 4);
                y -= bh;
                var r = new System.Windows.Shapes.Rectangle { Width = bar, Height = Math.Max(1, bh - 1), Fill = brush, RadiusX = 2, RadiusY = 2 };
                Canvas.SetLeft(r, x); Canvas.SetTop(r, y);
                Timeline.Children.Add(r);
            }
            if (wk.Total == 0)
            {
                var stub = new System.Windows.Shapes.Rectangle { Width = bar, Height = 2, RadiusX = 1, RadiusY = 1 };
                stub.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "ControlStrongStrokeColorDisabledBrush");
                Canvas.SetLeft(stub, x); Canvas.SetTop(stub, plot - 2);
                Timeline.Children.Add(stub);
            }
            // Full-height hit area so every week has a tooltip, including empty ones.
            var hit = new System.Windows.Shapes.Rectangle
            {
                Width = slot, Height = plot, Fill = Brushes.Transparent,
                ToolTip = $"{wk.Start:d MMM} – {wk.Start.AddDays(6):d MMM}\n" +
                          Loc.T($"{wk.BlueScreens} blue screen(s), {wk.Resets} sudden reset(s), {wk.Other} other",
                                $"{wk.BlueScreens} mavi ekran, {wk.Resets} ani kapanma, {wk.Other} diğer"),
            };
            Canvas.SetLeft(hit, i * slot);
            Timeline.Children.Add(hit);

            string month = wk.Start.AddDays(3).ToString("MMM");
            if (month != lastMonth && slot * (_weeks.Count - i) > 24)
            {
                var label = new TextBlock { Text = month, FontSize = 11.5 };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                Canvas.SetLeft(label, i * slot); Canvas.SetTop(label, plot + 3);
                Timeline.Children.Add(label);
                lastMonth = month;
            }
        }
        var peak = new TextBlock { Text = Loc.T($"max {max}", $"en çok {max}"), FontSize = 11 };
        peak.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        Canvas.SetRight(peak, 0); Canvas.SetTop(peak, -2);
        Timeline.Children.Add(peak);
        AutomationProperties.SetName(Timeline, Loc.T(
            $"Weekly timeline, {_weeks.Count} weeks, highest week {max} stops.",
            $"Haftalık zaman çizelgesi, {_weeks.Count} hafta, en yoğun haftada {max} kapanma."));
    }

    private static StackPanel LegendItem(Brush b, string text)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
        p.Children.Add(new System.Windows.Shapes.Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = b, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        var t = new TextBlock { Text = text, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        p.Children.Add(t);
        return p;
    }

    private void OnSelect(object sender, SelectionChangedEventArgs args)
    {
        if (List.SelectedItem is not Row row) { Detail.Visibility = Visibility.Hidden; return; }
        var e = row.Event;
        Detail.Visibility = Visibility.Visible;
        DTitle.Text = row.Title;
        DWhen.Text = row.When;

        var info = e.BugCheckCode is { } c ? BugCheckCatalog.Find(c) : null;
        DMeaning.Text = info?.Meaning ?? (e.Kind == CrashKind.BlueScreen
            ? Loc.T("A stop code this app does not describe yet. Search the code online.", "Bu uygulamanın henüz tanımadığı bir durdurma kodu. Kodu internette arat.")
            : Loc.KindMeaning(e.Kind));
        DAdvice.Text = info?.Advice ?? e.Kind switch
        {
            CrashKind.SuddenReset => Loc.T("If you did not press reset: check the PSU and power cable, and look for a freeze (RAM/CPU stability, temperatures).",
                                           "Reset'e sen basmadıysan: PSU'yu ve güç kablosunu kontrol et; donmaya yol açan şeye bak (RAM/CPU kararlılığı, sıcaklık)."),
            CrashKind.PowerButton => Loc.T("Nothing to fix by itself; if the PC had frozen first, treat it like a freeze.",
                                           "Tek başına düzeltilecek bir şey yok; öncesinde donduysa donma gibi ele al."),
            CrashKind.HardwareError => Loc.T("Reset BIOS to defaults, test RAM, check temperatures.", "BIOS'u varsayılana al, RAM'i test et, sıcaklıklara bak."),
            _ => "",
        };
        DCause.Text = CauseText(e);
        DCauseLabel.Visibility = DCause.Visibility = DCause.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DAdviceLabel.Visibility = DAdvice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var tech = new List<string>();
        if (e.BugCheckCode is { } code)
        {
            tech.Add($"{Loc.T("Stop code", "Durdurma kodu"),-14}{e.CodeText}  {BugCheckCatalog.NameOf(code)}");
            var ps = e.Parameters ?? [];
            for (int i = 0; i < ps.Count; i++) tech.Add($"{"P" + (i + 1),-14}{ps[i]}");
        }
        if (e.Detail is not null) tech.Add($"{Loc.T("Source", "Kaynak"),-14}{e.Detail}");
        if (e.DumpPath is not null) tech.Add($"{Loc.T("Dump", "Döküm"),-14}{e.DumpPath}");
        DTech.Text = string.Join("\n", tech);
        DTechLabel.Visibility = DTech.Visibility = tech.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DDump.Visibility = e.DumpPath is not null && File.Exists(e.DumpPath) ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string CauseText(CrashEvent e)
    {
        if (e.Dump is not { } d) return "";
        if (d.Prime is { } p)
        {
            string who = DriverCompany(p.Module.Name) is { } c ? $"{p.Module.Name} ({c})" : p.Module.Name;
            return p.Source == EvidenceSource.BugCheckAddress
                ? Loc.T($"{who}: the crash happened inside this driver's code. Strong evidence.",
                        $"{who}: çökme bu sürücünün kodunun içinde oldu. Güçlü kanıt.")
                : p.Source == EvidenceSource.InstructionPointer
                ? Loc.T($"{who}: the processor was inside this driver when Windows stopped. Weak evidence on its own.",
                        $"{who}: Windows durduğunda işlemci bu sürücünün içindeydi. Tek başına zayıf kanıt.")
                : Loc.T($"{who}: this driver was running on the crashing thread. Moderate evidence — it may be the victim, not the cause.",
                        $"{who}: bu sürücü çöken iş parçacığında çalışıyordu. Orta düzey kanıt — suçlu değil kurban da olabilir.");
        }
        if (d.KernelOnly)
        {
            string text = Loc.T("No driver is implicated: the crash is inside Windows itself. That usually points at hardware (RAM, CPU, power) or a hang rather than a bad driver.",
                                "Hiçbir sürücü suçlanmıyor: çökme Windows'un kendi içinde. Bu genelde kötü bir sürücüden çok donanımı (RAM, işlemci, güç) ya da bir donmayı gösterir.");
            var leads = d.Leads.Take(2).Select(l => l.Module.Name).ToList();
            if (leads.Count > 0)
                text += " " + Loc.T($"Also on the crashing stack: {string.Join(", ", leads)} — a weak lead, worth noting if it repeats.",
                                    $"Çöken yığında ayrıca: {string.Join(", ", leads)} — zayıf bir ipucu, tekrar ederse önemli.");
            return text;
        }
        return Loc.T("The dump was read, but it holds too little to name a driver.",
                     "Döküm okundu ama bir sürücüyü işaret edecek kadar bilgi içermiyor.");
    }

    /// <summary>The maker of a driver file, read from its version info; null when unknown.</summary>
    private static string? DriverCompany(string file)
    {
        string path = Path.Combine(Environment.SystemDirectory, "drivers", file);
        if (!File.Exists(path)) return null;
        try
        {
            var c = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim();
            return string.IsNullOrEmpty(c) ? null : c;
        }
        catch (FileNotFoundException) { return null; }
    }

    private void OnOpenDump(object sender, RoutedEventArgs args)
    {
        if (List.SelectedItem is Row { Event.DumpPath: { } path } && File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void OnAutostart(object sender, RoutedEventArgs args) => Autostart.IsOn = AutoStart.IsChecked == true;

    private async void OnUnlock(object sender, RoutedEventArgs args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--copy-dumps") { UseShellExecute = true, Verb = "runas" });
            if (p is not null) await p.WaitForExitAsync();
        }
        catch (Win32Exception) { return; } // the user said no to the UAC prompt
        OnRefresh(sender, args);
    }

    private async void OnRefresh(object sender, RoutedEventArgs args)
    {
        Refresh.IsEnabled = false;
        var (events, changes, start) = await Task.Run(() => (EventSource.Read(), EventSource.ReadChanges(), EventSource.HistoryStart()));
        Show(events, changes, start);
        Refresh.IsEnabled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps watching from the tray; Quit is in the tray menu.
        if (!AllowClose) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
