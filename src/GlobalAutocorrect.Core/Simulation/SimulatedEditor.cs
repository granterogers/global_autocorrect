using System.Globalization;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Session;
using GlobalAutocorrect.Core.Targets;

namespace GlobalAutocorrect.Core.Simulation;

/// <summary>One edit as the field saw it: deleted <see cref="Deleted"/> at <see cref="Start"/> and typed <see cref="Inserted"/>.</summary>
public sealed record AppliedEdit(string TextBefore, int Start, string Deleted, string Inserted);

/// <summary>
/// A text field for tests (10.2): models typing, caret moves, paste, foreign injection, host-app autocorrect and races.
/// It is also the key monitor: <see cref="LatestKeySeq"/> counts keys "the hook has seen", which can run ahead of what
/// the engine has been given (<see cref="TypeUndelivered"/>).
/// </summary>
public sealed class SimulatedEditor(IClock clock, string id = "sim-1") : ITextTarget, IKeyMonitor
{
    public string Text { get; set; } = "";
    public int Caret { get; set; }
    public string Id { get; set; } = id;
    public bool CaretKnown { get; set; } = true;

    /// <summary>Host autocorrect: called with the word just finished; return a replacement to apply it.</summary>
    public Func<string, string?>? HostAutocorrect { get; set; }

    /// <summary>Runs just before an injected batch lands, to model something changing the field at the worst moment.</summary>
    public Action<SimulatedEditor>? BeforeApply { get; set; }

    public int Edits { get; private set; }

    /// <summary>D61: what the last edit did to the field: the text before it, where, what it deleted and typed.</summary>
    public AppliedEdit? LastEdit { get; private set; }

    /// <summary>Left and Right presses our edits have used (D28: none for a word just finished).</summary>
    public int CaretMoves { get; private set; }
    public long LatestKeySeq { get; private set; }
    public long LastKeyAtMs { get; private set; } = -100_000;
    public bool ModifierHeld { get; set; }

    public KeyInput TypeChar(char c)
    {
        Insert(c.ToString());
        if ((char.IsWhiteSpace(c) || c is ',' or '.') && HostAutocorrect is not null) ApplyHostAutocorrect();
        return Key(KeyKind.Char, c);
    }

    /// <summary>D124: a key the hook saw that the app used for something else: the field never shows it.</summary>
    public KeyInput SwallowedChar(char c) => Key(KeyKind.Char, c);

    /// <summary>D219: Shift (or another modifier) going down: the hook counts it, the text doesn't change.</summary>
    public KeyInput Modifier() => Key(KeyKind.Other, '\0');

    /// <summary>A key the hook saw but the engine hasn't been given yet (D6 race).</summary>
    public KeyInput TypeUndelivered(char c) => TypeChar(c);

    public KeyInput Backspace()
    {
        if (Caret > 0)
        {
            int len = LastElementLength(Text[..Caret]);
            Text = Text.Remove(Caret - len, len);
            Caret -= len;
        }
        return Key(KeyKind.Backspace, '\0');
    }

    /// <summary>D185: Ctrl+Backspace: deletes back over spaces and then a word, as Windows editors do. The hook reports a
    /// shortcut (Ctrl held), which restarts the typing session.</summary>
    public KeyInput DeleteWordBack()
    {
        int i = Caret;
        while (i > 0 && Text[i - 1] is ' ' or '\t') i--;
        while (i > 0 && !char.IsWhiteSpace(Text[i - 1])) i--;   // D213: a Tab ends a word too, as in real editors
        Text = Text.Remove(i, Caret - i);
        Caret = i;
        return Key(KeyKind.Shortcut, '\0');
    }

    /// <summary>D185: Shift+Left <paramref name="n"/> times, then Backspace: the selection deleted. The hook reports the
    /// arrows as navigation (a session restart) and then a Backspace.</summary>
    public (KeyInput Select, KeyInput Delete) SelectBackAndDelete(int n)
    {
        n = Math.Min(n, Caret);
        Text = Text.Remove(Caret - n, n);
        Caret -= n;
        return (Key(KeyKind.Navigation, '\0'), Key(KeyKind.Backspace, '\0'));
    }

    public KeyInput MoveCaret(int delta)
    {
        Caret = Math.Clamp(Caret + delta, 0, Text.Length);
        return Key(KeyKind.Navigation, '\0');
    }

