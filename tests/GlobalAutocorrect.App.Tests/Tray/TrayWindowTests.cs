using GlobalAutocorrect.App.Tray;
using Xunit;

namespace GlobalAutocorrect.App.Tests.Tray;

/// <summary>
/// D202 (sandbox: about 3 s after the app started, typing went to the tray's hidden window, "GlobalAutocorrect.Tray"). The
/// tray's message window is never visible and never activated, so it can't take the focus from the field being typed in.
/// </summary>
public sealed class TrayWindowTests
{
    [Fact]
    public void R5_6_D202_TheTraysHiddenWindowCanNeverTakeTheFocus()
    {
        var p = NativeTrayIcon.MessageWindowParameters();
        Assert.Equal(0, p.WindowStyle & NativeTrayIcon.WS_VISIBLE);
        Assert.NotEqual(0, p.ExtendedWindowStyle & NativeTrayIcon.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, p.ExtendedWindowStyle & NativeTrayIcon.WS_EX_TOOLWINDOW);
        Assert.Equal(new IntPtr(-3), p.ParentWindow);   // HWND_MESSAGE: a message-only window
    }
}
