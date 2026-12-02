using System.Runtime.InteropServices;
using System.Text;
using Interop.UIAutomationClient;

namespace GlobalAutocorrect.Windows.Uia;

/// <summary>
/// D199 (user, 2026-12-01: support Notepad++ and LibreOffice): two kinds of editor don't give UI Automation their text, so
/// the reader asks them their own way, only when UIA has no text pattern for the focused field:
/// <list type="bullet">
/// <item>Scintilla (Notepad++, SciTE, many editors): the window's own messages, WM_GETTEXT and SCI_GETCURRENTPOS.</item>
/// <item>IAccessible2 (LibreOffice, and other apps built on it): the focused paragraph's IAccessibleText, reached through
/// the MSAA object UI Automation already has for it.</item>
/// </list>
/// Writing is unchanged (key presses, as everywhere). Switches: Apps.ScintillaReader, Apps.Ia2Reader.
/// </summary>
public static class NonUiaReaders
{
    private const int LegacyIAccessiblePatternId = 10018;
    private const int MaxScintillaChars = 200_000;   // a long log file: not read on every key

    internal static UiaSnapshot? Read(IUIAutomationElement el, int pid, string proc, string type, int beforeChars, int afterChars)
    {
        if (Core.Learning.Tunables.AppsScintillaReader.On && Scintilla(pid, proc, beforeChars, afterChars) is { } s) return s;
        if (Core.Learning.Tunables.AppsIa2Reader.On && Ia2(el, pid, proc, type, beforeChars, afterChars) is { } a) return a;
        return null;
    }

    // ---- Scintilla -----------------------------------------------------------------------------------------------------

    private const uint WM_GETTEXT = 0x000D, WM_GETTEXTLENGTH = 0x000E;
    private const uint SCI_GETCURRENTPOS = 2008, SCI_GETANCHOR = 2009, SCI_GETCODEPAGE = 2137;

    private static UiaSnapshot? Scintilla(int pid, string proc, int beforeChars, int afterChars)
    {
        nint hwnd = FocusedWindow();
        if (hwnd == 0 || !ClassIs(hwnd, "Scintilla")) return null;
        if (!SendTimeout(hwnd, WM_GETTEXTLENGTH, 0, 0, out nint len) || len < 0 || len > MaxScintillaChars) return null;
        if (!SendTimeout(hwnd, SCI_GETCURRENTPOS, 0, 0, out nint pos) || !SendTimeout(hwnd, SCI_GETANCHOR, 0, 0, out nint anchor)) return null;
        if (pos != anchor) return UiaSnapshot.Fail(ReadStatus.CaretUnknown, pid, proc, "edit");   // a selection: not a caret (10.6.c)
        SendTimeout(hwnd, SCI_GETCODEPAGE, 0, 0, out nint codePage);
        var buffer = new StringBuilder((int)len + 1);
        if (SendMessageTimeoutText(hwnd, WM_GETTEXT, (nint)(len + 1), buffer, 0x0002, 200, out _) == 0) return null;   // SMTO_ABORTIFHUNG
        string text = buffer.ToString();
        int caret = CharIndex(text, (int)pos, codePage == 65001);
        if (caret < 0 || caret > text.Length) return UiaSnapshot.Fail(ReadStatus.CaretUnknown, pid, proc, "edit");
        string before = text[Math.Max(0, caret - beforeChars)..caret], after = text[caret..Math.Min(text.Length, caret + afterChars)];
        var caretRect = SystemCaret.Pick(null, SystemCaret.Read(pid));
        return new UiaSnapshot(ReadStatus.Ok, before, after, "Scintilla", pid, proc, "edit", $"sci.{hwnd}", caretRect, 50004, ClassName: "Scintilla", FrameworkId: "Win32");
    }