    public KeyInput Paste(string s)
    {
        Insert(s);
        return Key(KeyKind.Paste, '\0');
    }

    /// <summary>Text inserted by another tool (dictation, expander); the hook reports it as foreign (4.2).</summary>
    public KeyInput ForeignInsert(string s)
    {
        Insert(s);
        return Key(KeyKind.Foreign, '\0');
    }

    /// <summary>The next N reads fail, as a busy app's UIA sometimes does for a moment.</summary>
    public int FailNextReads { get; set; }

    /// <summary>D46: like CKEditor 5 (Teams). Edits are retyped, and arrow keys in a write batch would be applied late.</summary>
    public bool RetypeInsteadOfArrows { get; set; }

    /// <summary>D89: like WhatsApp's editor at times: arrow keys in a write batch take effect after the edit, so the
    /// Backspaces and the replacement land at the caret instead of at the fix. The app isn't told; it has to learn it.</summary>
    public bool ArrowsAppliedLate { get; set; }

    /// <summary>D95: like Intercom's editor once retyped: a long burst of Backspaces loses all but this many.</summary>
    public int? KeepsBackspacesUpTo { get; set; }

    /// <summary>D99: like Intercom's email editor: of the Right presses that end an edit batch, only this many move the caret.</summary>
    public int? KeepsRightArrowsUpTo { get; set; }

    /// <summary>D105: how many fenced edits the hook swallows (a key got to the app first) before letting one through.</summary>
    public int BlockFencedEdits { get; set; }

    public bool LastEditBlocked { get; private set; }

    /// <summary>D105: a fenced edit: swallowed whole while <see cref="BlockFencedEdits"/> lasts, else applied as usual.</summary>
    public bool ApplyEdit(int caretDistance, int deleteCount, string replacement, long expectedKeySeq)
    {
        LastEditBlocked = BlockFencedEdits > 0;
        if (LastEditBlocked) { BlockFencedEdits--; return false; }
        return ApplyEdit(caretDistance, deleteCount, replacement);
    }

    /// <summary>D99: Right presses sent on their own, to put the caret back.</summary>
    public bool MoveCaretRight(int count)
    {
        Caret = Math.Min(Text.Length, Caret + count);
        CaretMoves += count;
        return true;
    }

    /// <summary>Left/Right presses our edits have sent while <see cref="RetypeInsteadOfArrows"/> was on: must stay 0.</summary>
    public int ArrowsSentToRetypeEditor { get; private set; }

    /// <summary>The next N reads miss the last two characters, as a browser that hasn't drawn the last keys yet.</summary>
    public int LagNextReads { get; set; }

    // D42: how real editors report text differently from the keys that made it (each one broke something in real use).
    /// <summary>A blank line (Enter Enter) reads as one line break, as Edge's rich editors report it.</summary>
    public bool ReportsBlankLinesOnce { get; set; }
    /// <summary>Two spaces read as a non-breaking space and a space, as browser editors store them.</summary>
    public bool ReportsDoubleSpaceAsNbsp { get; set; }
    /// <summary>Text the app shows after the caret that isn't in the document (Edge's text prediction), on some reads.</summary>
    public string GhostAfterCaret { get; set; } = "";
    /// <summary>Randomness for <see cref="GhostChance"/> and <see cref="LagChance"/>.</summary>
    public Random? Chance { get; set; }
    public double GhostChance { get; set; }
    public double LagChance { get; set; }
    /// <summary>How long after a key a read can still lag (D61).</summary>
    public int LagWindowMs { get; set; } = 150;

    /// <summary>D81: changes every read of the text before the caret, as an app that reports its field oddly (the Claude app).</summary>
    public Func<string, string>? DistortBefore { get; set; }

    /// <summary>D84: the next edit lands in capitals, as when Shift or Caps Lock catches the app's keys.</summary>
    public bool UppercaseNextEdit { get; set; }

    /// <summary>D81: the program name the field reports.</summary>
    public string AppName { get; set; } = "";

    /// <summary>D92: names the app shows near the field.</summary>
    public IReadOnlyList<string> NamesNearby { get; set; } = [];

