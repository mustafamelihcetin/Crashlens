using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Crashlens.Core;

namespace Crashlens;

public partial class MainWindow : Window
{
    public bool AllowClose { get; set; }

    private sealed record Row(CrashEvent Event, string Title, string When, Brush Dot);

    private static readonly Brush Red = Frozen(Color.FromRgb(0xE5, 0x48, 0x3D));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xE0, 0x9B, 0x2D));
    private static readonly Brush Violet = Frozen(Color.FromRgb(0x8A, 0x6C, 0xE0));

    public MainWindow()
    {
        InitializeComponent();
        Subtitle.Text = Loc.T("Reading the Windows log…", "Windows günlüğü okunuyor…");
        DMeaningLabel.Text = Loc.T("WHAT IT MEANS", "NE ANLAMA GELİR");
        DAdviceLabel.Text = Loc.T("WHAT TO TRY", "NE DENENMELİ");
        AutoStart.Content = Loc.T("Start with Windows and warn me after a crash", "Windows ile başlat, çökmeden sonra beni uyar");
        Refresh.Content = Loc.T("Refresh", "Yenile");
        DDump.Content = Loc.T("Show crash dump", "Döküm dosyasını göster");
        AutoStart.IsChecked = Autostart.IsOn;
        Detail.Visibility = Visibility.Hidden;
    }

    public void Show(IReadOnlyList<CrashEvent> events)
    {
        var sorted = events.OrderByDescending(e => e.Time).ToList();
        Notes.ItemsSource = Diagnosis.Explain(sorted, DateTime.Now);
        Subtitle.Text = sorted.Count == 0
            ? Loc.T("No crashes in the last 6 months.", "Son 6 ayda çökme yok.")
            : Loc.T($"{sorted.Count} unplanned stops in the last 6 months", $"Son 6 ayda {sorted.Count} plansız kapanma");
        List.ItemsSource = sorted.Select(ToRow).ToList();
        if (sorted.Count > 0) List.SelectedIndex = 0;
    }

    private static Row ToRow(CrashEvent e)
    {
        string title = e.BugCheckCode is { } c
            ? $"{Loc.KindName(e.Kind)} · {BugCheckCatalog.NameOf(c)}"
            : Loc.KindName(e.Kind);
        var dot = e.Kind switch { CrashKind.BlueScreen => Red, CrashKind.HardwareError => Violet, _ => Amber };
        return new Row(e, title, e.Time.ToString("dddd, d MMMM yyyy · HH:mm"), dot);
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
        DAdviceLabel.Visibility = DAdvice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var tech = new List<string>();
        if (e.BugCheckCode is not null) tech.Add($"{e.CodeText}  ({string.Join(", ", e.Parameters ?? [])})");
        if (e.Detail is not null) tech.Add(e.Detail);
        DTech.Text = string.Join("\n", tech);
        DDump.Visibility = e.DumpPath is not null && File.Exists(e.DumpPath) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOpenDump(object sender, RoutedEventArgs args)
    {
        if (List.SelectedItem is Row { Event.DumpPath: { } path } && File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void OnAutostart(object sender, RoutedEventArgs args) => Autostart.IsOn = AutoStart.IsChecked == true;

    private async void OnRefresh(object sender, RoutedEventArgs args)
    {
        Refresh.IsEnabled = false;
        Show(await Task.Run(() => EventSource.Read()));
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
