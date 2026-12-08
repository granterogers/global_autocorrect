using GlobalAutocorrect.App.Tray;
using Microsoft.Win32;
using Xunit;

namespace GlobalAutocorrect.App.Tests.Tray;

public class TrayTests
{
    private const string TestKey = @"Software\GlobalAutocorrectTests\Run";
    private const string FakeExe = @"C:\Program Files\Global Autocorrect\GlobalAutocorrect.exe";

    [Fact]
    public void R8_1_StartupRegistrationRoundTrip()
    {
        try
        {
            var reg = new StartupRegistration(TestKey, FakeExe);
            Assert.False(reg.IsEnabled);

            Assert.True(reg.Apply(true));
            Assert.True(reg.IsEnabled);
            using (var key = Registry.CurrentUser.OpenSubKey(TestKey))
                Assert.Equal("\"" + FakeExe + "\"", key!.GetValue(StartupRegistration.ValueName) as string);

            // Applying twice is harmless, and a new instance sees the same state.
            Assert.True(reg.Apply(true));
            Assert.True(new StartupRegistration(TestKey, FakeExe).IsEnabled);

            Assert.True(reg.Apply(false));
            Assert.False(reg.IsEnabled);
            using (var key = Registry.CurrentUser.OpenSubKey(TestKey))
                Assert.Null(key?.GetValue(StartupRegistration.ValueName));

            // Turning it off when nothing was written must not throw.
            Assert.True(new StartupRegistration(@"Software\GlobalAutocorrectTests\DoesNotExist", FakeExe).Apply(false));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\GlobalAutocorrectTests", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void R8_1_StartupRegistrationDefaultsToTheUserRunKey()
    {
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", StartupRegistration.DefaultKeyPath);
        Assert.Equal("GlobalAutocorrect", StartupRegistration.ValueName);
    }

    [Fact]
    public void R8_2_TooltipReflectsPausedState()
    {
        Assert.Equal("Global Autocorrect \u2014 on", TrayController.TooltipFor(false));
        Assert.Equal("Global Autocorrect \u2014 paused", TrayController.TooltipFor(true));
    }

    [Fact]
    public void R8_2_D227_PausePopUpSaysWhichKeysResume()
    {
        var paused = PauseToast.Text(true, "Ctrl+Alt+P");
        Assert.Equal("Corrections paused", paused.Title);
        Assert.Equal(["Ctrl", "Alt", "P"], paused.Keys);
        Assert.Equal("to resume", paused.After);
        var on = PauseToast.Text(false, "Ctrl + Shift + F12");
        Assert.Equal("Corrections on", on.Title);
        Assert.Equal(["Ctrl", "Shift", "F12"], on.Keys);
        Assert.Equal("to pause", on.After);
    }

    [Fact]
    public void R8_2_D240_PausePopUpIsTheSizeOfItsContent()
    {
        // D240 (user's screenshot: the card filled a window several times the size of its two lines).
        WpfApp.Run(_ =>
        {
            var toast = new PauseToast();
            toast.Show(true, "Ctrl+Alt+P", 2500);
            var w = Assert.IsType<System.Windows.Window>(toast.Shown, exactMatch: false);
            Assert.True(w.Width is > 150 and < 420, $"width {w.Width}");
            Assert.True(w.Height is > 40 and < 130, $"height {w.Height}");
            toast.Close();
        });
    }
}
