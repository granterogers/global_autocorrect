using System.Text;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Core.Text;

namespace GlobalAutocorrect.Core.Session;

/// <summary>A word the user has just finished: [Start, End) in typed-buffer coordinates.</summary>
public readonly record struct FinishedWord(int Start, int End, string Word, bool IsSentenceStart, string? PreviousWord = null);

public readonly record struct KeyEffect(FinishedWord? Word, bool SentenceEnded);

/// <summary>
/// The characters the user physically typed since the last break (D5, 4.2). Corrections may only touch text inside
/// this buffer, and only while the field's text before the caret still ends with it. Any break bumps
/// <see cref="Generation"/>, so plans made earlier are dropped.
/// </summary>
public sealed class TypingSession
{
    private const int MaxLength = 4000;

    /// <summary>D146: how far back the field is read (the UI Automation target reads 400; a little less to be safe).</summary>
    public const int ReadLimit = 390;
    private readonly StringBuilder _typed = new();

    /// <summary>
    /// D242: the text typed. Read many times at each key (the Enter check, the language, tidy, the write gate); built once
    /// after each change instead of each read, since the copies were garbage the collections then held keys for.
    /// </summary>
    public string Typed => _typedText ??= _typed.ToString();
    private string? _typedText;   // every change to _typed must set this to null
    public int Length => _typed.Length;
    public long Generation { get; private set; }
    public long LastKeySeq { get; private set; }
    public long LastKeyAtMs { get; private set; } = long.MinValue / 2;
    public SessionBreakReason LastBreak { get; private set; }

    /// <summary>True when the buffer ends a sentence ("... done. "), which lifts the 4.6.a protection (4.6.b).</summary>
    public bool EndsSentence => SentenceSplitter.EndsSentence(Typed);

    public KeyEffect Apply(KeyInput k)
    {
        LastKeySeq = Math.Max(LastKeySeq, k.Seq);
        LastKeyAtMs = k.AtMs;
        switch (k.Kind)
        {
            case KeyKind.Char:
                return OnChar(k.Char);
            case KeyKind.Backspace:
                if (_typed.Length == 0) { Break(SessionBreakReason.BackspaceIntoExisting); return default; }
                RemoveLastElement();
                return default;
            case KeyKind.Delete:
                return default;   // only the text after the caret changes
            case KeyKind.Navigation: Break(SessionBreakReason.Navigation); return default;
            case KeyKind.Shortcut: Break(SessionBreakReason.Shortcut); return default;
            case KeyKind.Paste: Break(SessionBreakReason.Paste); return default;
            case KeyKind.Foreign: Break(SessionBreakReason.Foreign); return default;
            case KeyKind.Click: Break(SessionBreakReason.Click); return default;
            case KeyKind.FocusChange: Break(SessionBreakReason.FocusChange); return default;
            default: return default;
        }
    }

    /// <summary>Raised when the typed record starts again (a break or a resync); for the screen tests' diagnostics.</summary>
    public event Action<SessionBreakReason>? Restarted;

    /// <summary>D74: raised after a resync with the old record and its generation, so queued fixes can be moved, not lost.</summary>
    public event Action<string, long>? Resynced;

    /// <summary>D69: the record's last character just before the latest restart (a letter means it restarted mid-word).</summary>
    public char? LastCharBeforeRestart { get; private set; }

    /// <summary>D207: raised as a break begins, with the record and generation that end, so fixes waiting on them can be kept.</summary>
    public event Action<string, long, SessionBreakReason>? Breaking;

    public void Break(SessionBreakReason reason)
    {
        if (_typed.Length > 0) Breaking?.Invoke(_typed.ToString(), Generation, reason);
        LastCharBeforeRestart = _typed.Length > 0 ? _typed[^1] : null;
        _typed.Clear();
        _typedText = null;
        Generation++;
        LastBreak = reason;
        Unprotect();
        _afterPaste = reason == SessionBreakReason.Paste;   // D107: what is read in next comes with the paste
        Restarted?.Invoke(reason);
    }