    /// <summary>Scintilla positions count bytes of the document's encoding (UTF-8 in Notepad++); the reader counts characters.</summary>
    public static int CharIndex(string text, int bytePos, bool utf8)
    {
        if (!utf8) return bytePos;   // a single-byte code page: one byte, one character
        int bytes = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (bytes >= bytePos) return bytes == bytePos ? i : -1;
            int cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            bytes += cp < 0x80 ? 1 : cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
            if (cp >= 0x10000) i++;
        }
        return bytes == bytePos ? text.Length : -1;
    }

    // ---- IAccessible2 ----------------------------------------------------------------------------------------------------

    private static readonly Guid IID_IAccessible = new("618736e0-3c3d-11cf-810c-00aa00389b71");
    private static readonly Guid IID_IAccessible2 = new("E89F726E-C4F4-4c19-BB19-B647D7FA8478");

    private static UiaSnapshot? Ia2(IUIAutomationElement el, int pid, string proc, string type, int beforeChars, int afterChars)
    {
        // Each step that finds nothing says which in Source (a step name, never text), for the diagnostics log.
        UiaSnapshot No(string step) => UiaSnapshot.Fail(ReadStatus.NoTextPattern, pid, proc, type) with { Source = "ia2:" + step };
        if (el.GetCurrentPattern(LegacyIAccessiblePatternId) is not IUIAutomationLegacyIAccessiblePattern legacy) return No("no-msaa");
        object? acc;
        try { acc = legacy.GetIAccessible(); } catch (COMException e) { return No($"msaa-{e.HResult:X8}"); }
        if (acc is null) return No("no-iaccessible");
        if (acc is not IServiceProvider sp) return No("no-service-provider");
        Guid service = IID_IAccessible, iid = IID_IAccessible2;
        int hr = sp.QueryService(ref service, ref iid, out nint ia2);
        if (hr != 0 || ia2 == 0) return No($"no-ia2-{hr:X8}");
        try
        {
            if (Marshal.GetObjectForIUnknown(ia2) is not IAccessibleText text) return No("no-text");
            if (text.get_nSelections(out int selections) == 0 && selections > 0) return UiaSnapshot.Fail(ReadStatus.CaretUnknown, pid, proc, type);
            if (text.get_caretOffset(out int caret) != 0 || caret < 0) return UiaSnapshot.Fail(ReadStatus.CaretUnknown, pid, proc, type);
            if (text.get_nCharacters(out int n) != 0 || n < caret) return No("length");
            text.get_text(Math.Max(0, caret - beforeChars), caret, out string? before);
            text.get_text(caret, Math.Min(n, caret + afterChars), out string? after);
            string rid = string.Join('.', (int[]?)el.GetRuntimeId() ?? []);
            var caretRect = SystemCaret.Pick(null, SystemCaret.Read(pid));
            return new UiaSnapshot(ReadStatus.Ok, before ?? "", after ?? "", "IAccessible2", pid, proc, type, rid, caretRect, el.CurrentControlType,
                ClassName: el.CurrentClassName ?? "", FrameworkId: "IAccessible2");
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return No(e.GetType().Name); }
        finally { Marshal.Release(ia2); }
    }

    // ---- Win32 -----------------------------------------------------------------------------------------------------------

    private static nint FocusedWindow()
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        uint thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        return GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : 0;
    }

    private static bool ClassIs(nint hwnd, string name)
    {
        var sb = new StringBuilder(64);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 && string.Equals(sb.ToString(), name, StringComparison.Ordinal);
    }

    private static bool SendTimeout(nint hwnd, uint msg, nint w, nint l, out nint result) =>
        SendMessageTimeout(hwnd, msg, w, l, 0x0002, 200, out result) != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize, flags;
        public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

#pragma warning disable SYSLIB1054 // DllImport is fine for these few calls.
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeoutText(nint hwnd, uint msg, nint w, StringBuilder l, uint flags, uint ms, out nint result);
#pragma warning restore SYSLIB1054

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, out nint obj);
    }

    /// <summary>IAccessible2's IAccessibleText, in its declared order (only the calls above are used).</summary>
    [ComImport, Guid("24FD2FFB-3AAD-4a08-8335-A3AD89C0FB4B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAccessibleText
    {
        [PreserveSig] int addSelection(int start, int end);
        [PreserveSig] int get_attributes(int offset, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? attrs);
        [PreserveSig] int get_caretOffset(out int offset);
        [PreserveSig] int get_characterExtents(int offset, int coordType, out int x, out int y, out int w, out int h);
        [PreserveSig] int get_nSelections(out int n);
        [PreserveSig] int get_offsetAtPoint(int x, int y, int coordType, out int offset);
        [PreserveSig] int get_selection(int index, out int start, out int end);
        [PreserveSig] int get_text(int start, int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int get_textBeforeOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int get_textAfterOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int get_textAtOffset(int offset, int boundary, out int start, out int end, [MarshalAs(UnmanagedType.BStr)] out string? text);
        [PreserveSig] int removeSelection(int index);
        [PreserveSig] int setCaretOffset(int offset);
        [PreserveSig] int setSelection(int index, int start, int end);
        [PreserveSig] int get_nCharacters(out int n);
    }
}
