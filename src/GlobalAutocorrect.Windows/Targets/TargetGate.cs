using System.Runtime.InteropServices;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Windows.Uia;

namespace GlobalAutocorrect.Windows.Targets;

/// <summary>Decides whether the focused target may be touched at all (8.3, 8.4, 10.8).</summary>
public static class TargetGate
{
    public static Func<UiaSnapshot, TargetStatus?> Create(
        AppExclusions exclusions,
        Func<int, bool>? isElevated = null,
        Func<bool>? foregroundIsFullScreen = null,
        Func<string?>? foregroundTitle = null)
    {
        isElevated ??= IntegrityLevel.IsElevatedAboveUs;
        foregroundIsFullScreen ??= () => AppExclusions.IsFullScreen(Native.GetForegroundWindow());
        foregroundTitle ??= () => Native.Title(Native.GetForegroundWindow());

        return s =>
        {
            if ((exclusions.IsExcludedProcess(s.ProcessName) && !AppExclusions.ProseException(s.ProcessName, foregroundTitle()) && !AppExclusions.RemoteDesktopTextBox(s))   // D198, D214
                || AppExclusions.IsExcelCell(s)
                || foregroundIsFullScreen()) return TargetStatus.Excluded;
            if (isElevated(s.ProcessId)) return TargetStatus.Elevated;
            return null;
        };
    }

#pragma warning disable SYSLIB1054 // DllImport is fine for this one call.
    private static class Native
    {
        [DllImport("user32.dll")]
        public static extern nint GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int max);

        public static string? Title(nint hwnd)
        {
            if (hwnd == 0) return null;
            var sb = new System.Text.StringBuilder(512);
            return GetWindowText(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : null;
        }
    }
#pragma warning restore SYSLIB1054
}
