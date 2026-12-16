using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Crashlens.Core;

namespace Crashlens;

/// <summary>
/// A diagnostic instrument in four pages: Summary (the verdict, where the evidence points, every day on record,
/// the reasoning), Events, Hardware and Changes. "Simple" speaks everyday words; "Technical" shows codes,
/// drivers and all of the reasoning. Everything else is in the rail's Options menu.
/// </summary>
public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    /// <summary>Raised when closing the window only hid it: Crashlens goes on in the tray.</summary>
    public event Action? HiddenToTray;

    private sealed record NavEntry(string Glyph, string Label, string Status, Visibility LabelVisibility);
    private sealed record Row(CrashEvent Event, string Title, string Sub, string When, Brush Tint)
    {
        public string Spoken => Sub.Length > 0 ? $"{Title}, {Sub}, {When}" : $"{Title}, {When}";
        public Visibility SubVisibility => Sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private sealed record HwRow(string Glyph, string Part, string State, Brush Tint, string Text);
    private sealed record ChangeRow(string When, string Kind, string Name, string Flag, string Around, string AroundTip)
    {
        public Visibility FlagVisibility => Flag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Snapshot? _real, _current;
    private bool _demo, _showWarnings, _technical, _allReasons, _narrowEvents, _railCollapsed;
    private Verdict? _verdict;
    private IReadOnlyList<string> _notes = [];
    private IReadOnlyList<CrashEvent> _shown = [];
    private IReadOnlyList<ChangeSuspect> _linked = [];
    private DateTime _historyStart;
    private Brush? _tint;

    // Every colour is read from the Windows theme when it is drawn, so light, dark and the accent colour all follow Windows.
    private Brush R(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    private Brush Red => R("SystemFillColorCriticalBrush", Color.FromRgb(0xE8, 0x4C, 0x3D));
    private Brush Amber => R("SystemFillColorCautionBrush", Color.FromRgb(0xE0, 0x9B, 0x2D));
    private Brush Green => R("SystemFillColorSuccessBrush", Color.FromRgb(0x3F, 0xA8, 0x5C));
    private Brush Accent => R("AccentFillColorDefaultBrush", Color.FromRgb(0x00, 0x78, 0xD4));
    private Brush Ink => R("TextFillColorPrimaryBrush", Colors.White);
    private Brush Ink2 => R("TextFillColorSecondaryBrush", Colors.Gray);
    private Brush Ink3 => R("TextFillColorTertiaryBrush", Colors.Gray);
    private Brush Muted => Ink3;
    private Brush HairBrush => R("CardStrokeColorDefaultBrush", Colors.Gray);
    private Brush Track => R("ControlStrongStrokeColorDisabledBrush", Colors.Gray);
    private Brush CellEmpty => R("ControlStrongStrokeColorDisabledBrush", Colors.Gray);
    private static readonly FontFamily Figures = new("Segoe UI Variable Display, Segoe UI");

    private static TextBlock Figure(string text, double size)
    {
        var t = new TextBlock { Text = text, FontFamily = Figures, FontSize = size };
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    public MainWindow()
    {
        InitializeComponent();
        _technical = SeenStore.Load(SeenStore.DefaultPath).Technical;
        ModeLabel.Text = Loc.T("Explanations", "Anlatım");
        ModePlain.Content = Loc.T("Simple", "Basit");
        ModeTech.Content = Loc.T("Technical", "Teknik");
        ModePlain.ToolTip = Loc.T("Everyday words.", "Gündelik dil.");
        ModeTech.ToolTip = Loc.T("Stop codes, drivers, evidence and all of the reasoning.", "Durdurma kodları, sürücüler, kanıt ve tüm gerekçeler.");
        (_technical ? ModeTech : ModePlain).IsChecked = true;
        LastRead.Text = Loc.T("reading…", "okunuyor…");
        RefreshButton.ToolTip = Loc.T("Read again (F5)", "Yeniden oku (F5)");
        AutomationProperties.SetName(RefreshButton, Loc.T("Refresh", "Yenile"));

        StepLabel.Text = Loc.T("First step", "İlk adım");
        Tried.Content = Loc.T("I tried this", "Bunu denedim");
        Tried.ToolTip = Loc.T("In a week, Crashlens compares the crashes from now on with those before and tells you whether this step worked.", "Bir hafta sonra Crashlens bundan sonraki çökmeleri öncekilerle karşılaştırır ve bu adımın işe yarayıp yaramadığını söyler.");
        ExportButton.Content = Loc.T("Save report", "Raporu kaydet");
        ExportButton.ToolTip = Loc.T("A text file for a forum or a repair shop. Your user name and PC name are left out.", "Forum ya da teknik servis için metin dosyası. Kullanıcı adın ve bilgisayar adın yazılmaz.");
        CausesTitle.Text = Loc.T("Where the evidence points", "Kanıtlar nereyi gösteriyor");
        CausesNote.Text = Loc.T("How much of the last 30 days' evidence points at each cause. A share of the evidence, not a probability.",
                                "Son 30 günde kaydedilenlerin her nedene ne kadar işaret ettiği. Kanıtın dağılımıdır, olasılık değil.");
        ReadoutTitle.Text = Loc.T("Last 30 days", "Son 30 gün");
        HeatTitle.Text = Loc.T("Every day on record", "Kayıttaki her gün");
        WhyTitle.Text = Loc.T("Why Crashlens thinks so", "Crashlens neden böyle düşünüyor");
        DemoText.Text = Loc.T("Example data — not your PC.", "Örnek veri — senin bilgisayarın değil.");
        DemoBack.Content = Loc.T("Back to my PC", "Bilgisayarıma dön");

        EventsTitle.Text = Loc.T("Events", "Olaylar");
        EventsLede.Text = Loc.T("Every stop Windows recorded, newest first. Pick one to see what it means.", "Windows'un kaydettiği her kapanma, en yenisi üstte. Ne anlama geldiğini görmek için birini seç.");
        EmptyText.Text = Loc.T("Windows has no blue screens, sudden resets or hardware errors on record.", "Windows'ta kayıtlı mavi ekran, ani kapanma ya da donanım hatası yok.");
        DemoButton.Content = Loc.T("See an example", "Örnek göster");
        Back.Content = "←  " + Loc.T("All events", "Tüm olaylar");
        DCauseLabel.Text = Loc.T("Likely cause", "Olası neden");
        DMeaningLabel.Text = Loc.T("What it means", "Ne anlama gelir");
        DAdviceLabel.Text = Loc.T("What to try", "Ne denenmeli");
        DTechLabel.Text = Loc.T("Technical details", "Teknik ayrıntılar");
        DDump.Content = Loc.T("Show crash dump", "Döküm dosyasını göster");
        DDevices.Content = Loc.T("Open Device Manager", "Aygıt Yöneticisi'ni aç");
        DDevices.ToolTip = Loc.T("Find the device there › Properties › Driver › Roll Back Driver or Update Driver.", "Cihazı orada bul › Özellikler › Sürücü › Sürücüyü Geri Al ya da Sürücüyü Güncelleştir.");
        DetailBox.Visibility = Visibility.Hidden;

        HardwareTitle.Text = Loc.T("Hardware", "Donanım");
        HardwareLede.Text = Loc.T("What each part of the PC reported in the last 30 days. Errors the hardware corrected itself are early warnings.",
                                  "Bilgisayarın her parçasının son 30 günde bildirdikleri. Donanımın kendi düzelttiği hatalar erken uyarıdır.");
        ChangesTitle.Text = Loc.T("Changes", "Değişiklikler");
        ChangesLede.Text = Loc.T("Drivers and Windows updates installed while the record runs. A change is flagged only when crashes became clearly more frequent after it.",
                                 "Kayıt süresince kurulan sürücüler ve Windows güncellemeleri. Bir değişiklik yalnızca sonrasında çökmeler belirgin biçimde sıklaştıysa işaretlenir.");

        LabelSettings();
        ApplyBrand();
        AutoUpdate.Available += rel => Dispatcher.BeginInvoke(() => OfferUpdate(rel));
        BuildNav();
        Nav.SelectedIndex = 0;
        KeyDown += OnKey;
        // Windows switched light/dark or the accent colour: draw everything again with the new colours.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
                Dispatcher.BeginInvoke(() => { ApplyBrand(); if (_current is not null) Render(_current); }, System.Windows.Threading.DispatcherPriority.Background);
        };
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) OnRefresh(this, e);
        else if (e.Key is Key.Escape or Key.BrowserBack && _narrowEvents && Back.IsVisible) OnBack(this, e);
    }

    // ---- navigation ----

    private void BuildNav()
    {
        int sel = NavSettings.SelectedIndex == 0 ? -1 : Math.Max(0, Nav.SelectedIndex);
        var label = _railCollapsed ? Visibility.Collapsed : Visibility.Visible;
        int stops = _shown.Count(e => e.IsStop), warn = _shown.Count(e => !e.IsStop);
        int hw = _shown.Count(e => e.Time >= DateTime.Now.AddDays(-Summary.RecentDays) && e.Kind is CrashKind.HardwareError or CrashKind.GpuReset or CrashKind.DiskError);
        Nav.ItemsSource = new[]
        {
            new NavEntry("", Loc.T("Summary", "Özet"), "", label),
            new NavEntry("", Loc.T("Events", "Olaylar"), _current is null ? "" : $"{stops + warn}", label),
            new NavEntry("", Loc.T("Hardware", "Donanım"), _current is null || hw == 0 ? "" : $"{hw}", label),
            new NavEntry("", Loc.T("Changes", "Değişiklikler"), _current is null ? "" : $"{_current.Changes.Count}", label),
        };
        Nav.SelectedIndex = sel;
        bool settings = NavSettings.SelectedIndex == 0;
        NavSettings.ItemsSource = new[] { new NavEntry("\uE713", Loc.T("Settings", "Ayarlar"), "", label) };
        if (settings) NavSettings.SelectedIndex = 0;
    }

    private void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        int i = Nav.SelectedIndex;
        if (i < 0) return;
        NavSettings.SelectedIndex = -1;
        ShowOnly(i);
    }

    private void OnNavigateSettings(object sender, SelectionChangedEventArgs e)
    {
        if (NavSettings.SelectedIndex != 0) return;
        Nav.SelectedIndex = -1;
        LoadSettings();
        ShowOnly(4);
    }

    private void ShowOnly(int i)
    {
        PageSettings.Visibility = i == 4 ? Visibility.Visible : Visibility.Collapsed;
        PageSummary.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageEvents.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageHardware.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageChanges.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (i == 0) DrawHeat();
    }

    // ---- data ----

    /// <summary>Shows a fresh read of this PC (ignored while the example is on screen; it is kept for "Back to my PC").</summary>
    public void ShowSnapshot(Snapshot snap)
    {
        _real = snap;
        if (!_demo) Render(snap);
    }

    private void Render(Snapshot snap)
    {
        _current = snap;
        var sorted = snap.Events.OrderByDescending(e => e.Time).ToList();
        var now = DateTime.Now;
        _shown = sorted;
        _historyStart = snap.HistoryStart;
        _linked = ChangeCorrelation.Find(sorted, snap.Changes, snap.HistoryStart, now);
        var notes = Diagnosis.Explain(sorted, now, snap.MemoryTests).Concat(Diagnosis.ChangeNotes(_linked)).ToList();
        var shift = _linked.Count == 0 ? RateShiftDetector.Find(sorted, snap.HistoryStart, now) : null;
        notes.AddRange(Diagnosis.ShiftNotes(shift));
        int locked = _demo ? 0 : EventSource.LockedDumps;
        if (locked > 0 && Autostart.IsPackaged)
            notes.Add(Loc.T($"Windows lets only administrators open the {locked} newest crash dump(s). Stop codes still come from the log, but the driver at fault can't be found without them.",
                            $"Windows en yeni {locked} döküm dosyasını yalnız yöneticilerin açmasına izin veriyor. Durdurma kodları yine günlükten okunuyor ama bu dosyalar açılmadan suçlu sürücü bulunamaz."));
        _notes = notes;
        _verdict = Summary.Decide(sorted, now, snap.MemoryTests);

        ShowVerdict(_verdict, sorted.Count(e => e.IsStop && e.Time >= now.AddDays(-Summary.RecentDays)));
        ShowAttempt();
        ShowCauses(Causes.Split(sorted, now, snap.MemoryTests));
        ShowReadouts(sorted, now);
        DrawHeat();
        ShowReasons();
        ShowLists();
        ShowHardware(sorted, now, snap.MemoryTests);
        ShowChanges(snap.Changes, shift);
        BuildNav();

        LastRead.Text = _demo ? Loc.T("example data", "örnek veri") : Loc.T($"Updated {DateTime.Now:HH:mm}", $"Güncellendi {DateTime.Now:HH:mm}");
        DemoBanner.Visibility = _demo ? Visibility.Visible : Visibility.Collapsed;
        HeatNote.Text = Loc.T($"Windows keeps records back to {snap.HistoryStart:d MMMM yyyy}. Each square is a day; the darker, the more stops.",
                              $"Windows'un kayıtları {snap.HistoryStart:d MMMM yyyy} tarihine kadar gidiyor. Her kare bir gün; koyulaştıkça kapanma artar.");
    }

    // ---- summary: the verdict ----

    /// <summary>The instrument's graticule: a faint 24 px grid in the theme's own text colour, on the card colour.</summary>
    private Brush Graticule()
    {
        var line = ((SolidColorBrush)Ink).Color;
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x0C, line.R, line.G, line.B)), 0.6);
        var cell = new GeometryDrawing(R("CardBackgroundFillColorDefaultBrush", Colors.Transparent), pen, new RectangleGeometry(new Rect(0, 0, 24, 24)));
        return new DrawingBrush(cell) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 24, 24), ViewportUnits = BrushMappingMode.Absolute };
    }

    private void ShowVerdict(Verdict v, int stops30)
    {
        VerdictPanel.Background = Graticule();
        _tint = v.Level switch { VerdictLevel.Calm => Green, VerdictLevel.Warning => Amber, _ => Red };
        Headline.Text = v.Headline;
        FirstStep.Text = v.FirstStep;
        StepLabel.Text = v.Level == VerdictLevel.Calm ? Loc.T("Nothing to do", "Yapılacak bir şey yok") : Loc.T("First step", "İlk adım");
        Tried.Visibility = v.Level != VerdictLevel.Calm && !_demo ? Visibility.Visible : Visibility.Collapsed;

        int level = v.Confidence switch { Confidence.Strong => 3, Confidence.Moderate => 2, Confidence.Weak => 1, _ => 0 };
        EvidenceBar.Children.Clear();
        for (int i = 1; i <= 3; i++)
            EvidenceBar.Children.Add(new Rectangle { Width = 26, Height = 5, RadiusX = 1, RadiusY = 1, Margin = new Thickness(0, 0, 4, 0), Fill = i <= level ? _tint : Track });
        EvidenceText.Text = v.Confidence is { } c
            ? $"{Summary.ConfidenceName(c)} · {Loc.T("last 30 days", "son 30 gün")}"
            : Loc.T("Based on the last 30 days", "Son 30 güne göre");
        EvidenceBar.Visibility = level > 0 ? Visibility.Visible : Visibility.Collapsed;

        GaugeValue.Text = stops30.ToString();
        GaugeValue.Foreground = stops30 == 0 ? Green : _tint;
        GaugeCaption.Text = Loc.T("last 30 days", "son 30 gün"); GaugeCaption.FontSize = 10.5; GaugeCaption.MaxWidth = 80;
        DrawGauge(level / 3.0);
        AutomationProperties.SetName(Headline, $"{v.Headline}. {EvidenceText.Text}");
    }

    /// <summary>The lens: a graduated ring, an arc as long as the evidence is strong, the 30-day count in the middle.</summary>
    private void DrawGauge(double strength)
    {
        Gauge.Children.Clear();
        const double c = 75, r = 68, start = 135, sweep = 270;
        for (int i = 0; i <= 54; i++)
        {
            double a = (start + sweep * i / 54.0) * Math.PI / 180;
            bool major = i % 9 == 0;
            double r1 = major ? r - 9 : r - 5;
            Gauge.Children.Add(new Line
            {
                X1 = c + Math.Cos(a) * r1, Y1 = c + Math.Sin(a) * r1, X2 = c + Math.Cos(a) * r, Y2 = c + Math.Sin(a) * r,
                Stroke = major ? Ink3 : HairBrush, StrokeThickness = major ? 1.4 : 1,
            });
        }
        Gauge.Children.Add(Arc(c, r - 16, start, sweep, Track, 5));
        if (strength > 0) Gauge.Children.Add(Arc(c, r - 16, start, sweep * strength, _tint!, 5));
        var inner = new Ellipse { Width = 2 * (r - 26), Height = 2 * (r - 26), Stroke = HairBrush, StrokeThickness = 1 };
        Canvas.SetLeft(inner, c - (r - 26)); Canvas.SetTop(inner, c - (r - 26));
        Gauge.Children.Add(inner);
    }

    private static System.Windows.Shapes.Path Arc(double c, double r, double fromDeg, double sweepDeg, Brush stroke, double thickness)
    {
        double a0 = fromDeg * Math.PI / 180, a1 = (fromDeg + sweepDeg) * Math.PI / 180;
        var fig = new PathFigure { StartPoint = new Point(c + Math.Cos(a0) * r, c + Math.Sin(a0) * r) };
        fig.Segments.Add(new ArcSegment(new Point(c + Math.Cos(a1) * r, c + Math.Sin(a1) * r), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true));
        return new System.Windows.Shapes.Path { Data = new PathGeometry([fig]), Stroke = stroke, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    }

    private void ShowAttempt()
    {
        var last = _demo ? null : SeenStore.Load(SeenStore.DefaultPath).Attempts.LastOrDefault();
        AttemptText.Visibility = last is null ? Visibility.Collapsed : Visibility.Visible;
        if (last is not null) AttemptText.Text = AttemptResult.Of(last, _shown, _historyStart, DateTime.Now).Text;
    }

    private void OnTried(object sender, RoutedEventArgs args)
    {
        if (_verdict is null || _demo) return;
        var store = SeenStore.Load(SeenStore.DefaultPath);
        store.Attempts.Add(new Attempt(DateTime.Now, _verdict.FirstStep.Length > 90 ? _verdict.FirstStep[..90].TrimEnd() + "…" : _verdict.FirstStep));
        if (store.Attempts.Count > 20) store.Attempts.RemoveAt(0);
        try { store.Save(SeenStore.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Attempt not saved: " + e.Message); }
        ShowAttempt();
    }

    // ---- summary: evidence, figures, days, reasons ----

    private void ShowCauses(IReadOnlyList<CauseShare> split)
    {
        CausesList.Children.Clear();
        if (split.Count == 0)
        {
            CausesList.Children.Add(new TextBlock { Text = Loc.T("Nothing on record to weigh.", "Değerlendirilecek bir kayıt yok."), Foreground = Ink2, FontSize = 13.5 });
            return;
        }
        for (int i = 0; i < Math.Min(5, split.Count); i++)
        {
            var s = split[i];
            var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(138) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            var name = new TextBlock { Text = Causes.Name(s.Kind), FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, Foreground = i == 0 ? Ink : Ink2 };
            var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Rectangle { Fill = Track, RadiusX = 1, RadiusY = 1, Opacity = 0.5 });
            var fill = new Rectangle { Fill = i == 0 ? Accent : Ink3, RadiusX = 1, RadiusY = 1, HorizontalAlignment = HorizontalAlignment.Left };
            track.Children.Add(fill);
            track.SizeChanged += (_, e) => fill.Width = Math.Max(3, e.NewSize.Width * s.Share);
            var pct = Figure($"{s.Share * 100:0}%", 13.5);
            pct.HorizontalAlignment = HorizontalAlignment.Right; pct.VerticalAlignment = VerticalAlignment.Center; pct.Foreground = i == 0 ? Ink : Ink2;
            Grid.SetColumn(track, 1); Grid.SetColumn(pct, 2);
            g.Children.Add(name); g.Children.Add(track); g.Children.Add(pct);
            if (_technical) g.ToolTip = Loc.T($"{s.Signals} signal(s)", $"{s.Signals} işaret");
            AutomationProperties.SetName(g, $"{Causes.Name(s.Kind)} {s.Share * 100:0}%");
            CausesList.Children.Add(g);
        }
    }

    private void ShowReadouts(IReadOnlyList<CrashEvent> events, DateTime now)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-Summary.RecentDays)).ToList();
        Readouts.Children.Clear();
        var items = new[]
        {
            (CrashKind.BlueScreen, Loc.T("Blue screens", "Mavi ekran"), Red),
            (CrashKind.SuddenReset, Loc.T("Sudden resets", "Ani kapanma"), Amber),
            (CrashKind.PowerButton, Loc.T("Forced power-offs", "Zorla kapatma"), Amber),
            (CrashKind.HardwareError, Loc.T("Hardware errors", "Donanım hatası"), Red),
            (CrashKind.GpuReset, Loc.T("Graphics resets", "Ekran kartı sıfırlama"), Muted),
            (CrashKind.DiskError, Loc.T("Disk errors", "Disk hatası"), Muted),
        };
        for (int i = 0; i < items.Length; i++)
        {
            var (kind, label, tint) = items[i];
            int n = recent.Count(e => e.Kind == kind);
            bool right = i % 3 != 2;
            var cell = new Border { BorderBrush = HairBrush, BorderThickness = new Thickness(0, 1, right ? 1 : 0, 0), Padding = new Thickness(20, 14, 12, 14) };
            var p = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new Rectangle { Width = 6, Height = 6, Fill = n > 0 ? tint : HairBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Ink3, TextTrimming = TextTrimming.CharacterEllipsis });
            p.Children.Add(head);
            var figure = Figure(n.ToString(), 30);
            figure.FontWeight = FontWeights.SemiBold; figure.Margin = new Thickness(0, 4, 0, 0); figure.Foreground = n > 0 ? Ink : Ink3;
            p.Children.Add(figure);
            cell.Child = p;
            AutomationProperties.SetName(cell, $"{label}: {n}");
            Readouts.Children.Add(cell);
        }
    }

    private void OnHeatSize(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) DrawHeat();
    }

    /// <summary>
    /// A calendar of every day on record: weeks across, Monday to Sunday down. A square darkens with the stops
    /// that day; a day with only warnings gets a small dot; a day after which crashes rose gets an accent outline.
    /// </summary>
    private void DrawHeat()
    {
        Heatmap.Children.Clear();
        HeatLegend.Children.Clear();
        double w = Heatmap.ActualWidth;
        if (w <= 0 || _current is null) return;

        var first = _historyStart.Date.AddDays(-(((int)_historyStart.DayOfWeek + 6) % 7));
        var today = DateTime.Today;
        int weeks = (int)((today - first).TotalDays / 7) + 1;
        const double labelW = 34, top = 18, gap = 3;
        double cell = Math.Clamp((w - labelW) / weeks - gap, 6, 26);
        Heatmap.Height = top + 7 * (cell + gap) + 2;
        var stops = _shown.Where(e => e.IsStop).GroupBy(e => e.Time.Date).ToDictionary(g => g.Key, g => g.ToList());
        var warns = _shown.Where(e => !e.IsStop).GroupBy(e => e.Time.Date).ToDictionary(g => g.Key, g => g.Count());
        var linked = _linked.Select(s => s.Day.Date).ToHashSet();
        var color = ((SolidColorBrush)Red).Color;

        string[] days = Loc.IsTurkish ? ["Pzt", "", "Çar", "", "Cum", "", ""] : ["Mon", "", "Wed", "", "Fri", "", ""];
        for (int d = 0; d < 7; d++)
            if (days[d].Length > 0)
            {
                var t = new TextBlock { Text = days[d], FontSize = 10.5, Foreground = Ink3 };
                Canvas.SetLeft(t, 0); Canvas.SetTop(t, top + d * (cell + gap) + cell / 2 - 7);
                Heatmap.Children.Add(t);
            }

        string? lastMonth = null;
        for (int wk = 0; wk < weeks; wk++)
        {
            double x = labelW + wk * (cell + gap);
            var monday = first.AddDays(wk * 7);
            string month = monday.AddDays(3).ToString("MMM");
            if (month != lastMonth && x + 40 < w)
            {
                var m = new TextBlock { Text = month, FontSize = 10.5, Foreground = Ink3 };
                Canvas.SetLeft(m, x); Canvas.SetTop(m, 0);
                Heatmap.Children.Add(m);
                lastMonth = month;
            }
            for (int d = 0; d < 7; d++)
            {
                var day = monday.AddDays(d);
                if (day > today) break;
                bool before = day < _historyStart.Date;
                int n = stops.TryGetValue(day, out var list) ? list.Count : 0;
                Brush fill = before ? Brushes.Transparent
                    : n == 0 ? CellEmpty
                    : new SolidColorBrush(Color.FromArgb((byte)(n == 1 ? 0x80 : n == 2 ? 0xC0 : 0xFF), color.R, color.G, color.B));
                var r = new Rectangle { Width = cell, Height = cell, RadiusX = 2, RadiusY = 2, Fill = fill, Opacity = n == 0 ? 0.35 : 1 };
                if (linked.Contains(day)) { r.Stroke = Accent; r.StrokeThickness = 1.5; }
                string tip = $"{day:ddd d MMM yyyy}";
                if (n > 0) tip += "\n" + string.Join("\n", list!.Select(e => e.BugCheckCode is { } c ? $"{Loc.KindName(e.Kind)} · {BugCheckCatalog.NameOf(c)}" : Loc.KindName(e.Kind)));
                if (warns.TryGetValue(day, out int wn)) tip += "\n" + Loc.T($"{wn} warning(s)", $"{wn} uyarı");
                if (linked.Contains(day)) tip += "\n" + Loc.T("Installed that day; crashes rose after it.", "O gün kuruldu; sonrasında çökmeler arttı.");
                if (before) tip = Loc.T("Before the record starts", "Kayıt başlamadan önce");
                r.ToolTip = tip;
                double y = top + d * (cell + gap);
                Canvas.SetLeft(r, x); Canvas.SetTop(r, y);
                Heatmap.Children.Add(r);
                if (n == 0 && !before && wn > 0)
                {
                    var dot = new Ellipse { Width = 3, Height = 3, Fill = Ink3, IsHitTestVisible = false };
                    Canvas.SetLeft(dot, x + cell / 2 - 1.5); Canvas.SetTop(dot, y + cell / 2 - 1.5);
                    Heatmap.Children.Add(dot);
                }
            }
        }
        AutomationProperties.SetName(Heatmap, Loc.T($"Calendar of {weeks} weeks; {stops.Count} days with stops.", $"{weeks} haftalık takvim; {stops.Count} günde kapanma var."));

        HeatLegend.Children.Add(new TextBlock { Text = Loc.T("less", "az"), FontSize = 10.5, Foreground = Ink3, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        foreach (byte a in new byte[] { 0, 0x80, 0xC0, 0xFF })
            HeatLegend.Children.Add(new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 3, 0),
                Fill = a == 0 ? CellEmpty : new SolidColorBrush(Color.FromArgb(a, color.R, color.G, color.B)), Opacity = a == 0 ? 0.35 : 1 });
        HeatLegend.Children.Add(new TextBlock { Text = Loc.T("more", "çok"), FontSize = 10.5, Foreground = Ink3, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
    }

    private void ShowReasons()
    {
        bool all = _technical || _allReasons || _notes.Count <= 3;
        Reasons.ItemsSource = all ? _notes : _notes.Take(3).ToList();
        MoreReasons.Visibility = _technical || _notes.Count <= 3 ? Visibility.Collapsed : Visibility.Visible;
        MoreReasons.Content = _allReasons ? Loc.T("Show fewer", "Daha az göster") : Loc.T($"All reasons ({_notes.Count})", $"Tüm gerekçeler ({_notes.Count})");
    }

    private void OnMoreReasons(object sender, RoutedEventArgs e) { _allReasons = !_allReasons; ShowReasons(); }

    // ---- events ----

    private void ShowLists()
    {
        var stops = _shown.Where(e => e.IsStop).ToList();
        var warnings = _shown.Where(e => !e.IsStop).ToList();
        FilterStops.Content = Loc.T($"Crashes  {stops.Count}", $"Çökmeler  {stops.Count}");
        FilterWarnings.Content = Loc.T($"Warnings  {warnings.Count}", $"Uyarılar  {warnings.Count}");
        FilterWarnings.ToolTip = Loc.T("Signs that did not stop the PC: corrected hardware errors, graphics resets, disk errors.",
                                       "Bilgisayarı durdurmayan işaretler: düzeltilen donanım hataları, ekran kartı sıfırlamaları, disk hataları.");
        var rows = (_showWarnings ? warnings : stops).Select(e => ToRow(e, _technical)).ToList();
        Events.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _shown.Count == 0
            ? Loc.T("Windows has no blue screens, sudden resets or hardware errors on record.", "Windows'ta kayıtlı mavi ekran, ani kapanma ya da donanım hatası yok.")
            : Loc.T("Nothing here.", "Burada bir şey yok.");
        DemoButton.Visibility = _shown.Count == 0 && !_demo ? Visibility.Visible : Visibility.Collapsed;
        if (!_narrowEvents && rows.Count > 0) Events.SelectedIndex = 0;
        else if (rows.Count == 0) DetailBox.Visibility = _narrowEvents ? Visibility.Collapsed : Visibility.Hidden;
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (FilterWarnings is null || Events is null) return;
        _showWarnings = FilterWarnings.IsChecked == true;
        if (_current is not null) ShowLists();
    }

    /// <summary>Plain: what happened, in everyday words. Technical: the stop code, its hex value and the driver at fault.</summary>
    private Row ToRow(CrashEvent e, bool technical)
    {
        string sub;
        if (technical)
        {
            var parts = new List<string>();
            if (e.BugCheckCode is { } c) parts.Add($"{BugCheckCatalog.NameOf(c)} ({e.CodeText})");
            if (e.Dump?.Prime is { } p) parts.Add($"{p.Module.Name} · {Report.SourceName(p.Source)}");
            else if (e.Dump?.KernelOnly == true) parts.Add(Loc.T("no driver (Windows itself)", "sürücü yok (Windows'un kendisi)"));
            if (e.Whea is { } w) parts.Add(Report.WheaText(w));
            if (parts.Count == 0 && e.Detail is { } d) parts.Add(d);
            sub = string.Join("  ·  ", parts);
        }
        else
        {
            sub = e.BugCheckCode is { } c && BugCheckCatalog.Find(c) is { } info ? info.Meaning.TrimEnd('.')
                : e.Dump?.Prime is { } p ? Loc.T($"Points at {p.Module.Name}", $"{p.Module.Name} sürücüsünü gösteriyor")
                : e.Kind switch
                {
                    CrashKind.SuddenReset => Loc.T("Turned off with no warning", "Uyarısız kapandı"),
                    CrashKind.PowerButton => Loc.T("Power button held down", "Güç tuşuna basılı tutuldu"),
                    CrashKind.GpuReset => Loc.T("Screen may have gone black for a moment", "Ekran bir an kararmış olabilir"),
                    CrashKind.DiskError => Loc.T("A disk could not read or write", "Bir disk okuyamadı ya da yazamadı"),
                    CrashKind.HardwareError => e.IsStop ? Loc.T("The hardware stopped the PC", "Donanım bilgisayarı durdurdu") : Loc.T("Fixed by the hardware itself", "Donanım kendisi düzeltti"),
                    _ => "",
                };
        }
        string when = e.Time.Year == DateTime.Now.Year ? e.Time.ToString("dd MMM  HH:mm") : e.Time.ToString("dd MMM yyyy");
        Brush tint = e.Kind switch
        {
            CrashKind.BlueScreen => Red,
            CrashKind.SuddenReset or CrashKind.PowerButton => Amber,
            CrashKind.HardwareError when e.IsStop => Red,
            _ => Muted,
        };
        return new Row(e, Loc.KindName(e.Kind), sub, when, tint);
    }

    private async void OnSelectEvent(object sender, SelectionChangedEventArgs args)
    {
        if (Events.SelectedItem is not Row row) return;
        var e = row.Event;
        DTitle.Text = e.BugCheckCode is { } bc ? $"{row.Title} · {BugCheckCatalog.NameOf(bc)}" : row.Title;
        DWhen.Text = e.Time.ToString("dddd, d MMMM yyyy · HH:mm");

        var info = e.BugCheckCode is { } c ? BugCheckCatalog.Find(c) : null;
        DMeaning.Text = info?.Meaning ?? (e.Kind == CrashKind.BlueScreen
            ? Loc.T("A stop code this app does not describe yet. Search the code online.", "Bu uygulamanın henüz tanımadığı bir durdurma kodu. Kodu internette arat.")
            : Loc.KindMeaning(e.Kind));
        DAdvice.Text = info?.Advice ?? Loc.KindAdvice(e.Kind);
        DCause.Text = CauseText(e, null);
        DCauseLabel.Visibility = DCause.Visibility = DCause.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DAdviceLabel.Visibility = DAdvice.Visibility = DAdvice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DMeaningLabel.Visibility = DMeaning.Visibility = DMeaning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var tech = new List<string>();
        if (e.BugCheckCode is { } code)
        {
            tech.Add($"{Loc.T("Stop code", "Durdurma kodu"),-14}{e.CodeText}  {BugCheckCatalog.NameOf(code)}");
            var ps = e.Parameters ?? [];
            for (int i = 0; i < ps.Count; i++) tech.Add($"{"P" + (i + 1),-14}{ps[i]}");
        }
        if (e.Dump?.Prime is { } pm) tech.Add($"{Loc.T("Driver", "Sürücü"),-14}{pm.Module.Name}  [{Report.SourceName(pm.Source)}]");
        if (e.Whea is { } w) tech.Add($"{Loc.T("Hardware", "Donanım"),-14}{Report.WheaText(w)}");
        if (e.Detail is not null) tech.Add($"{Loc.T("Source", "Kaynak"),-14}{e.Detail}");
        if (e.DumpPath is not null) tech.Add($"{Loc.T("Dump", "Döküm"),-14}{e.DumpPath}");
        DTech.Text = string.Join("\n", tech);
        bool showTech = tech.Count > 0 && (_technical || e.BugCheckCode is not null);
        DTechLabel.Visibility = DTechBox.Visibility = showTech ? Visibility.Visible : Visibility.Collapsed;
        DDump.Tag = e.DumpPath;
        DDump.Visibility = e.DumpPath is not null && File.Exists(e.DumpPath) ? Visibility.Visible : Visibility.Collapsed;
        DDevices.Visibility = e.Dump?.Prime is not null || e.Kind == CrashKind.GpuReset || e.Whea?.Device is not null ? Visibility.Visible : Visibility.Collapsed;

        DetailBox.Visibility = Visibility.Visible;
        DetailScroll.ScrollToTop();
        if (_narrowEvents) { ListBoxFrame.Visibility = Visibility.Collapsed; Back.Visibility = Visibility.Visible; }

        if (!_demo && e.Dump?.Prime is { } p)
        {
            var found = await Task.Run(() => DriverInfo.Find(p.Module.Name));
            if (Events.SelectedItem is Row now && now.Event == e) DCause.Text = CauseText(e, found);
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        ListBoxFrame.Visibility = Visibility.Visible;
        DetailBox.Visibility = Visibility.Collapsed;
        Back.Visibility = Visibility.Collapsed;
        Events.SelectedIndex = -1;
    }

    private static string CauseText(CrashEvent e, DriverInfo? driver)
    {
        if (e.Dump is not { } d) return "";
        if (d.Prime is { } p)
        {
            string who = driver?.Company is { } c ? $"{p.Module.Name} ({c})" : p.Module.Name;
            string text = p.Source == EvidenceSource.BugCheckAddress
                ? Loc.T($"{who}: the crash happened inside this driver's code. Strong evidence.", $"{who}: çökme bu sürücünün kodunun içinde oldu. Güçlü kanıt.")
                : p.Source == EvidenceSource.InstructionPointer
                ? Loc.T($"{who}: the processor was inside this driver when Windows stopped. Weak evidence on its own.", $"{who}: Windows durduğunda işlemci bu sürücünün içindeydi. Tek başına zayıf kanıt.")
                : Loc.T($"{who}: this driver was running on the crashing thread. Moderate evidence: it may have been caught up in the crash rather than caused it.", $"{who}: bu sürücü çöken iş parçacığında çalışıyordu. Orta düzey kanıt: çökmeye yol açmamış, yalnızca ondan etkilenmiş de olabilir.");
            if (driver?.Devices is { Count: > 0 } devs)
                text += " " + Loc.T($"It drives: {string.Join(", ", devs.Take(3))}.", $"Çalıştırdığı cihaz: {string.Join(", ", devs.Take(3))}.");
            return text;
        }
        if (d.KernelOnly)
        {
            string text = Loc.T("No driver is implicated: the crash is inside Windows itself. That usually points at hardware (RAM, CPU, power) or a hang rather than a bad driver.",
                                "Hiçbir sürücü suçlanmıyor: çökme Windows'un kendi içinde. Bu genelde kötü bir sürücüden çok donanımı (RAM, işlemci, güç) ya da bir donmayı gösterir.");
            var leads = d.Leads.Take(2).Select(l => l.Module.Name).ToList();
            if (leads.Count > 0)
                text += " " + Loc.T($"Also on the crashing stack: {string.Join(", ", leads)} — a weak lead, worth noting if it repeats.", $"Çöken yığında ayrıca: {string.Join(", ", leads)} — zayıf bir ipucu, tekrar ederse önemli.");
            return text;
        }
        if (d.Suspects.Count == 0 && d.Modules.Count == 0)
            return Loc.T("Only the stop code could be read from this dump; Crashlens can't read further into this kind of dump.", "Bu döküm dosyasından yalnız durdurma kodu okunabildi; Crashlens bu tür dökümlerin ayrıntısını okuyamıyor.");
        return Loc.T("The dump was read, but it holds too little to name a driver.", "Döküm okundu ama bir sürücüyü işaret edecek kadar bilgi içermiyor.");
    }

    private void OnOpenDump(object sender, RoutedEventArgs args)
    {
        if (DDump.Tag is string path && File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void OnDeviceManager(object sender, RoutedEventArgs args)
    {
        try { Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); }
        catch (Win32Exception e) { Log.Write("Device Manager did not open: " + e.Message); }
    }

    // ---- hardware and changes ----

    private void ShowHardware(IReadOnlyList<CrashEvent> events, DateTime now, IReadOnlyList<MemoryTest> tests)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-Summary.RecentDays)).ToList();
        var whea = recent.Where(e => e.Kind == CrashKind.HardwareError).ToList();
        string clean = Loc.T("clean", "temiz");
        HwRow Part(string glyph, string name, List<CrashEvent> hits, string ok, Func<List<CrashEvent>, string> bad)
        {
            bool fatal = hits.Any(h => h.IsStop);
            return hits.Count == 0
                ? new HwRow(glyph, name, clean, Green, ok)
                : new HwRow(glyph, name, Loc.T($"{hits.Count} event(s)", $"{hits.Count} olay"), fatal ? Red : Amber, bad(hits));
        }
        var cpu = whea.Where(e => e.Whea?.Part == HardwarePart.Cpu).ToList();
        var mem = whea.Where(e => e.Whea?.Part == HardwarePart.Memory).ToList();
        var pcie = whea.Where(e => e.Whea?.Part is HardwarePart.Pcie or HardwarePart.Unknown).ToList();
        var gpu = recent.Where(e => e.Kind == CrashKind.GpuReset).ToList();
        var disk = recent.Where(e => e.Kind == CrashKind.DiskError).ToList();
        var lastTest = tests.OrderByDescending(t => t.Time).FirstOrDefault();

        var rows = new List<HwRow>
        {
            Part("", Loc.T("Processor", "İşlemci"), cpu, Loc.T("The processor reported no errors.", "İşlemci hata bildirmedi."),
                h => Diagnosis.HardwareNotes(h).Skip(1).FirstOrDefault() ?? Loc.T("The CPU reported errors.", "İşlemci hata bildirdi.")),
            Part("", Loc.T("Memory (RAM)", "Bellek (RAM)"), mem,
                lastTest is null ? Loc.T("No memory errors reported. Windows Memory Diagnostic has not run recently.", "Bellek hatası bildirilmedi. Windows Bellek Tanılama yakın zamanda çalışmadı.")
                : lastTest.Passed ? Loc.T($"No memory errors reported. Windows Memory Diagnostic passed on {lastTest.Time:d MMM}.", $"Bellek hatası bildirilmedi. Windows Bellek Tanılama {lastTest.Time:d MMM} tarihinde hata bulmadı.")
                : Loc.T($"Windows Memory Diagnostic found errors on {lastTest.Time:d MMM}.", $"Windows Bellek Tanılama {lastTest.Time:d MMM} tarihinde hata buldu."),
                h => Loc.T($"{h.Count} memory error(s) were corrected. Test the RAM without EXPO/XMP.", $"{h.Count} bellek hatası düzeltildi. RAM'i EXPO/XMP kapalıyken test et.")),
            Part("", Loc.T("PCIe devices", "PCIe cihazları"), pcie, Loc.T("No bus errors.", "Veri yolu hatası yok."),
                h => string.Join(", ", h.Select(e => e.Whea?.Device).OfType<string>().Distinct().Take(3).DefaultIfEmpty(Loc.T("A device reported errors.", "Bir cihaz hata bildirdi.")))),
            Part("", Loc.T("Graphics", "Ekran kartı"), gpu, Loc.T("The graphics driver never had to be reset.", "Ekran kartı sürücüsü hiç sıfırlanmadı."),
                h => Loc.T("The graphics driver stopped responding and Windows reset it. Reinstall it cleanly; remove any GPU overclock.", "Ekran kartı sürücüsü yanıt vermeyi kesti ve Windows onu sıfırladı. Sürücüyü temiz kur; ekran kartı hız aşırtmasını kaldır.")),
            Part("", Loc.T("Disks", "Diskler"), disk, Loc.T("No read or write errors.", "Okuma ya da yazma hatası yok."),
                h => Diagnosis.Explain(h, now).Skip(1).FirstOrDefault(n => n.Contains("disk", StringComparison.OrdinalIgnoreCase)) ?? Loc.T("A disk reported errors.", "Bir disk hata bildirdi.")),
        };
        if (lastTest is { Passed: false } && rows[1].State == clean)
            rows[1] = rows[1] with { State = Loc.T("test found errors", "test hata buldu"), Tint = Red };
        HardwareList.ItemsSource = rows;
    }

    private void ShowChanges(IReadOnlyList<ChangeEvent> changes, RateShift? shift)
    {
        var linked = new Dictionary<ChangeEvent, ChangeSuspect>();
        foreach (var s in _linked) foreach (var c in s.Changes) linked.TryAdd(c, s);
        // Crashes in the two weeks before and after each change: the raw figures behind the flag.
        var stopTimes = _shown.Where(e => e.Kind is CrashKind.BlueScreen or CrashKind.SuddenReset).Select(e => e.Time).ToList();
        (int B, int A) Around(DateTime t) => (stopTimes.Count(x => x >= t.AddDays(-ChangeCorrelation.WindowDays) && x < t),
                                              stopTimes.Count(x => x > t && x <= t.AddDays(ChangeCorrelation.WindowDays)));
        ColWhen.Text = Loc.T("Date", "Tarih");
        ColKind.Text = Loc.T("Kind", "Tür");
        ColName.Text = Loc.T("What was installed", "Ne kuruldu");
        ColAround.Text = Loc.T("Crashes (2 weeks before → after)", "Çökme (2 hafta önce → sonra)");
        ChangesList.ItemsSource = changes.OrderByDescending(c => c.Time).Select(c => new ChangeRow(
            c.Time.ToString("dd MMM yyyy"),
            c.Kind == ChangeKind.Driver ? Loc.T("Driver", "Sürücü") : Loc.T("Update", "Güncelleme"),
            c.Name,
            linked.TryGetValue(c, out var s)
                ? Loc.T($"Crashes {s.RateRatio:0.#}× more frequent after this ({s.Before} → {s.After} in two weeks)", $"Bundan sonra çökmeler {s.RateRatio:0.#} kat sıklaştı (iki haftada {s.Before} → {s.After})")
                : "",
            $"{Around(c.Time).B,2} → {Around(c.Time).A,-2}",
            Loc.T("Blue screens and sudden resets in the 14 days before and after.", "Öncesindeki ve sonrasındaki 14 günde mavi ekran ve ani kapanmalar."))).ToList();
        var finding = Diagnosis.ChangeNotes(_linked).Concat(Diagnosis.ShiftNotes(shift)).FirstOrDefault();
        ChangesFinding.Visibility = finding is null ? Visibility.Collapsed : Visibility.Visible;
        ChangesFindingText.Text = finding ?? "";
    }

    // ---- mode, options ----

    private void OnMode(object sender, RoutedEventArgs e)
    {
        if (ModeTech is null || ModePlain is null || _technical == (ModeTech.IsChecked == true)) return;
        _technical = ModeTech.IsChecked == true;
        if (_noSave) { if (_current is not null) Render(_current); return; }
        var store = SeenStore.Load(SeenStore.DefaultPath);
        store.Technical = _technical;
        try { store.Save(SeenStore.DefaultPath); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        if (_current is not null) Render(_current);
    }

    private void OnExport(object sender, RoutedEventArgs args)
    {
        if (_verdict is null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Crashlens-{(_demo ? "example" : "report")}-{DateTime.Now:yyyy-MM-dd}.txt",
            Filter = Loc.T("Text file", "Metin dosyası") + " (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        var text = Report.Build(new Report.Input(_shown, _notes, _verdict, _historyStart, DateTime.Now, version, Environment.OSVersion.Version.ToString()),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName, Environment.MachineName);
        try
        {
            File.WriteAllText(dialog.FileName, text);
            Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\"");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("Report not saved: " + e.Message);
            MessageBox.Show(this, Loc.T("The report could not be saved there. Try another folder.", "Rapor oraya kaydedilemedi. Başka bir klasör dene."), "Crashlens");
        }
    }

    private void OnDemo(object sender, RoutedEventArgs args) => ShowDemo();

    private bool _noSave;

    /// <summary>Screenshots: Simple or Technical wording without touching the saved choice.</summary>
    public void UseWording(bool technical)
    {
        _noSave = true;
        (technical ? ModeTech : ModePlain).IsChecked = true;
    }

    public void ShowDemo()
    {
        _demo = true;
        var (events, changes, start, tests) = DemoData.Build(DateTime.Now);
        Render(new Snapshot(events, changes, start, tests));
        Nav.SelectedIndex = 0;
    }

    private void OnDemoBack(object sender, RoutedEventArgs args)
    {
        _demo = false;
        if (_real is not null) Render(_real);
    }

    // ---- brand ----

    /// <summary>
    /// The interface takes its colours from the icon, the way Leica keeps its red to the badge: the crimson stays in
    /// the icon (and red keeps meaning "crash"), controls use the lens's warm ivory on dark and a warm graphite on
    /// light, and links use the soft coral of the icon's pulse line. Light or dark itself follows Windows.
    /// </summary>
    private void ApplyBrand()
    {
        var text = (TryFindResource("TextFillColorPrimaryBrush") as SolidColorBrush)?.Color ?? Colors.White;
        bool dark = (0.2126 * text.R + 0.7152 * text.G + 0.0722 * text.B) / 255 > 0.5;
        void Set(string key, uint argb) => Resources[key] = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        if (dark)
        {
            Set("AccentFillColorDefaultBrush", 0xFFEDE4D8);   // lens ivory
            Set("AccentFillColorSecondaryBrush", 0xFFF5EEE4);
            Set("AccentFillColorTertiaryBrush", 0xFFDCD2C4);
            Set("AccentTextFillColorPrimaryBrush", 0xFFF2A79D); // pulse coral, softened
            Set("TextOnAccentFillColorPrimaryBrush", 0xFF231A17);
        }
        else
        {
            Set("AccentFillColorDefaultBrush", 0xFF2B2422);   // warm graphite
            Set("AccentFillColorSecondaryBrush", 0xFF3D3431);
            Set("AccentFillColorTertiaryBrush", 0xFF4A403C);
            Set("AccentTextFillColorPrimaryBrush", 0xFF8A2D26); // icon crimson, deep
            Set("TextOnAccentFillColorPrimaryBrush", 0xFFFBF7F2);
        }
    }

    // ---- settings ----

    private void LabelSettings()
    {
        SettingsTitle.Text = Loc.T("Settings", "Ayarlar");
        SettingsLede.Text = Loc.T("Crashlens works on this PC only and sends nothing anywhere.", "Crashlens yalnızca bu bilgisayarda çalışır ve hiçbir yere bir şey göndermez.");
        SecStart.Text = Loc.T("Startup and notifications", "Başlangıç ve bildirimler");
        SetAutostartTitle.Text = Loc.T("Start with Windows", "Windows ile başlat");
        SetAutostartText.Text = Loc.T("Crashlens waits quietly in the notification area, so it sees the next crash as soon as the PC is back.", "Crashlens bildirim alanında sessizce bekler; böylece bilgisayar açılır açılmaz bir sonraki çökmeyi görür.");
        SetNotifyTitle.Text = Loc.T("Notify me after a crash", "Çökmeden sonra bildir");
        SetNotifyText.Text = Loc.T("A notification after a blue screen, sudden reset or graphics reset. Warnings that did not stop the PC stay in the window.", "Mavi ekran, ani kapanma ya da ekran kartı sıfırlamasından sonra bildirim. Bilgisayarı durdurmayan uyarılar pencerede kalır.");
        SecReport.Text = Loc.T("Report and example", "Rapor ve örnek");
        SetExportTitle.Text = Loc.T("Save a report", "Rapor kaydet");
        SetExportText.Text = Loc.T("A text file for a forum or a repair shop. Your user name, PC name and profile folder are left out.", "Forum ya da teknik servis için metin dosyası. Kullanıcı adın, bilgisayar adın ve profil klasörün yazılmaz.");
        SetExport.Content = Loc.T("Save…", "Kaydet…");
        SetDemoTitle.Text = Loc.T("Example data", "Örnek veri");
        SetDemoText.Text = Loc.T("See how Crashlens explains a PC with a faulty driver. Your own records are not touched.", "Crashlens'in hatalı sürücüsü olan bir bilgisayarı nasıl açıkladığını gör. Kendi kayıtlarına dokunulmaz.");
        SecDumps.Text = Loc.T("Crash dumps", "Döküm dosyaları");
        SetUnlockTitle.Text = Loc.T("Locked crash dumps", "Kilitli döküm dosyaları");
        SetUnlock.Content = Loc.T("Read (admin)…", "Oku (yönetici)…");
        SetDumpFolderTitle.Text = Loc.T("Dump folder", "Döküm klasörü");
        SetDumpFolderText.Text = Loc.T("The folder where Windows keeps small crash dumps; Crashlens reads them from here.", "Windows'un küçük döküm dosyalarını tuttuğu klasör; Crashlens onları buradan okur.");
        SetDumpFolder.Content = Loc.T("Open", "Aç");
        SecUpdates.Text = Loc.T("Updates", "Güncellemeler");
        SetUpdatesTitle.Text = Loc.T("Tell me when a new version is out", "Yeni sürüm çıkınca haber ver");
        SetCheck.Content = Loc.T("Check for updates", "Güncellemeleri denetle");
        UpdateNow.Content = Loc.T("Update now", "Şimdi güncelle");
        SecData.Text = Loc.T("Data and privacy", "Veri ve gizlilik");
        SetDataTitle.Text = Loc.T("What Crashlens keeps", "Crashlens neyi saklar");
        SetDataText.Text = Loc.T("One settings file (crashes already shown, your choices, fixes you tried) and a small log of its own errors.", "Tek bir ayar dosyası (gösterilen çökmeler, seçimlerin, denediğin çözümler) ve kendi hatalarının küçük bir günlüğü.");
        SetOpenData.Content = Loc.T("Settings file", "Ayar dosyası");
        SetOpenLog.Content = Loc.T("Error log", "Hata günlüğü");
        SetResetTitle.Text = Loc.T("Start fresh", "Sıfırdan başla");
        SetResetText.Text = Loc.T("Forgets the crashes already shown and the fixes you tried. The Windows records stay as they are.", "Gösterilen çökmeleri ve denediğin çözümleri unutur. Windows kayıtları olduğu gibi kalır.");
        SetReset.Content = Loc.T("Reset…", "Sıfırla…");
        SecAbout.Text = Loc.T("About", "Hakkında");
        SecFamily.Text = Loc.T("Also by Malthen", "Malthen'in diğer uygulamaları");
        SetPrivacy.Content = Loc.T("Privacy policy", "Gizlilik politikası");
    }

    private async void LoadSettings()
    {
        FamilyList.ItemsSource = Family();
        var store = SeenStore.Load(SeenStore.DefaultPath);
        SetNotify.IsChecked = store.Notifications;
        SetDemo.Content = _demo ? Loc.T("Back to my PC", "Bilgisayarıma dön") : Loc.T("Show", "Göster");

        int locked = EventSource.LockedDumps;
        SetUnlockRow.Visibility = Autostart.IsPackaged ? Visibility.Collapsed : Visibility.Visible;
        SetUnlock.IsEnabled = locked > 0;
        SetUnlockText.Text = locked > 0
            ? Loc.T($"Windows lets only administrators open {locked} newer dump(s). After one UAC prompt Crashlens copies them to your own AppData folder and reads them there.",
                    $"Windows {locked} yeni döküm dosyasını yalnızca yöneticilere açıyor. Tek bir UAC onayından sonra Crashlens onları senin AppData klasörüne kopyalayıp orada okur.")
            : Loc.T("Every dump on this PC can be read; nothing is locked.", "Bu bilgisayardaki tüm döküm dosyaları okunabiliyor; kilitli olan yok.");

        SetUpdates.IsEnabled = SetCheck.IsEnabled = AutoUpdate.Applies;
        SetUpdates.IsChecked = AutoUpdate.Applies && AutoUpdate.IsEnabled;
        string version = AutoUpdate.Current.ToString(3);
        SetUpdatesText.Text = Loc.T("Checks at most once a day. Nothing is installed until you choose “Update now”.", "Günde en fazla bir kez bakar. Sen “Şimdi güncelle” demeden hiçbir şey kurulmaz.");
        SetCheckTitle.Text = Loc.T($"Crashlens {version}", $"Crashlens {version}");
        if (_checkStatus is null)
            SetCheckText.Text = AutoUpdate.Applies
                ? Loc.T("Updates come from the official Crashlens releases on GitHub and install only if the file checks out.", "Güncellemeler GitHub'daki resmi Crashlens sürümlerinden gelir; yalnızca dosya doğrulanırsa kurulur.")
                : Loc.T("The Microsoft Store keeps Crashlens up to date.", "Crashlens'i Microsoft Store güncel tutar.");
        SetAboutTitle.Text = $"Crashlens {version}";
        string copyright = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyCopyrightAttribute), false)
            .OfType<System.Reflection.AssemblyCopyrightAttribute>().FirstOrDefault()?.Copyright ?? "© Malthen";
        SetAboutText.Text = Loc.T("Explains why a Windows PC crashed, in plain words.", "Bir Windows bilgisayarının neden çöktüğünü sade bir dille anlatır.") + "\n" + copyright;
        SetAutostart.IsChecked = await Autostart.IsOnAsync();
    }

    private async void OnSetAutostart(object sender, RoutedEventArgs e) => SetAutostart.IsChecked = await Autostart.SetAsync(SetAutostart.IsChecked == true);

    private void OnSetNotify(object sender, RoutedEventArgs e)
    {
        var store = SeenStore.Load(SeenStore.DefaultPath);
        store.Notifications = SetNotify.IsChecked == true;
        try { store.Save(SeenStore.DefaultPath); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Write("Setting not saved: " + x.Message); }
    }

    private void OnSetUpdates(object sender, RoutedEventArgs e) => AutoUpdate.IsEnabled = SetUpdates.IsChecked == true;

    private string? _checkStatus;
    private AutoUpdate.Release? _offered;

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        SetCheck.IsEnabled = false;
        SetCheckText.Text = _checkStatus = Loc.T("Checking…", "Denetleniyor…");
        try
        {
            var rel = await AutoUpdate.LatestAsync();
            if (rel is not null && rel.Version > AutoUpdate.Trim(AutoUpdate.Current))
            {
                SetCheckText.Text = _checkStatus = Loc.T($"Crashlens {rel.Version} is available.", $"Crashlens {rel.Version} çıktı.");
                OfferUpdate(rel);
            }
            else SetCheckText.Text = _checkStatus = Loc.T("You have the latest version.", "En son sürümü kullanıyorsun.");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            SetCheckText.Text = _checkStatus = Loc.T("Could not reach GitHub. Check the connection and try again.", "GitHub'a ulaşılamadı. Bağlantını kontrol edip yeniden dene.");
            Log.Write("Manual update check failed: " + ex.Message);
        }
        finally { SetCheck.IsEnabled = true; }
    }

    /// <summary>A newer version: say so on the summary and let the user decide.</summary>
    private void OfferUpdate(AutoUpdate.Release rel)
    {
        _offered = rel;
        bool checkable = rel.SetupUrl is not null && rel.Sha256 is not null;
        UpdateText.Text = checkable
            ? Loc.T($"Crashlens {rel.Version} is available. Updating takes a minute; Crashlens opens again by itself.", $"Crashlens {rel.Version} çıktı. Güncelleme bir dakika sürer; Crashlens kendiliğinden yeniden açılır.")
            : Loc.T($"Crashlens {rel.Version} is available.", $"Crashlens {rel.Version} çıktı.");
        UpdateNow.Content = checkable ? Loc.T("Update now", "Şimdi güncelle") : Loc.T("Open download page", "İndirme sayfasını aç");
        UpdateNow.IsEnabled = true;
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private async void OnUpdateNow(object sender, RoutedEventArgs e)
    {
        if (_offered is not { } rel) return;
        if (rel.SetupUrl is null || rel.Sha256 is null) { Open(rel.PageUrl); return; }
        UpdateNow.IsEnabled = false;
        UpdateText.Text = Loc.T("Downloading the update…", "Güncelleme indiriliyor…");
        try
        {
            var progress = new Progress<double>(f => UpdateText.Text = Loc.T($"Downloading the update… {f:P0}", $"Güncelleme indiriliyor… %{f * 100:0}"));
            if (await AutoUpdate.InstallAsync(rel, progress))
            {
                AllowClose = true;
                Application.Current.Shutdown();
                return;
            }
            UpdateText.Text = Loc.T("The download didn't match the published file, so it wasn't run. You can get the update from the download page.",
                                    "İndirilen dosya yayımlanan dosyayla eşleşmedi, bu yüzden çalıştırılmadı. Güncellemeyi indirme sayfasından alabilirsin.");
            UpdateNow.Content = Loc.T("Open download page", "İndirme sayfasını aç");
            _offered = rel with { SetupUrl = null };
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            UpdateText.Text = Loc.T("The update couldn't be downloaded: ", "Güncelleme indirilemedi: ") + ex.Message;
        }
        UpdateNow.IsEnabled = true;
    }

    private void OnSetDemo(object sender, RoutedEventArgs e)
    {
        if (_demo) OnDemoBack(sender, e); else ShowDemo();
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { Log.Write($"Could not open {target}: {e.Message}"); }
    }

    private void OnDumpFolder(object sender, RoutedEventArgs e) => Open(EventSource.DumpFolders().First());

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        if (File.Exists(SeenStore.DefaultPath)) Process.Start("explorer.exe", $"/select,\"{SeenStore.DefaultPath}\"");
        else Open(System.IO.Path.GetDirectoryName(SeenStore.DefaultPath)!);
    }

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        var log = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens", "log.txt");
        if (File.Exists(log)) Open(log);
        else MessageBox.Show(this, Loc.T("No errors so far: the log is empty.", "Şimdiye kadar hata yok: günlük boş."), "Crashlens");
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, Loc.T("Forget the crashes already shown and the fixes you tried?", "Gösterilen çökmeler ve denediğin çözümler unutulsun mu?"), "Crashlens",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var store = SeenStore.Load(SeenStore.DefaultPath);
        store.Seen.Clear();
        store.Attempts.Clear();
        store.FirstRunDone = false;
        try { store.Save(SeenStore.DefaultPath); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Write("Reset not saved: " + x.Message); }
        ShowAttempt();
    }

    private void OnPrivacy(object sender, RoutedEventArgs e) => Open("https://malthen.dev/privacy/crashlens");

    /// <summary>A sister app: opened if it is installed, otherwise its page on malthen.dev. No ads, no nagging: it lives in Settings only.</summary>
    private sealed record FamilyApp(string Name, string Text, string Action, string Target);

    private static IReadOnlyList<FamilyApp> Family()
    {
        string programs = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        FamilyApp App(string name, string text, string exe, string slug)
        {
            string path = System.IO.Path.Combine(programs, name, exe);
            return File.Exists(path)
                ? new(name, text, Loc.T("Open", "Aç"), path)
                : new(name, text, Loc.T("Learn more", "Göz at"), $"https://malthen.dev/ProjectDetail/{slug}");
        }
        return
        [
            App("Kestrel", Loc.T("Shows what starts with Windows and what slows it down, and cleans up safely. Handy when crashes come with a slow, cluttered PC.",
                                 "Windows ile neyin açıldığını ve neyin yavaşlattığını gösterir, güvenle temizler. Çökmelere yavaş ve dağınık bir bilgisayar eşlik ediyorsa işe yarar."), "Kestrel.exe", "kestrel"),
            App("Dusk", Loc.T("A calm shutdown timer: turn the PC off after a download or at a set time, without leaving it running all night.",
                              "Sakin bir kapatma zamanlayıcısı: bilgisayarı bir indirme bitince ya da belirli bir saatte kapatır, bütün gece açık kalmaz."), "Dusk.exe", "dusk"),
        ];
    }

    private void OnFamily(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FamilyApp app }) Open(app.Target);
    }


    // ---- layout ----

    /// <summary>Rail collapses to icons, panels stack, and an event opens over the list as the window narrows.</summary>
    private void OnWindowSize(object sender, SizeChangedEventArgs e)
    {
        // Big windows: scale everything together (text, spacing, the 1200 px column) up to 1.3×, so nothing ends up small.
        double scale = Math.Clamp(e.NewSize.Width / 1500.0, 1.0, 1.3);
        Zoom.ScaleX = Zoom.ScaleY = scale;
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome) chrome.CaptionHeight = 44 * scale;
        TitleRight.Margin = new Thickness(0, 0, 150 / scale, 0); // the caption buttons do not scale
        double w = e.NewSize.Width / scale;
        bool collapse = w < 900;
        if (collapse != _railCollapsed)
        {
            _railCollapsed = collapse;
            RailColumn.Width = new GridLength(collapse ? 64 : 232);
            ModeLabel.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
            
            ((FrameworkElement)ModePlain.Parent).Parent.SetValue(VisibilityProperty, collapse ? Visibility.Collapsed : Visibility.Visible);
            BuildNav();
        }
        double content = w - (collapse ? 64 : 232) - 64;

        bool stackPair = content < 760;
        PairGap.Width = new GridLength(stackPair ? 0 : 16);
        PairRight.Width = stackPair ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetRow(ReadoutBox, stackPair ? 1 : 0);
        Grid.SetColumn(ReadoutBox, stackPair ? 0 : 2);
        ReadoutBox.Margin = new Thickness(0, stackPair ? 16 : 0, 0, 0);
        GaugeHost.Visibility = content < 560 ? Visibility.Collapsed : Visibility.Visible;

        bool narrow = content < 820;
        if (narrow != _narrowEvents)
        {
            _narrowEvents = narrow;
            DetailGap.Width = new GridLength(narrow ? 0 : 16);
            ListCol.Width = new GridLength(narrow ? 1 : 5, GridUnitType.Star);
            DetailCol.Width = narrow ? new GridLength(0) : new GridLength(6, GridUnitType.Star);
            Grid.SetColumn(DetailBox, narrow ? 0 : 2);
            ListBoxFrame.Visibility = Visibility.Visible;
            Back.Visibility = Visibility.Collapsed;
            DetailBox.Visibility = narrow ? Visibility.Collapsed : (Events.SelectedItem is null ? Visibility.Hidden : Visibility.Visible);
        }
    }

    /// <summary>Renders the whole window, as it is on screen, to a PNG (for Store screenshots of the example data).</summary>
    public void SaveShot(string file)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var content = (FrameworkElement)Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
            dc.DrawRectangle(R("SolidBackgroundFillColorBaseBrush", Colors.Black), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        bmp.Render(bg);
        bmp.Render(content);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = File.Create(file);
        png.Save(f);
    }

    /// <summary>Captures the window as the screen shows it, title bar and caption buttons included.</summary>
    public void SaveScreen(string file)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int x = (int)(Left * dpi.DpiScaleX), y = (int)(Top * dpi.DpiScaleY), w = (int)(ActualWidth * dpi.DpiScaleX), h = (int)(ActualHeight * dpi.DpiScaleY);
        using var bmp = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>Opens a page by number (0 Summary, 1 Events, 2 Hardware, 3 Changes); used for screenshots.</summary>
    public void ShowPage(int i) { if (i == 4) NavSettings.SelectedIndex = 0; else Nav.SelectedIndex = i; }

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
        if (_demo) return;
        RefreshButton.IsEnabled = false;
        try { ShowSnapshot(await Task.Run(Snapshot.Read)); }
        finally { RefreshButton.IsEnabled = true; }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps watching from the tray; Quit is in the tray menu.
        if (!AllowClose) { e.Cancel = true; Hide(); HiddenToTray?.Invoke(); }
        base.OnClosing(e);
    }

}