    private TextWindow Report(string before, string after)
    {
        if (DistortBefore is not null) before = DistortBefore(before);
        if (ReportsBlankLinesOnce)
        {
            before = System.Text.RegularExpressions.Regex.Replace(before, "\n{2,}", "\n");
            after = System.Text.RegularExpressions.Regex.Replace(after, "\n{2,}", "\n");
        }
        if (ReportsDoubleSpaceAsNbsp) { before = before.Replace("  ", "  "); after = after.Replace("  ", "  "); }
        if (Chance is not null && GhostAfterCaret.Length > 0 && Chance.NextDouble() < GhostChance) after = GhostAfterCaret + after;
        // D61: a browser lags only just after a key (tens of milliseconds, D59), never once it has had time to draw.
        if (Chance is not null && Chance.NextDouble() < LagChance && before.Length >= 2 && clock.NowMs - LastKeyAtMs < LagWindowMs)
            before = before[..^2];
        return new TextWindow(TargetStatus.Ok, Id, before, after);
    }

    /// <summary>D229: how many times the field was read (the cost a real browser pays on each).</summary>
    public int Reads { get; private set; }

    public TextWindow ReadWindow()
    {
        Reads++;
        if (FailNextReads > 0) { FailNextReads--; return TextWindow.Unavailable(TargetStatus.Unavailable, Id); }
        if (!CaretKnown) return TextWindow.Unavailable(TargetStatus.CaretUnknown, Id);
        if (LagNextReads > 0 && Caret >= 2)
        {
            LagNextReads--;
            return new TextWindow(TargetStatus.Ok, Id, Text[Math.Max(0, Caret - 400)..(Caret - 2)], "");
        }
        return Report(Text[Math.Max(0, Caret - 400)..Caret], Text[Caret..Math.Min(Text.Length, Caret + 80)]);
    }

    public bool ApplyEdit(int caretDistance, int deleteCount, string replacement)
    {
        BeforeApply?.Invoke(this);
        if (RetypeInsteadOfArrows && caretDistance > 0) ArrowsSentToRetypeEditor += caretDistance;
        // Exactly what the SendInput batch does: Left × d, Backspace × n, type, Right × d (10.7.a).
        int pos = Caret;
        for (int i = 0; i < caretDistance && pos > 0 && !ArrowsAppliedLate; i++) pos -= LastElementLength(Text[..pos]);
        int del = pos;
        if (KeepsBackspacesUpTo is { } keep) deleteCount = Math.Min(deleteCount, keep);
        for (int i = 0; i < deleteCount && del > 0; i++) del -= LastElementLength(Text[..del]);
        // D84: Shift or Caps Lock catching the app's keys, once.
        if (UppercaseNextEdit) { replacement = replacement.ToUpperInvariant(); UppercaseNextEdit = false; }
        LastEdit = new AppliedEdit(Text, del, Text[del..pos], replacement);
        Text = Text[..del] + replacement + Text[pos..];
        Caret = del + replacement.Length + Math.Min(Caret - pos, KeepsRightArrowsUpTo ?? int.MaxValue);
        // D118: Intercom's email editor: the Right presses stop at the end of the line instead of crossing the line break.
        if (RightStopsAtLineEnd && Text.IndexOf('\n', del + replacement.Length) is var nl and >= 0 && nl < Caret) Caret = nl;
        Edits++;
        CaretMoves += caretDistance * 2;
        return true;
    }

    /// <summary>D118: Right presses don't cross a line break (Intercom's email editor), so the caret stops on the line of the edit.</summary>
    public bool RightStopsAtLineEnd { get; set; }

    /// <summary>D118: the edit, then Ctrl+End: the caret goes to the end of the text whatever the Right presses would do.</summary>
    public bool ApplyEditThenEnd(int caretDistance, int deleteCount, string replacement, long expectedKeySeq)
    {
        if (!ApplyEdit(caretDistance, deleteCount, replacement, expectedKeySeq)) return false;
        Caret = Text.Length;
        EditsThenEnd++;
        return true;
    }

    public int EditsThenEnd { get; private set; }

    /// <summary>D122: the field can be told where its caret goes (Chromium's UI Automation selection).</summary>
    public bool CanPlaceCaret { get; set; }

    /// <summary>D213: the box wraps a line every this many characters on screen (0: it never wraps).</summary>
    public int WrapWidth { get; set; }

