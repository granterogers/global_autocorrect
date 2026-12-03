using System.Runtime.InteropServices;
using System.Text;
using GlobalAutocorrect.Windows.Uia;

namespace GlobalAutocorrect.Windows.Targets;

/// <summary>Apps we never touch (8.4). The list is editable in settings.</summary>
public sealed class AppExclusions
{
    // games: any process with a full-screen exclusive window is also skipped (see IsFullScreen)
    public static IReadOnlyList<string> Defaults { get; } =
    [
        "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost", "OpenConsole", "wt",
        "Code", "Code - Insiders", "Cursor", "devenv", "rider64", "idea64", "pycharm64", "sublime_text", "notepad++",
        "KeePass", "KeePassXC", "1Password", "Bitwarden", "Dashlane",
        "mstsc", "msrdc", "vmconnect", "RemoteDesktopManager", "AnyDesk", "TeamViewer",
        "steam", "EpicGamesLauncher",
    ];

    /// <summary>
    /// D198 (user, 2026-12-01): code editors stay excluded (8.4) except on a prose file: the window title names a .md, .txt
    /// (or similar) file or an untitled one ("Untitled-1" in VS Code, "new 1" in Notepad++). Code is never corrected.
    /// Switch: Apps.ProseInCodeEditors.
    /// </summary>
    public static IReadOnlyList<string> ProseEditors { get; } = ["Code", "Code - Insiders", "Cursor", "notepad++", "sublime_text"];

    private static readonly System.Text.RegularExpressions.Regex ProseTitle = new(
        @"(?i)(\.(md|markdown|mdown|txt|text|rst|adoc|org|log)\b)|(^[*●\s]*(Untitled-\d+|new \d+|untitled)\b)",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>D198: the editor's window title shows a prose file (or an untitled one).</summary>
    public static bool IsProseFile(string? windowTitle) => !string.IsNullOrWhiteSpace(windowTitle) && ProseTitle.IsMatch(windowTitle);

    /// <summary>D198: an excluded code editor showing a prose file may be corrected.</summary>
    public static bool ProseException(string processName, string? windowTitle) =>
        GlobalAutocorrect.Core.Learning.Tunables.AppsProseInCodeEditors.On
        && ProseEditors.Contains(processName, StringComparer.OrdinalIgnoreCase) && IsProseFile(windowTitle);

    /// <summary>
    /// D214 (user: "Doesn't work in anydesk"): the remote-desktop apps stay excluded (8.4): the remote screen gives no text,
    /// and keys sent there land on another computer. Their own local text boxes are another matter: AnyDesk's chat box is
    /// an ordinary Edit control the user types into here. Only that: an Edit control (UIA 50004) that was read. Switch:
    /// Apps.RemoteDesktopTextBoxes.
    /// </summary>
    public static IReadOnlyList<string> RemoteDesktops { get; } = ["AnyDesk", "TeamViewer", "mstsc", "msrdc", "vmconnect", "RemoteDesktopManager"];

    /// <summary>D214: an excluded remote-desktop app's own Edit box (its chat box) may be corrected; nothing else in it.</summary>
    public static bool RemoteDesktopTextBox(UiaSnapshot s) =>
        GlobalAutocorrect.Core.Learning.Tunables.AppsRemoteDesktopTextBoxes.On
        && RemoteDesktops.Contains(s.ProcessName, StringComparer.OrdinalIgnoreCase)
        && s.ControlTypeId == 50004 && s.Status == ReadStatus.Ok;

    private static readonly HashSet<string> CellControlTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "data item", "item", "cell", "table", "data grid",
    };

    private readonly HashSet<string> _names;

    public AppExclusions(IEnumerable<string> processNames)
    {
        _names = new HashSet<string>(
            processNames.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
            StringComparer.OrdinalIgnoreCase);
    }

    public bool IsExcludedProcess(string processName) =>
        !string.IsNullOrEmpty(processName) && _names.Contains(processName);

    /// <summary>Excel with a cell/data item focused (8.4). Control type names come from UIA, en-GB.</summary>
    public static bool IsExcelCell(UiaSnapshot s) =>
        string.Equals(s.ProcessName, "EXCEL", StringComparison.OrdinalIgnoreCase)
        // Control type ids (DataItem 50029, Table 50036, DataGrid 50028) work in any Windows display language;
        // the localised names are kept as a fallback.
        && (s.ControlTypeId is 50029 or 50036 or 50028 || CellControlTypes.Contains(s.ControlType));

    /// <summary>Window rect equals its monitor's rect, excluding the desktop and shell windows.</summary>
    public static bool IsFullScreen(nint hwnd)
    {
        if (hwnd == 0) return false;

        var cls = new StringBuilder(64);
        if (Native.GetClassName(hwnd, cls, cls.Capacity) > 0)
        {
            string name = cls.ToString();
            if (name is "Progman" or "WorkerW") return false;
        }

        if (!Native.GetWindowRect(hwnd, out RECT window)) return false;
        nint monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        if (monitor == 0) return false;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!Native.GetMonitorInfo(monitor, ref info)) return false;

        RECT m = info.rcMonitor;
        return window.Left == m.Left && window.Top == m.Top && window.Right == m.Right && window.Bottom == m.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

#pragma warning disable SYSLIB1054 // DllImport is fine for these few calls.
    private static class Native
    {
        public const uint MONITOR_DEFAULTTONEAREST = 2;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int GetClassName(nint hwnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(nint hwnd, out RECT rect);

        [DllImport("user32.dll")]
        public static extern nint MonitorFromWindow(nint hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    }
#pragma warning restore SYSLIB1054
}