    /// <summary>Keeps the buffer in step after one of our own (tagged) edits, which the hook never reports.</summary>
    public void ApplyOwnEdit(int start, int end, string replacement)
    {
        _typed.Remove(start, end - start).Insert(start, replacement);
        _typedText = null;
    }

    /// <summary>
    /// D5 check against the field. Returns true if the field's text before the caret ends with the buffer. Host
    /// autocorrect that only changed case or quote style (same length) is adopted into the buffer instead of breaking.
    /// </summary>
    /// <summary>
    /// True when the field simply hasn't caught up with the last few keys yet: it ends with the buffer minus its last
    /// 1-8 characters. Browsers update their accessibility text a moment after the key, so a read straight after a
    /// sentence end can lag (found by E2E in Edge). That is "try again shortly", not a session break.
    /// </summary>
    public bool FieldBehind(string fieldBefore)
    {
        string f = TextNorm.Comparable(fieldBefore).TrimEnd('\n'), t = TextNorm.Comparable(Typed).TrimEnd('\n');   // D77
        for (int k = 1; k <= Math.Min(8, t.Length - 1); k++)
            if (f.EndsWith(t[..^k], StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>D124: how long a field may look "behind" (<see cref="FieldBehind"/>) with no key before it counts as final.</summary>
    public static int UnshownAfterMs => Learning.Tunables.SessionUnshownAfterMs.Int;   // D155

    /// <summary>
    /// D124, user report (WhatsApp: nothing fixed in a whole message, nothing in the log): a field that still looks behind
    /// the keys well after the last one isn't behind. The last few keys recorded never reached it (the app used them for
    /// something else). Waiting for them stopped every fix silently: the AI pass gave up its retries, and writes waited
    /// until they expired. They are taken off the record instead. Returns how many characters were taken off (0: none).
    /// </summary>
    public int TrimUnshown(string fieldBefore, long nowMs)
    {
        if (nowMs - LastKeyAtMs < UnshownAfterMs || MatchesField(fieldBefore) || !FieldBehind(fieldBefore)) return 0;
        string f = TextNorm.Comparable(fieldBefore).TrimEnd('\n');
        for (int k = 1; k <= Math.Min(16, _typed.Length - 1); k++)
        {
            string shorter = _typed.ToString(0, _typed.Length - k);
            string t = TextNorm.Comparable(shorter).TrimEnd('\n');
            if (t.Length > 0 && f.EndsWith(t, StringComparison.Ordinal))
            {
                _typed.Length -= k;
                _typedText = null;
                if (ProtectedEnd > _typed.Length) ProtectedEnd = _typed.Length;
                return k;
            }
        }
        return 0;
    }

    public bool MatchesField(string fieldBefore)
    {
        // D42: line-break runs compare as one, so a blank line reported differently by the editor still matches.
        string f = TextNorm.Comparable(fieldBefore), t = TextNorm.Comparable(Typed);
        // D146 (stress run: a 414-character message lost its AI fixes): the field is read at most ReadLimit characters
        // back, so past that the read looks like the field's start. A full-length read that is the end of the record is the
        // limit, not a different field.
        bool cut = fieldBefore.Length >= ReadLimit;
        // D146: every comparison below allows for it (D146's second run: just after Enter at 462 characters, the D77 path
        // compared without it, mismatched again and again, and confused the record around that line).
        bool Fits(string field, string typed) =>
            field.EndsWith(typed, StringComparison.Ordinal) || (cut && typed.Length > field.Length && typed.EndsWith(field, StringComparison.Ordinal));
        if (Fits(f, t)) return true;
        // D77: a line break right at the caret is reported differently by browsers: just after Enter the new empty line
        // may not show yet, and Edge can report a break after the caret's line that wasn't typed (in real use this left
        // the app retrying one mismatch every 25 ms for a minute). Compare without line breaks at the end; what comes
        // before them must still match exactly.
        string ft = f.TrimEnd('\n'), tt = t.TrimEnd('\n');
        if (ft.Length != f.Length || tt.Length != t.Length) return Fits(ft, tt);
        if (t.Length != _typed.Length) return Fits(f, t);   // CRs or blank lines differ: compare only
        if (f.Length >= t.Length && f.EndsWith(t, StringComparison.OrdinalIgnoreCase))
        {
            _typed.Clear().Append(f, f.Length - t.Length, t.Length);
            _typedText = null;
            return true;
        }
        return false;
    }

    /// <summary>
    /// D207: start again from the field's text before the caret, from <paramref name="from"/> on (several lines, unlike
    /// <see cref="Resync"/>): used only to bring back a fix kept across a break, whose text the field still shows there.
    /// A new generation; nothing protected.
    /// </summary>
    public bool Adopt(string fieldBefore, int from)
    {
        string f = TextNorm.Normalise(fieldBefore);
        if (from < 0 || from > f.Length || f.Length - from > MaxLength) return false;
        LastCharBeforeRestart = _typed.Length > 0 ? _typed[^1] : null;
        _typed.Clear().Append(f, from, f.Length - from);
        _typedText = null;
        Unprotect();
        Generation++;
        LastBreak = SessionBreakReason.Resync;
        Restarted?.Invoke(SessionBreakReason.Resync);
        return true;
    }

    /// <summary>
    /// D42: start again from what the field shows, instead of giving up. The buffer becomes the field's current
    /// paragraph before the caret. D257: as many lines as the record had (it was one paragraph, for arrow keys that
    /// miscounted line breaks; fixes on earlier lines are now placed or left, D121/D122). Pending plans move with the
    /// text they were for (D74), and correcting carries on.
    /// </summary>
    /// <returns>
    /// False, and nothing changes, when the read is behind the keys (D61): it doesn't end with the last key typed.
    /// Resyncing from a read that lagged by two keys left the record two short; the next lagging read then agreed with
    /// it, and a fix landed two characters off (random-typing test). The caller tries again with a later read.
    /// </returns>
    public bool Resync(string fieldBefore)
    {
        string f = TextNorm.Normalise(fieldBefore);
        // D91: an empty field after Enter is a message that was sent (Claude, Teams, Intercom clear the box), not a read
        // behind the keys. Refusing it left the field "stuck" and the whole next message uncorrected (user report).
        bool sent = f.Length == 0 && _typed.Length > 0 && _typed[^1] == '\n';
        if (_typed.Length > 0 && !sent && !EndsWithLastKey(f, _typed[^1])) return false;
        string para = f[(f.LastIndexOf('\n') + 1)..];
        if (HidesBreaks(f) is { } line) { if (!para.EndsWith(line, StringComparison.Ordinal)) return false; para = line; }
        else if (!sent && Learning.Tunables.SessionResyncKeepsLines.On) para = LastLines(f, _typed.ToString().Count(c => c == '\n'));   // D257
        if (para.Length > MaxLength) para = para[^MaxLength..];
        LastCharBeforeRestart = _typed.Length > 0 ? _typed[^1] : null;
        string old = _typed.ToString();
        long oldGeneration = Generation;
        _typed.Clear().Append(para);
        _typedText = null;
        // D107: the pasted part stays protected while it is still in the paragraph read; right after a paste, everything
        // before what was typed since is the paste's.
        if (_afterPaste && para.EndsWith(old, StringComparison.Ordinal) && para.Length > old.Length) Protect(para[..^old.Length], para.Length - old.Length);
        else if (_protected.Length > 0 && para.IndexOf(_protected, StringComparison.Ordinal) is var k and >= 0) ProtectedEnd = k + _protected.Length;
        else Unprotect();
        Generation++;
        LastBreak = SessionBreakReason.Resync;
        Restarted?.Invoke(SessionBreakReason.Resync);
        Resynced?.Invoke(old, oldGeneration);
        return true;
    }

    /// <summary>
    /// D257, user: "if I type quickly and just make new lines ... after the third or fourth one, previous lines get
    /// forgotten about". A resync took only the line being typed, so the lines above left the record, with their pending
    /// fixes, and nothing looked at them again. It now keeps as many lines as the record had (no more: text above that
    /// wasn't typed in this session stays out). A fix on an earlier line is still written only where that is safe
    /// (placed, D122; else left, D121).
    /// </summary>
    private static string LastLines(string f, int breaks)
    {
        // A field that shows fewer breaks than were typed (an editor that counts a blank line its own way) gets the line
        // being typed only, as before: which of its lines were typed can't be told.
        if (f.Count(c => c == '\n') < breaks) return f[(f.LastIndexOf('\n') + 1)..];
        int at = f.Length;
        for (int i = 0; i <= breaks; i++)
        {
            if (at == 0) { at = -1; break; }
            at = f.LastIndexOf('\n', at - 1);
            if (at < 0) break;
        }
        return at < 0 ? f : f[(at + 1)..];
    }

    /// <summary>
    /// D213 (GitHub's app run, Firefox's rich editors): the field read back "ok thanks" + Enter + "sounds good" as
    /// "ok thankssounds good", its paragraphs joined. Resyncing took that as one line, and a capital fix for "ok" went in
    /// by arrow keys one step short ("oO"). When the part of the field the record covers shows fewer line breaks than
    /// were typed (runs of breaks, so an editor that reads a blank line as one break doesn't count), the record's own
    /// last line is returned: the only part whose place on the line is known. Null when the breaks all show.
    /// </summary>
    private string? HidesBreaks(string field)
    {
        if (!Learning.Tunables.SessionHiddenBreaks.On || _typed.Length == 0) return null;
        string typed = _typed.ToString();
        int typedBreaks = BreakRuns(typed);
        if (typedBreaks == 0) return null;
        string covered = field[^Math.Min(field.Length, typed.Length)..];
        return BreakRuns(covered) < typedBreaks ? typed[(typed.LastIndexOf('\n') + 1)..] : null;
    }

    private static int BreakRuns(string s)
    {
        int runs = 0;
        for (int i = 0; i < s.Length; i++) if (s[i] == '\n' && (i == 0 || s[i - 1] != '\n')) runs++;
        return runs;
    }

    /// <summary>The field's text ends with the last key typed (a space may read as a non-breaking space, D42).</summary>
    private static bool EndsWithLastKey(string field, char last) =>
        field.Length > 0 && (field[^1] == last || (last == ' ' && field[^1] == ' '));

    /// <summary>
    /// D43: the user wants every obvious mistake in the paragraph fixed, not only what was typed since the last click.
    /// When the buffer matches the field and the field's current paragraph starts earlier, the earlier part is taken
    /// in as if typed. Returns how many characters were added at the front (so queued writes can shift); 0 if none.
    /// </summary>
    public int ExtendToParagraph(string fieldBefore)
    {
        if (!MatchesField(fieldBefore)) return 0;
        string f = TextNorm.Normalise(fieldBefore), t = Typed;
        if (t.Contains('\n')) return 0;   // the buffer already reaches back past the paragraph start
        string para = f[(f.LastIndexOf('\n') + 1)..];
        int extra = para.Length - t.Length;
        if (extra <= 0 || !para.EndsWith(t, StringComparison.Ordinal) || para.Length > MaxLength) return 0;
        _typed.Insert(0, para[..extra]);
        _typedText = null;
        if (_afterPaste) Protect(para[..extra], extra);   // D107
        else if (ProtectedEnd > 0) ProtectedEnd += extra;
        return extra;
    }

    // ---- D107: pasted text is context, never corrected (4.2) -------------------------------------------------------

    /// <summary>
    /// D107, user report "you also screwed up pasting a hyperlink... don't do that": the front of the record that was read
    /// in from the field after a paste (D43). The AI sees it as context, but no fix may start before this (4.2: text
    /// inserted by paste is never corrected). Kept across resyncs while the same text is still there.
    /// </summary>
    public int ProtectedEnd { get; private set; }

    private string _protected = "";
    private bool _afterPaste;

    private void Protect(string text, int end)
    {
        _protected = text;
        ProtectedEnd = end;
        _afterPaste = false;
    }

    private void Unprotect()
    {
        _protected = "";
        ProtectedEnd = 0;
    }

    /// <summary>[start, end) of the last two words (the word being typed and the one before it), for 4.6.a.</summary>
    public (int Start, int End) LastTwoWords()
    {
        var words = Tokeniser.Tokenise(Typed).Where(t => t.IsWord).ToArray();
        if (words.Length == 0) return (_typed.Length, _typed.Length);
        return (words[Math.Max(0, words.Length - 2)].Start, _typed.Length);
    }

    private KeyEffect OnChar(char c)
    {
        if (_typed.Length >= MaxLength) Break(SessionBreakReason.Overflow);
        _typed.Append(c);
        _typedText = null;
        if (!IsWordEnd(c)) return default;

        FinishedWord? word = WordEndingAt(_typed.Length - 1);   // before the delimiter
        // Enter finishes a line even without a full stop (D44: "...to see that" Enter, typing on, never reached the AI).
        bool sentenceEnded = c == '\n' || (char.IsWhiteSpace(c) && EndsSentence);
        return new KeyEffect(word, sentenceEnded);
    }

    /// <summary>D156: the word the caret is at the end of, as the next space or Enter would finish it. Changes nothing.</summary>
    public FinishedWord? WordAtEnd() => _typed.Length > 0 && !char.IsWhiteSpace(_typed[^1]) ? WordEndingAt(_typed.Length) : null;

    private FinishedWord? WordEndingAt(int end)
    {
        int start = end;
        while (start > 0 && !char.IsWhiteSpace(_typed[start - 1])) start--;
        if (end <= start) return null;
        string chunk = _typed.ToString(start, end - start);
        // Only a chunk that is one plain word (plus surrounding punctuation) is a candidate; URLs, emails and
        // code-like chunks are left alone (4.3.c).
        var wordTokens = Tokeniser.Tokenise(chunk).Where(t => t.IsWord).ToArray();
        if (wordTokens.Length != 1 || wordTokens[0].IsProtected) return null;
        var w = wordTokens[0];
        return new FinishedWord(start + w.Start, start + w.End, w.Text, IsSentenceStart(start + w.Start), PreviousPlainWord(start));
    }

    /// <summary>
    /// True only when the buffer itself shows a sentence start before the word. If the word is the first thing in the
    /// buffer, the text before it is unknown, so it counts as mid-sentence (the conservative choice for 4.3.c).
    /// </summary>
    private bool IsSentenceStart(int wordStart)
    {
        int i = wordStart - 1;
        while (i >= 0 && (char.IsWhiteSpace(_typed[i]) || _typed[i] is '"' or '\'' or '(')) i--;
        if (i < 0) return false;
        return _typed[i] is '.' or '!' or '?' or '\n';
    }

    /// <summary>The plain word directly before <paramref name="chunkStart"/>, if exactly one space separates them.</summary>
    private string? PreviousPlainWord(int chunkStart)
    {
        if (chunkStart < 2 || _typed[chunkStart - 1] != ' ' || char.IsWhiteSpace(_typed[chunkStart - 2])) return null;
        int s = chunkStart - 1;
        while (s > 0 && !char.IsWhiteSpace(_typed[s - 1])) s--;
        string prev = _typed.ToString(s, chunkStart - 1 - s);
        return Tokeniser.Tokenise(prev) is [{ IsWord: true, IsProtected: false } t] && t.Length == prev.Length ? prev : null;
    }

    private static bool IsWordEnd(char c) => char.IsWhiteSpace(c) || c is ',' or ';' or '!' or '?' or ')' or '"';

    private void RemoveLastElement()
    {
        var info = new System.Globalization.StringInfo(Typed);
        int n = info.LengthInTextElements;
        int keep = n <= 1 ? 0 : info.SubstringByTextElements(0, n - 1).Length;
        _typed.Length = keep;
        _typedText = null;
    }
}