    /// <summary>D213: the text from <paramref name="caretDistance"/> back up to the caret takes more than one line on screen.</summary>
    public bool? WrapsBack(int caretDistance)
    {
        if (WrapWidth <= 0 || caretDistance <= 0) return false;
        int from = Math.Max(0, Caret - caretDistance), lineStart = Text.LastIndexOf('\n', Math.Max(0, from - 1)) + 1;
        if (from == 0) lineStart = 0;
        return Text.AsSpan(from, Caret - from).Contains('\n') || (from - lineStart) / WrapWidth != (Caret - lineStart) / WrapWidth;
    }

    /// <summary>D122: the field never shows the selection asked for, so nothing is typed.</summary>
    public bool PlaceRefuses { get; set; }

    /// <summary>D144: the next N placements are refused (the field slow to show the selection), then they work.</summary>
    public int RefuseNextPlacements { get; set; }

    public bool LastEditRefused { get; private set; }
    public int PlacedEdits { get; private set; }

    /// <summary>D122: select the fix, check it, type over it, put the caret back: no arrow keys, so no line break miscounted.</summary>
    public bool ApplyEditPlaced(string original, string tail, string replacement, long expectedKeySeq)
    {
        LastEditRefused = false;
        LastEditBlocked = BlockFencedEdits > 0;
        if (LastEditBlocked) { BlockFencedEdits--; return false; }
        BeforeApply?.Invoke(this);
        string before = Text[..Caret];
        if (RefuseNextPlacements > 0) { RefuseNextPlacements--; LastEditRefused = true; return false; }
        if (PlaceRefuses || !before.EndsWith(original + tail, StringComparison.Ordinal)) { LastEditRefused = true; return false; }
        int start = Caret - tail.Length - original.Length;
        LastEdit = new AppliedEdit(Text, start, original, replacement);
        Text = Text[..start] + replacement + Text[(start + original.Length)..];
        Caret += replacement.Length - original.Length;
        Edits++;
        PlacedEdits++;
        return true;
    }

    /// <summary>Characters "typed" between the write and its verification (models a user who keeps typing, 4.6.e).</summary>
    public string TypedDuringVerify { get; set; } = "";

    public bool Verify(string expectedBefore, string expectedAfter)
    {
        if (TypedDuringVerify.Length > 0) { Insert(TypedDuringVerify); TypedDuringVerify = ""; }
        // As the Windows target compares (D42): blank lines count once, typing (Enter included) may follow the fix, and
        // the text after the caret only has to still be there. It also reads a few times, as the real one polls.
        string e = TextNorm.Comparable(expectedBefore);
        string tail = e.Length > 48 ? e[^48..] : e;
        string afterLine = TextNorm.Comparable(expectedAfter).Split('\n')[0];
        string afterKey = afterLine.Length > 64 ? afterLine[..64] : afterLine;   // D61: room for a ghost suggestion and the text after it
        for (int i = 0; i < 30; i++)   // D61: as many reads as the Windows target polls (30 × 35 ms)
        {
            var w = ReadWindow();
            string b = TextNorm.Comparable(w.Before);
            int at = b.LastIndexOf(tail, StringComparison.Ordinal);
            bool beforeOk = at >= 0 && b.Length - (at + tail.Length) <= 64;
            if (w.CaretKnown && beforeOk && Targets.TextNorm.AfterConsistent(afterKey, TextNorm.Comparable(w.After))) return true;
        }
        return false;
    }

    private KeyInput Key(KeyKind kind, char c)
    {
        LatestKeySeq++;
        LastKeyAtMs = clock.NowMs;
        return new KeyInput(kind, c, LatestKeySeq, clock.NowMs);
    }

    private void Insert(string s)
    {
        Text = Text.Insert(Caret, s);
        Caret += s.Length;
    }

    private void ApplyHostAutocorrect()
    {
        int end = Caret - 1, start = end;
        while (start > 0 && char.IsLetter(Text[start - 1])) start--;
        if (end <= start) return;
        string? fix = HostAutocorrect!(Text[start..end]);
        if (fix is null) return;
        Text = Text[..start] + fix + Text[end..];
        Caret += fix.Length - (end - start);
    }

    private static int LastElementLength(string s)
    {
        if (s.Length == 0) return 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        int last = 0;
        while (e.MoveNext()) last = e.ElementIndex;
        return s.Length - last;
    }
}
