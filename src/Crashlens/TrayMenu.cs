using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Crashlens;

/// <summary>The tray's right-click card, drawn in the app's own style (Windows' plain menu looks foreign next to
/// the rest; same family as Kestrel): logo, name and state on top, the few useful actions, quit at the bottom.
/// Opens just above the cursor, closes when it loses focus or on Escape.</summary>
sealed class TrayMenu : Window
{
    public sealed record Entry(string Glyph, string Label, Action Act, bool Enabled = true);

    bool _closing;

    /// <summary>An entry of null draws a divider.</summary>
    public TrayMenu(string name, string icon, string state, IEnumerable<Entry?> entries)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = name;
        Deactivated += (_, _) => { if (!_closing) Close(); };
        Closing += (_, _) => _closing = true;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var stack = new StackPanel { MinWidth = 200, Margin = new Thickness(4) };

        var head = new DockPanel { Margin = new Thickness(10, 8, 12, 8) };
        // The sharpest frame of the .ico, not the first (16 px) one.
        var frames = BitmapDecoder.Create(new Uri(icon), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames;
        var logo = new Image { Source = frames.OrderByDescending(f => f.PixelWidth).First(), Width = 24, Height = 24 };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        head.Children.Add(logo);
        var names = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(name, 13, FontWeights.SemiBold, "TextFillColorPrimaryBrush"));
        if (state.Length > 0) names.Children.Add(Text(state, 12, FontWeights.Normal, "TextFillColorSecondaryBrush"));
        head.Children.Add(names);
        stack.Children.Add(head);
        stack.Children.Add(Divider());

        foreach (var e in entries) stack.Children.Add(e is null ? Divider() : Item(e));

        var card = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = stack, Margin = new Thickness(16),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Content = card;

        Loaded += (_, _) =>
        {
            var p = System.Windows.Forms.Control.MousePosition;
            var src = PresentationSource.FromVisual(this);
            double sx = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = src?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
            var wa = System.Windows.Forms.Screen.FromPoint(p).WorkingArea;
            Left = Math.Max(wa.Left * sx, Math.Min(p.X * sx - ActualWidth + 16, wa.Right * sx - ActualWidth));
            Top = Math.Max(wa.Top * sy, Math.Min(p.Y * sy - ActualHeight + 16, wa.Bottom * sy - ActualHeight));
            if (SystemParameters.ClientAreaAnimation) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        };
    }

    /// <summary>Opens a fresh menu, closing one left open.</summary>
    public static void Open(ref TrayMenu? current, TrayMenu next)
    {
        current?.Close();
        current = next;
        next.Show();
        next.Activate();
    }

    static TextBlock Text(string s, double size, FontWeight weight, string brush)
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    static Border Divider()
    {
        var b = new Border { Height = 1, Margin = new Thickness(4, 3, 4, 3) };
        b.SetResourceReference(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        return b;
    }

    Button Item(Entry e)
    {
        var d = new DockPanel();
        var icon = new TextBlock { Text = e.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Width = 26, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        d.Children.Add(icon);
        d.Children.Add(Text(e.Label, 13, FontWeights.Normal, "TextFillColorPrimaryBrush"));
        var b = new Button
        {
            Content = d, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 14, 7),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(0),
            IsEnabled = e.Enabled, Opacity = e.Enabled ? 1 : 0.45,
        };
        System.Windows.Automation.AutomationProperties.SetName(b, e.Label);
        b.Click += (_, _) => { if (!_closing) Close(); e.Act(); };
        return b;
    }
}
