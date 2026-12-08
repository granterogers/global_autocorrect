using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlobalAutocorrect.App.ViewModels;
using GlobalAutocorrect.Core.Feedback;
using Wpf.Ui.Controls;

namespace GlobalAutocorrect.App.Views;

/// <summary>
/// D236: "Report a problem". Ctrl+V with a picture on the clipboard adds it as the screenshot (text pastes as usual).
/// </summary>
public partial class ReportWindow : FluentWindow
{
    private readonly ReportViewModel _vm;

    public ReportWindow(ReportViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReportViewModel.ScreenshotPng)) ShowScreenshot();
        };
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        try
        {
            if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } image) return;
            _vm.ScreenshotPng = Png(image);
            e.Handled = true;
        }
        catch (System.Runtime.InteropServices.COMException) { }   // the clipboard was busy: the user can press again
    }

    /// <summary>The picture as PNG, scaled down until it fits the report's limit.</summary>
    public static byte[] Png(BitmapSource image)
    {
        BitmapSource source = image;
        for (int i = 0; i < 4; i++)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            if (ms.Length <= BugReport.MaxScreenshotBytes) return ms.ToArray();
            source = new TransformedBitmap(image, new ScaleTransform(Math.Pow(0.6, i + 1), Math.Pow(0.6, i + 1)));
        }
        var last = new JpegBitmapEncoder { QualityLevel = 70 };
        last.Frames.Add(BitmapFrame.Create(source));
        using var jpg = new MemoryStream();
        last.Save(jpg);
        return jpg.ToArray();
    }

    private void ShowScreenshot()
    {
        if (_vm.ScreenshotPng is not { } png) { ScreenshotImage.Source = null; return; }
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        ScreenshotImage.Source = bmp;
    }
}
