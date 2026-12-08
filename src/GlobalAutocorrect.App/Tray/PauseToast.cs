using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using GlobalAutocorrect.App.Theme;
using Wpf.Ui.Controls;
using Window = System.Windows.Window;
using TextBlock = System.Windows.Controls.TextBlock;

namespace GlobalAutocorrect.App.Tray;

/// <summary>
/// D227 (user: "when i use the global shortcut to pause.. there should be an attractive and semi transparent pop from
/// the system tray to say correction is paused.. and give the key to unpause it"): a small rounded card that slides up
/// above the tray, says whether correction is paused or on, shows the shortcut as key caps, and fades away. It never
/// takes focus or clicks (the user is typing), and it follows the Windows light/dark mode.
/// </summary>
public sealed class PauseToast
{
    private Window? _window;
    private DispatcherTimer? _timer;

    /// <summary>The line under the title: what to press, split into key caps ("Ctrl+Alt+P" → Ctrl, Alt, P).</summary>
    public static (string Title, string Before, string[] Keys, string After) Text(bool paused, string shortcut) =>
        (paused ? "Corrections paused" : "Corrections on",
         "Press",
         shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
         paused ? "to resume" : "to pause");

    public void Show(bool paused, string shortcut, int showMs)
    {
        _timer?.Stop();
        _window?.Close();

        bool dark = ThemeService.IsWindowsDark();
        var n = Palette.For(dark);
        var text = Text(paused, shortcut);
        Color card = Palette.ToColor(n.SurfaceCard), fg = Palette.ToColor(n.TextPrimary), sub = Palette.ToColor(n.TextSecondary);
        Color accent = paused ? Palette.ToColor(Palette.PausedGrey) : Palette.ToColor(Palette.AccentPrimary);

        var badge = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x33, accent.R, accent.G, accent.B)),
            Child = new SymbolIcon(paused ? SymbolRegular.Pause24 : SymbolRegular.Play24)
            {
                FontSize = 18, Foreground = new SolidColorBrush(paused ? fg : accent),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var hint = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        hint.Children.Add(Words(text.Before, sub));
        for (int i = 0; i < text.Keys.Length; i++)
        {
            if (i > 0) hint.Children.Add(Words("+", sub));
            hint.Children.Add(new Border
            {
                Margin = new Thickness(2, 0, 2, 0), Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1, 1, 1, 2), VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(Palette.ToColor(n.BorderSoft)),
                Background = new SolidColorBrush(Palette.ToColor(n.SurfaceBase)),
                Child = new TextBlock { Text = text.Keys[i], FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(fg) },
            });
        }
        hint.Children.Add(Words(text.After, sub));

        var words = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = text.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(fg) });
        words.Children.Add(hint);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(badge);
        row.Children.Add(words);

        var shell = new Border
        {
            Margin = new Thickness(16),   // room for the shadow
            Padding = new Thickness(14, 10, 18, 10),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B)),
            Background = new SolidColorBrush(Color.FromArgb(0xD9, card.R, card.G, card.B)),   // semi-transparent
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = dark ? 0.5 : 0.22, Color = Colors.Black },
            Child = row,
            RenderTransform = new TranslateTransform(0, 14),
            // D240 (user's screenshot: a card several times the size of its two lines): the card hugs its content, and the
            // window is exactly the card's size (below), whatever size the theme gives a new window.
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        shell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Focusable = false, IsHitTestVisible = false, SizeToContent = SizeToContent.Manual,
            MinWidth = 0, MinHeight = 0, Width = shell.DesiredSize.Width, Height = shell.DesiredSize.Height,
            Content = shell, Opacity = 0, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
        };
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            SetWindowLongPtr(h, GWL_EXSTYLE, GetWindowLongPtr(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
        };
        w.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;   // bottom right, just above the tray
            w.Left = area.Right - w.ActualWidth - 4;
            w.Top = area.Bottom - w.ActualHeight - 4;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            shell.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        };
        _window = w;
        w.Show();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(showMs) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) => { w.Close(); if (_window == w) _window = null; };
            w.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        _timer.Start();
    }

    /// <summary>The pop-up on screen now, if any (tests).</summary>
    public Window? Shown => _window;

    public void Close()
    {
        _timer?.Stop();
        _window?.Close();
        _window = null;
    }

    private static TextBlock Words(string s, Color c) => new()
    {
        Text = s, FontSize = 12.5, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(c),
    };

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

#pragma warning disable SYSLIB1054
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern long SetWindowLongPtr(IntPtr hWnd, int index, long value);
#pragma warning restore SYSLIB1054
}
