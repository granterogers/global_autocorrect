using System.Diagnostics;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Core.Telemetry;
using GlobalAutocorrect.Windows.Native;
using GlobalAutocorrect.Windows.Uia;
using GlobalAutocorrect.Windows.Write;

namespace GlobalAutocorrect.Windows.Targets;

/// <summary>
/// Whatever text field currently has focus, read through UIA (10.6) and written with tagged SendInput (10.7).
/// Fields that don't expose text and caret, passwords, excluded apps and elevated windows are left alone (4.1.b, 8.3, 8.4, 10.8).
/// </summary>
/// <param name="diagnose">Gets one line per failed verify: app, kind of mismatch, unusual characters. Never typed text (8.6).</param>
/// <param name="timings">D64: how long reads, writes and verifies take (durations only).</param>
public sealed class UiaTextTarget(UiaWorker worker, Func<UiaSnapshot, TargetStatus?>? gate = null, Action<string>? diagnose = null, Timings? timings = null) : ITextTarget
{
    private int _lastPid, _lastWindowPid;

    /// <summary>
    /// 12.2: focus is still where the field was read. D123, user report (new Teams, "why not realise picked up?"): the field
    /// belongs to the browser engine the app hosts (msedgewebview2) while the window in front belongs to the app (ms-teams),
    /// so comparing the window with the field's process dropped every fix there as "not-sent". The window in front at the
    /// read counts too.
    /// </summary>
    private bool SameFocus(uint foregroundPid) => SameFocus(foregroundPid, _lastPid, _lastWindowPid);

    public static bool SameFocus(uint foregroundPid, int fieldPid, int windowPidAtRead) =>
        foregroundPid != 0 && (foregroundPid == (uint)fieldPid || foregroundPid == (uint)windowPidAtRead);

    /// <summary>Latest successful read, for the overlay (caret rectangle) and the home page (app name).</summary>
    public UiaSnapshot? LastSnapshot { get; private set; }

    /// <summary>D81: the program of the last read field.</summary>
    public string AppName => LastSnapshot?.ProcessName ?? "";

    /// <summary>D154: program and the field's class (its kind of editor), never text.</summary>
    public string FieldKey => LastSnapshot is { } s ? $"{s.ProcessName}|{s.ClassName}" : "";

    /// <summary>D92: names shown near the last read field.</summary>
    public IReadOnlyList<string> NamesNearby => LastSnapshot?.Names ?? [];

    public TextWindow ReadWindow() => ReadWindow(400, 80);

    private string _lastStatus = "";

    /// <summary>D97: how long reads take per program, so the app can do less where they are slow. Null: not tracked.</summary>
    public GlobalAutocorrect.Core.Telemetry.ReadCost? Cost { get; init; }

    /// <summary>D97: in a program whose reads are slow, the suggestion reads only the last few words.</summary>
    /// <summary>D164: a field's editor class for the log (which editors can't be read), shortened; never its text.</summary>
    /// <summary>D201: focus on one of this app's own windows (screen tests saw typing lost to one): its class and title,
    /// which are the app's own words.</summary>
    private static string OwnWindow(string process)
    {
        if (!string.Equals(process, Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase)) return "";
        nint h = NativeMethods.GetForegroundWindow();
        var cls = new System.Text.StringBuilder(128); var title = new System.Text.StringBuilder(128);
        _ = GetClassNameW(h, cls, cls.Capacity); _ = GetWindowTextW(h, title, title.Capacity);
        return $" own-window={FieldClass(cls.ToString())}/{FieldClass(title.ToString())}";
    }

#pragma warning disable SYSLIB1054
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetClassNameW(nint h, System.Text.StringBuilder s, int n);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetWindowTextW(nint h, System.Text.StringBuilder s, int n);
#pragma warning restore SYSLIB1054

    private static string FieldClass(string? c) => string.IsNullOrWhiteSpace(c) ? "-" : (c.Length > 40 ? c[..40] : c).Replace(' ', '.');

    public TextWindow ReadForSuggestion(bool light) =>
        ReadWindow(light ? GlobalAutocorrect.Core.Prediction.FieldCatchUp.LightBeforeChars : 400, light ? 0 : 80);

    private TextWindow ReadWindow(int beforeChars, int afterChars)
    {
        long started = Stopwatch.GetTimestamp();
        var s = worker.Invoke(r => r.Read(beforeChars, afterChars), UiaSnapshot.Fail(ReadStatus.Failed));
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        timings?.Record("read", ms);
        if (s is not null) Cost?.Record(s.ProcessName, ms);   // D97
        if (s is null) return TextWindow.Unavailable(TargetStatus.Unavailable);
        string id = $"{s.ProcessId}:{s.RuntimeId}";
        var status = s.Status switch
        {
            ReadStatus.Ok => TargetStatus.Ok,
            ReadStatus.Password => TargetStatus.Password,
            ReadStatus.CaretUnknown => TargetStatus.CaretUnknown,
            ReadStatus.NoTextPattern => TargetStatus.NoText,
            _ => TargetStatus.Unavailable,
        };
        if (status == TargetStatus.Ok && gate?.Invoke(s) is { } blocked) status = blocked;
        // D105: why a field is left alone, once per change (program name and a status, never text): in Windows Sandbox
        // the screen tests made no fixes at all, and nothing said why.
        string why = $"{s.ProcessName} {status}";
        if (why != _lastStatus) { _lastStatus = why; if (status != TargetStatus.Ok) diagnose?.Invoke($"read: app={s.ProcessName} status={status} field={FieldClass(s.ClassName)}{OwnWindow(s.ProcessName)}{(s.Source.StartsWith("ia2:", StringComparison.Ordinal) || s.Source.StartsWith("sel:", StringComparison.Ordinal) ? " via=" + s.Source : "")} (D105, D164: the kind of editor, never text)"); }
        if (status != TargetStatus.Ok) return TextWindow.Unavailable(status, id);
        _lastPid = s.ProcessId;
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint fg);
        _lastWindowPid = (int)fg;   // D123
        LastSnapshot = s;
        return new TextWindow(TargetStatus.Ok, id, s.Before, s.After);
    }

    /// <summary>
    /// D67: whether the focused field is one the app would correct, so the model can start loading before the first key.
    /// Changes nothing here (no <see cref="LastSnapshot"/>, no timings), so it may run off the engine thread.
    /// </summary>
    public bool FocusIsCorrectable() =>
        Correctable(worker.Invoke(r => r.Read(beforeChars: 1, afterChars: 0), UiaSnapshot.Fail(ReadStatus.Failed)), gate, Environment.ProcessId);

    /// <summary>
    /// D67: a field the app would correct: it reads with a known caret (not a password, 8.3), the gate lets it through
    /// (not excluded or full screen, 8.4; not elevated, 10.8), and it isn't one of the app's own windows.
    /// </summary>
    public static bool Correctable(UiaSnapshot? s, Func<UiaSnapshot, TargetStatus?>? gate, int ownProcessId) =>
        s is { Status: ReadStatus.Ok } && s.ProcessId != ownProcessId && gate?.Invoke(s) is null;

    /// <summary>D67: the foreground window is one of the app's own (settings, first run, tray menu).</summary>
    public static bool OwnWindowInForeground()
    {
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    public bool ApplyEdit(int caretDistance, int deleteCount, string replacement)
    {
        // SendInput goes to whatever has focus now; make sure it's still the app we read (12.2).
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        if (!SameFocus(pid)) return false;
        _beforeWrite = LastSnapshot?.Before ?? "";
        long started = Stopwatch.GetTimestamp();
        bool sent = SendInputWriter.Tagged.ApplyEdit(caretDistance, deleteCount, replacement);
        timings?.Record("write", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return sent;
    }

    public bool LastEditBlocked { get; private set; }

    /// <summary>
    /// D105: the edit batch, fenced: the hook lets it through only if no key reached the app since the gate's last look
    /// (<see cref="GlobalAutocorrect.Windows.Input.WriteFence"/>). Waits up to 150 ms for the hook's verdict; with no verdict (no hook) it counts as sent.
    /// </summary>
    public bool ApplyEdit(int caretDistance, int deleteCount, string replacement, long expectedKeySeq) =>
        ApplyFenced(caretDistance, deleteCount, replacement, expectedKeySeq, toEnd: false);

    /// <summary>D118: the fenced edit, back to the end of the field with Ctrl+End.</summary>
    public bool ApplyEditThenEnd(int caretDistance, int deleteCount, string replacement, long expectedKeySeq) =>
        ApplyFenced(caretDistance, deleteCount, replacement, expectedKeySeq, toEnd: true);

    private bool ApplyFenced(int caretDistance, int deleteCount, string replacement, long expectedKeySeq, bool toEnd)
    {
        LastEditBlocked = false;
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        if (!SameFocus(pid)) return false;
        _beforeWrite = LastSnapshot?.Before ?? "";
        long started = Stopwatch.GetTimestamp();
        nuint tag = GlobalAutocorrect.Windows.Input.WriteFence.Arm(expectedKeySeq);
        // D128: typed as real keys. Typing browser fixes as characters (D114's packets) made Lexical drop a Backspace and
        // the next key ("tye" → "tthe", "Wednesday" → "ednesday"); a Shift pressed for the next capital can't reach the
        // app mid-fix anyway, because keys are held from just before the batch is sent until the fix is in place.
        var writer = new SendInputWriter(tag);
        // D128 (chaos typing: Notepad "gtreat" after a fix 210 back): a key pressed just after the batch still reached an
        // app that applies typed input late, and landed inside the fix. The hold starts before the batch is sent; held keys
        // don't count against the fence (they never reach the app), and are replayed once the check sees the fix.
        GlobalAutocorrect.Windows.Input.KeyHold.Begin();
        bool sent = toEnd ? writer.ApplyEditThenEnd(caretDistance, deleteCount, replacement) : writer.ApplyEdit(caretDistance, deleteCount, replacement);
        timings?.Record("write", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if (!sent) { GlobalAutocorrect.Windows.Input.KeyHold.Release(); return false; }
        for (int i = 0; i < 150 && GlobalAutocorrect.Windows.Input.WriteFence.Blocked(tag) is null; i++) Thread.Sleep(1);
        if (GlobalAutocorrect.Windows.Input.WriteFence.Blocked(tag) == true)
        {
            LastEditBlocked = true;
            GlobalAutocorrect.Windows.Input.KeyHold.Release();
            diagnose?.Invoke($"write blocked: app={LastSnapshot?.ProcessName ?? "?"} a key reached the app first (D105, no text)");
            return false;
        }
        // D128 (chaos typing: Notepad "kitnchen", "osoI'm"): the app applies a batch after it has been sent, and keys the
        // user typed meanwhile landed inside it. Held until the check after the fix sees it in place, then replayed.
        _holdingUntilVerified = true;
        return true;
    }

    /// <summary>D122: the key count and modifier state from the hook, for the placed write's own check (no fence there).</summary>
    public Func<long>? KeySeq { get; init; }
    public Func<bool>? ModifiersDown { get; init; }

    /// <summary>D122: Chromium (Edge, Chrome, Electron apps, WebView2) applies a UI Automation selection to the page.</summary>
    /// <summary>D213: measured through UI Automation (GitHub's narrow screen: Firefox took one more arrow at the wrap).</summary>
    public bool? WrapsBack(int caretDistance) => caretDistance <= 0 ? false : worker.Invoke(r => r.ScreenLinesBack(caretDistance), (int?)null) is { } n ? n > 1 : null;

    public bool CanPlaceCaret => LastSnapshot?.FrameworkId == "Chrome";

    public bool LastEditRefused { get; private set; }

    /// <summary>
    /// D122: select the fix through UI Automation, wait until the field shows it selected, type over it, put the caret back
    /// and wait until it is back, with the user's keys held throughout (<see cref="GlobalAutocorrect.Windows.Input.KeyHold"/>).
    /// Nothing is typed unless the field shows exactly the fix selected.
    /// </summary>
    public bool ApplyEditPlaced(string original, string tail, string replacement, long expectedKeySeq)
    {
        LastEditBlocked = LastEditRefused = false;
        _placedReplacement = null;
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        if (!SameFocus(pid)) return false;
        var tails = TextNorm.FieldTails(LastSnapshot?.Before ?? "", original, tail);
        if (tails.Count == 0)
        {
            // D201: in screen tests only, the shapes (a letter is "a", a line break "⏎", never the text) of what was typed
            // after the fix and of the field's end, to see how an editor reports a paragraph break.
            if (Environment.GetEnvironmentVariable("GA_E2E") == "1")
            {
                string b = LastSnapshot?.Before ?? "";
                diagnose?.Invoke($"place tail: want=[{Shape(tail)}] field=[{Shape(b[Math.Max(0, b.Length - tail.Length - 6)..])}] (D201, shapes only)");
            }
            Refuse("tail-not-found");
            return false;
        }
        _beforeWrite = LastSnapshot?.Before ?? "";
        long started = Stopwatch.GetTimestamp();
        GlobalAutocorrect.Windows.Input.KeyHold.Begin();
        try
        {
            // Counted before the hold decides, so an unchanged count means no key got past it to the app.
            if ((KeySeq is not null && KeySeq() != expectedKeySeq) || ModifiersDown?.Invoke() == true) { LastEditBlocked = true; return false; }
            // D201: the tail found only without its last line break (Chromium at the start of an empty paragraph).
            bool breakLeftOut = !tails[0].EndsWith('\n') && TextNorm.Comparable(tail).EndsWith('\n');
            string afterWrite = LastSnapshot?.After ?? "";
            if (!worker.Invoke(r => r.PlaceSelectFix(original, tails, breakLeftOut), false)) { Refuse("not-found"); return false; }
            bool NotSelected()
            {
                worker.Invoke(r => r.PlaceReturn(0, fixUntouched: true), false);
                Until(Core.Learning.Tunables.PlaceSelectWaitMs.Int, () => worker.Invoke(r => r.PlaceReturned(original), false));
                Refuse("not-selected");
                return false;
            }
            // D225 (user: "sometimes my key strokes are delayed, like there is a lag"): the user's key wins. A key pressed
            // before the fix is typed sends the caret straight back with the fix untouched; the fix waits for the next
            // pause. Held keys used to wait out the whole placement (CKEditor: up to 0.7 s).
            bool KeyWaiting() => Core.Learning.Tunables.PlaceKeyWins.On && GlobalAutocorrect.Windows.Input.KeyHold.HeldCount > 0;
            bool Yielded()
            {
                worker.Invoke(r => r.PlaceReturn(0, fixUntouched: true), false);
                Until(Core.Learning.Tunables.PlaceSelectWaitMs.Int, () => worker.Invoke(r => r.PlaceReturned(original), false));
                LastEditBlocked = true;
                diagnose?.Invoke($"place: app={LastSnapshot?.ProcessName ?? "?"} yielded to a key (D225, no text)");
                return false;
            }
            if (!Until(Core.Learning.Tunables.PlaceSelectWaitMs.Int, () => KeyWaiting() || worker.Invoke(r => r.PlaceSelectionIsFix(), false))) return NotSelected();
            if (KeyWaiting()) return Yielded();
            Thread.Sleep(Core.Learning.Tunables.PlaceSettleMs.Int);   // the page's editor takes the selection from the browser's selectionchange event
            // D151 (Teams, 20 Nov: "release" typed beside the word, not over it): CKEditor takes the browser's selection
            // into its own model a moment later. Typed before then, the fix goes in at its old place. Give it longer, and
            // type only if the selection is still the fix.
            if (RetypeInsteadOfArrows)
            {
                Until(Core.Learning.Tunables.PlaceCkEditorSettleMs.Int, () => KeyWaiting());   // D155; D225: a key cuts it short
                if (KeyWaiting()) return Yielded();
                if (!worker.Invoke(r => r.PlaceSelectionIsFix(), false)) return NotSelected();
            }
            if (KeyWaiting()) return Yielded();
            var writer = new SendInputWriter(GlobalAutocorrect.Windows.Input.InjectionTag.Value) { TypeAsUnicode = true };
            if (!writer.ApplyEdit(0, replacement.Length == 0 ? 1 : 0, replacement)) return false;   // a Backspace deletes the selection
            bool typed = Until(Core.Learning.Tunables.PlaceTypedWaitMs.Int, () => worker.Invoke(r => r.PlaceTyped(replacement), false));
            bool back = false;
            for (int attempt = 0; attempt < 2 && !back; attempt++)
                back = worker.Invoke(r => r.PlaceReturn(attempt), false) && Until(Core.Learning.Tunables.PlaceReturnWaitMs.Int, () => worker.Invoke(r => r.PlaceReturned(replacement, afterWrite), false));
            // D137 (Teams, 16 Nov: the fix went in, the caret couldn't be shown back, and the held keys were replayed at the
            // fix): when the user was typing at the very end of the field, Ctrl+End puts the caret there whatever the
            // field reports, before any held key is let go.
            if (!back && TextNorm.Comparable(LastSnapshot?.After ?? "x").Length == 0 && SendInputWriter.Tagged.CtrlEnd())
                back = Until(Core.Learning.Tunables.PlaceReturnWaitMs.Int, () => worker.Invoke(r => r.PlaceReturned(replacement, afterWrite), false));
            timings?.Record("write.placed", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (!typed || !back) diagnose?.Invoke($"place: app={LastSnapshot?.ProcessName ?? "?"} typed={typed} back={back} (D122, no text)");
            _placedReplacement = replacement;   // D151: for the check, in case it went in beside the word
            return true;   // typed: the gate's check decides
        }
        finally
        {
            int replayed = GlobalAutocorrect.Windows.Input.KeyHold.Release();
            if (replayed > 0 && Environment.GetEnvironmentVariable("GA_E2E") == "1") diagnose?.Invoke($"place: replayed {replayed / 2} held keys (D122)");
        }
    }

    /// <summary>D201: a text's shape for screen-test diagnostics: letters "a", digits "9", spaces "_", line breaks "⏎", CR "␍", objects "▣".</summary>
    private static string Shape(string s) => new(s.Select(c => char.IsLetter(c) ? 'a' : char.IsDigit(c) ? '9' : c switch { ' ' => '_', '\n' => '⏎', '\r' => '␍', '\uFFFC' => '▣', _ => char.IsControl(c) ? '?' : c }).ToArray());

    private void Refuse(string why)
    {
        LastEditRefused = true;
        diagnose?.Invoke($"place refused: app={LastSnapshot?.ProcessName ?? "?"} {why} (D122, no text)");
    }

    private static bool Until(int ms, Func<bool> done)
    {
        long until = Environment.TickCount64 + ms;
        do { if (done()) return true; Thread.Sleep(10); } while (Environment.TickCount64 < until);
        return false;
    }

    /// <summary>D99: the caret was left short of the user's place after a fix: step it back, if focus hasn't moved.</summary>
    public bool MoveCaretRight(int count)
    {
        NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), out uint pid);
        return count > 0 && SameFocus(pid) && SendInputWriter.Tagged.MoveRight(count);
    }

    /// <summary>D46: CKEditor 5 (Teams' message box) applies a burst of arrow keys after the edits that follow them.</summary>
    public bool RetypeInsteadOfArrows => LastSnapshot?.ClassName.Contains("ck-editor", StringComparison.Ordinal) == true;

    /// <summary>Characters the user may have typed after the edit while we wait for the app to show it.</summary>
    public const int MaxTypedDuringVerify = 64;

    /// <summary>D99: how far short of the user's place the caret may be found and still be put back.</summary>
    public const int MaxCaretShort = 300;

    public bool Verify(string expectedBefore, string expectedAfter) => Verify(expectedBefore, expectedAfter, 0);

    /// <param name="reach">D120: how far back before the caret the check must see (the fix and what follows it).</param>
    private bool _holdingUntilVerified;

    public bool Verify(string expectedBefore, string expectedAfter, int reach)
    {
        string? placed = _placedReplacement;
        _placedReplacement = null;
        try
        {
            if (VerifyCore(expectedBefore, expectedAfter, reach)) return true;
            return placed is not null && !_holdingUntilVerified && Core.Learning.Tunables.PlaceStrayCopyRepair.On && RemoveStrayCopy(placed, expectedBefore);
        }
        finally
        {
            if (_holdingUntilVerified) { _holdingUntilVerified = false; GlobalAutocorrect.Windows.Input.KeyHold.Release(); }   // D128
        }
    }

    private string? _placedReplacement;

    /// <summary>
    /// D151 (Teams, 20 Nov: "releaserelease"): a placed fix went in beside the word instead of over it, the check saw the
    /// field 7 letters long, and the fix was dropped with the extra copy left in the user's message. If taking out exactly
    /// one copy of the fix leaves what was expected (or what was there before the write), that copy is taken out, the
    /// same careful way the fix went in. True if the field then shows what was expected.
    /// </summary>
    private bool RemoveStrayCopy(string replacement, string expectedBefore)
    {
        string fix = TextNorm.Comparable(replacement);
        if (fix.Trim().Length < 2) return false;   // a lone letter or mark matches too many places
        var w = ReadWindow();
        if (!w.CaretKnown) return false;
        string now = TextNorm.Comparable(w.Before);
        var (stray, restoresFix) = TextNorm.StrayCopy(now, fix, TextNorm.Comparable(expectedBefore), TextNorm.Comparable(_beforeWrite), MaxTypedDuringVerify);
        if (stray < 0) { diagnose?.Invoke($"place: check failed, no single stray copy to take out (D151, no text)"); return false; }
        string after = now[(stray + fix.Length)..];
        bool removed = ApplyEditPlaced(replacement, after, "", KeySeq?.Invoke() ?? 0);
        _placedReplacement = null;
        var w2 = ReadWindow();
        bool ok = removed && w2.CaretKnown && TextNorm.Comparable(w2.Before).EndsWith(now.Remove(stray, fix.Length) is var gone && gone.Length > 60 ? gone[^60..] : gone, StringComparison.Ordinal);
        diagnose?.Invoke($"place: took out a stray copy of the fix ok={ok} fixKept={restoresFix} (D151, no text)");
        return ok && restoresFix;
    }

    private bool VerifyCore(string expectedBefore, string expectedAfter, int reach)
    {
        // The app processes the injected keys asynchronously: poll briefly until it shows the result (4.6.d). The user
        // keeps typing meanwhile (4.6.e), so the expected text may be followed by a few new characters on the same line.
        string e = TextNorm.Comparable(expectedBefore), ea = TextNorm.Comparable(expectedAfter);   // D42
        int want = Math.Max(48, reach);   // D120: the fix itself, not only what follows it
        string tail = e.Length > want ? e[^want..] : e;
        // The text after the caret only has to still be there: browsers can show their own suggestion (Edge's text
        // prediction) right after the caret, which used to count as a mismatch.
        string afterLine = ea.Split('\n')[0];
        string afterKey = afterLine.Length > 64 ? afterLine[..64] : afterLine;   // D61: room for a ghost suggestion and the text after it
        string b = "", a = "";
        bool read = false, beforeOk = false;
        long started = Stopwatch.GetTimestamp();
        int caretShortReads = 0;
        string lastShort = "";
        // A heavy web app can take a while to show injected keys (found in Intercom): poll for up to about a second.
        // D120: a long fix takes a heavy page longer to apply: wait up to about 5 s for it, 1 s for a short one.
        int polls = Math.Clamp(30 + reach / 2, 30, 150);
        for (int i = 0; i < polls; i++)
        {
            var w = ReadWindow();
            if (w.CaretKnown)
            {
                read = true;
                // D99: the fix is there but the caret stopped short and has stayed put for three reads: stop waiting, so
                // the caller can put it back before the user's next key lands in the wrong place.
                string now = w.Before + "\u0001" + w.After;
                if (TextNorm.CaretShort(expectedBefore, w.Before, w.After, MaxCaretShort) > 0)
                {
                    caretShortReads = now == lastShort ? caretShortReads + 1 : 1;
                    lastShort = now;
                    if (caretShortReads >= 3) { diagnose?.Invoke(Describe(true, false, TextNorm.Comparable(w.Before), TextNorm.Comparable(w.After), e) + " caretShort=yes"); return false; }
                }
                else caretShortReads = 0;
                b = TextNorm.Comparable(w.Before); a = TextNorm.Comparable(w.After);
                int at = b.LastIndexOf(tail, StringComparison.Ordinal);
                // Typing may go on after the fix, Enter included (a fast typist starts the next line straight away).
                beforeOk = at >= 0 && b.Length - (at + tail.Length) <= MaxTypedDuringVerify;
                if (beforeOk && TextNorm.AfterConsistent(afterKey, a))
                {
                    timings?.Record("verify", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    return true;
                }
            }
            Thread.Sleep(35);
        }
        diagnose?.Invoke(Describe(read, beforeOk, b, a, e));
        // D108: screen tests only (GA_E2E=1, synthetic text, never the user's): what was expected next to what the field
        // showed, as code points, so a failure can be traced to where the fix or the keys went.
        if (Environment.GetEnvironmentVariable("GA_E2E") == "1")
            diagnose?.Invoke($"verify-detail: expected=[{Codes(e.Length > 60 ? e[^60..] : e)}] got=[{Codes(b.Length > 76 ? b[^76..] : b)}] after=[{Codes(a.Length > 20 ? a[..20] : a)}]");
        return false;
    }

    private string _beforeWrite = "";

    private static string Codes(string s) => string.Join(' ', s.Select(c => ((int)c).ToString("X4")));

    /// <summary>What kind of mismatch, for the diagnostics log: never the text itself (8.6).</summary>
    private string Describe(bool read, bool beforeOk, string b, string a, string expected)
    {
        string app = LastSnapshot?.ProcessName ?? "?";
        string kind = !read ? "unreadable"
            : beforeOk ? "after-caret-changed"
            : b.EndsWith(TextNorm.Normalise(_beforeWrite) is { Length: > 24 } pre ? pre[^24..] : TextNorm.Normalise(_beforeWrite), StringComparison.Ordinal) ? "edit-not-shown"
            : "before-caret-differs";
        static string Odd(string s) => string.Join(' ', s.Where(c => !char.IsLetterOrDigit(c) && c != ' ' && !(c < 128 && char.IsPunctuation(c)))
                                                       .Distinct().Select(c => $"U+{(int)c:X4}"));
        return $"verify failed: app={app} kind={kind} source={LastSnapshot?.Source} lengthDelta={b.Length - expected.Length} " +
               $"oddBefore=[{Odd(b.Length > 80 ? b[^80..] : b)}] oddAfter=[{Odd(a.Length > 40 ? a[..40] : a)}]";
    }
}
