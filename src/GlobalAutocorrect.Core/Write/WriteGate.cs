using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Health;
using GlobalAutocorrect.Core.Session;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Core.Telemetry;

namespace GlobalAutocorrect.Core.Write;

public enum Layer { Instant, Ai, Undo }

/// <summary>A queued replacement in typed-buffer coordinates (D5). Offsets shift as earlier writes land.</summary>
public sealed class PendingWrite(Layer layer, long generation, int start, int end, string original, string replacement, long createdAtMs, long keySeqAtDecision, IReadOnlyList<string>? words = null)
{
    /// <summary>The whole words this write corrects (Original may be just the changed letters).</summary>
    public IReadOnlyList<string> Words { get; } = words ?? [original];
    public Layer Layer { get; } = layer;
    public long Generation { get; set; } = generation;   // moves on when a resync keeps the write (D74)
    public int Start { get; set; } = start;
    public int End { get; set; } = end;
    public string Original { get; } = original;
    public string Replacement { get; set; } = replacement;   // D167: a sentence start's capital may be added at write time
    public long CreatedAtMs { get; } = createdAtMs;
    public long KeySeqAtDecision { get; } = keySeqAtDecision;

    /// <summary>D144: times placing this write was refused (the field didn't show the selection in time).</summary>
    public int PlaceRefusals { get; set; }

    /// <summary>D167: a refused placement is tried again no sooner than this (the editor settling after a new paragraph).</summary>
    public long NotBeforeMs { get; set; }

    /// <summary>
    /// D167 (stress, Quill: the first word "fungers" fixed to "fingers", no capital): decided while the field couldn't be
    /// read, the sentence start couldn't be seen. Checked again when the fix is written, against the field then.
    /// </summary>
    public bool CapitalIfSentenceStart { get; init; }

    /// <summary>
    /// D169 (stress, misbehaving model: "Pizz aor" became "Pizza for"): an insertion has no letters of its own to check
    /// where it lands. The few characters before it, as the model saw them; the write checks they are still there.
    /// </summary>
    public string? Before { get; init; }

    /// <summary>D124: what the write was last waiting for, logged if it expires (a reason, never text).</summary>
    public string Waiting { get; set; } = "nothing";

    /// <summary>D64: when the key that led to this fix was typed (the word's or the sentence's last key), for timings.</summary>
    public long KeyAtMs { get; init; } = createdAtMs;

    /// <summary>
    /// D61: the write replaces a whole word (the instant layer's word fix), so it only lands while those letters are still
    /// a whole word. "som " queued to become "some", then Backspace and "ething", must not become "someething".
    /// </summary>
    public bool WholeWord { get; init; }
}

/// <summary>Raised after a verified write: enough to underline the word (4.7). No text.</summary>
public sealed record CorrectionNotice(string TargetId, Layer Layer, int CaretDistance, int Length, long KeySeqAtWrite,
    string Original = "", string Replacement = "", bool Retyped = false);   // the last three for the screen tests' diagnostics only

/// <summary>
/// Applies queued edits only when it is safe (4.6, §6.2). Typing is never blocked: only the write waits (4.6.e, 12.3).
/// </summary>
public sealed class WriteGate(EngineOptions options, IClock clock, IKeyMonitor keys, TypingSession session, Counters counters)
{
    private readonly List<PendingWrite> _queue = [];
    // 4.6.d: a field that desynced is left alone "for the rest of the session": until the next session break (a click,
    // focus change, arrow key...). The value is the session generation it applies to. It used to be for the life of the
    // app, so one desync in Edge silenced every later Intercom reply until a restart (user report).
    private readonly Dictionary<string, long> _desynced = new(StringComparer.Ordinal);

    public event Action<CorrectionNotice, PendingWrite, string>? Written;   // notice, write, typed text before it (for undo context)
    public event Action<string>? Desynced;

    public int Count => _queue.Count;

    /// <summary>D156: a fix of this layer is waiting to be written.</summary>
    public bool Has(Layer layer) => _queue.Any(w => w.Layer == layer);

    /// <summary>D224: a write of this layer that reaches past <paramref name="from"/> (the typed record's last word).</summary>
    public bool HasFrom(Layer layer, int from) => _queue.Any(w => w.Layer == layer && w.End > from);
    public bool IsDesynced(string targetId) => _desynced.TryGetValue(targetId, out long g) && g == session.Generation;

    private readonly Dictionary<string, List<long>> _verifyFailures = new(StringComparer.Ordinal);

    /// <summary>D81: what the app learns per program, and how carefully it writes there. Null: always normal.</summary>
    public AppHealth? Health { get; set; }

    /// <summary>
    /// D81: a field that disagrees with the typed record and can't be resynced this many times in a row, over at least
    /// <see cref="StuckMs"/>, is stuck: the queue is dropped and the field left alone for the rest of the session. Before,
    /// the gate retried every tick until the write expired (the Claude app: 340 identical mismatches in one day).
    /// </summary>
    public static int StuckLimit => Learning.Tunables.WriteStuckLimit.Int;   // D155
    public static long StuckMs => Learning.Tunables.WriteStuckMs.Int;   // D155


    private int _refusedResyncs;
    private long _refusedSinceMs;
    private long _refusedGeneration = -1;

    public void Enqueue(PendingWrite w)
    {
        // D127: the same fix twice (two answers for the same sentence) is queued once.
        if (_queue.Any(q => q.Generation == w.Generation && q.Start == w.Start && q.End == w.End && q.Replacement == w.Replacement && q.Original == w.Original)) return;
        _queue.Add(w);
    }

    /// <summary>D43: text was taken in at the front of the buffer; queued writes move with it.</summary>
    public void Shift(int by)
    {
        foreach (var w in _queue) { w.Start += by; w.End += by; }
    }
    public void Clear() { _queue.Clear(); _orphans.Clear(); }

    /// <summary>D212: (words before, words after, typed text before the words, generation) is a fix made here recently and taken back.</summary>
    public Func<string, string, string, long, bool>? RepeatOfRecentFix { get; set; }

    /// <summary>D222: true while Enter is held for an instant fix: only Instant-layer writes may go then.</summary>
    public Func<bool>? OnlyInstantNow { get; set; }

    /// <summary>D212: the typed text before the word that <paramref name="at"/> is in.</summary>
    private static string TextBeforeWord(string typed, int at)
    {
        int s = Math.Min(at, typed.Length);
        while (s > 0 && (char.IsLetterOrDigit(typed[s - 1]) || typed[s - 1] is '\'' or '’')) s--;
        return typed[..s];
    }

    /// <summary>
    /// D207: an AI fix whose typing session ended before it went in (a click back into the text, Ctrl+End, Ctrl+Backspace,
    /// a paste), kept with the text around it as it was typed, so it can be found again in the field.
    /// </summary>
    public sealed record Orphan(Layer Layer, string Original, string Replacement, string Before, string After, long CreatedAtMs, IReadOnlyList<string> Words);

    private readonly List<Orphan> _orphans = [];
    private long _rescueSeq = long.MinValue, _rescueAtMs = long.MinValue;
    private const int OrphanContext = 40;

    /// <summary>
    /// D207: a kept fix as a whole-word change: a fix is stored as the smallest change ("fiished" → "finished" is an "n"
    /// put in), which is nothing to look for; its whole word is, and the checks see the word it is for.
    /// </summary>
    public static Orphan? Keep(Layer layer, string text, int start, int end, string replacement, long nowMs, IReadOnlyList<string>? words)
    {
        static bool InWord(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’';
        if (start < 0 || end > text.Length || start > end) return null;
        int s = start, e = end;
        while (s > 0 && InWord(text[s - 1])) s--;
        while (e < text.Length && InWord(text[e])) e++;
        if (s == e) return null;
        string original = text[s..e], fixedWord = text[s..start] + replacement + text[end..e];
        if (fixedWord == original) return null;
        return new Orphan(layer, original, fixedWord, text[Math.Max(0, s - OrphanContext)..s], text[e..Math.Min(text.Length, e + OrphanContext)], nowMs, words ?? [original]);
    }

    /// <summary>D207: fixes waiting on the record that ends are kept (not after a move to another field: then cleared).</summary>
    public void OnBreaking(string oldTyped, long oldGeneration, Session.SessionBreakReason reason)
    {
        if (!Learning.Tunables.WriteKeepAcrossBreaks.On || reason is Session.SessionBreakReason.FocusChange or Session.SessionBreakReason.Desync or Session.SessionBreakReason.Overflow) return;
        foreach (var w in _queue.Where(q => q.Generation == oldGeneration && q.Layer == Layer.Ai).ToArray())
        {
            if (w.End > oldTyped.Length || oldTyped[w.Start..w.End] != w.Original) continue;
            if (Keep(w.Layer, oldTyped, w.Start, w.End, w.Replacement, w.CreatedAtMs, w.Words) is { } o) _orphans.Add(o);
            _queue.Remove(w);
        }
    }

    /// <summary>D207: an AI answer that came back after its typing session ended: its fixes, kept the same way.</summary>
    public void AddOrphans(IEnumerable<Orphan> late)
    {
        if (Learning.Tunables.WriteKeepAcrossBreaks.On) _orphans.AddRange(late);
    }

    /// <summary>
    /// D207: during a real pause, a kept fix whose text (with the text around it, as typed) the field shows exactly once
    /// before the caret, within reach, is put back in the queue: the record starts again from there, so the fix is
    /// checked and written like any other (field check, guards, placing or arrows, the check afterwards). Never more than
    /// one at a time; one that can't be found is dropped at the usual deadline.
    /// </summary>
    private void Rescue(ITextTarget target, long now)
    {
        _orphans.RemoveAll(o =>
        {
            if (now - o.CreatedAtMs <= options.WriteDeadlineMs) return false;
            counters.Dropped(); LastDropReason = "session-break"; WriteDropped?.Invoke(o.Layer, "session-break kept-not-found");
            return true;
        });
        if (_orphans.Count == 0 || _queue.Count > 0 || keys.ModifierHeld || now - keys.LastKeyAtMs < options.LongFixQuietMs) return;
        // D229 (GitHub's nightly: 7-8% of a core at rest in browser editors after a click, nothing in the log): a kept fix
        // not found in the field was looked for again on every 25 ms tick, a whole-field read each time, until its deadline
        // (a minute). With no new key the field rarely changes: look again only after a key or every Write.RescueEveryMs.
        if (keys.LatestKeySeq == _rescueSeq && now - _rescueAtMs < Learning.Tunables.WriteRescueEveryMs.Int) return;
        _rescueSeq = keys.LatestKeySeq; _rescueAtMs = now;
        var win = target.ReadWindow();
        if (!win.CaretKnown || IsDesynced(win.TargetId)) return;
        string f = TextNorm.Normalise(win.Before);
        foreach (var o in _orphans.ToArray())
        {
            string pattern = o.Before + o.Original + o.After;
            if (o.Before.Length + o.After.Length < 8) continue;   // too little around it to be sure it's the same place
            int at = f.IndexOf(pattern, StringComparison.Ordinal);
            if (at < 0 || f.IndexOf(pattern, at + 1, StringComparison.Ordinal) >= 0) continue;   // gone, changed or twice: not here
            int start = at + o.Before.Length;
            // D42's caution: an editor can show a blank line differently from the Enter presses that made it, so arrow keys
            // across lines read from the field can land off by one (random-typing test). Across a line break only where
            // the fix is placed (selected through UI Automation, no arrows counted); otherwise within the caret's paragraph.
            if (f[start..].Contains('\n') && !(target.CanPlaceCaret && Learning.Tunables.PlaceEnabled.On && Health?.PlaceUnsafe(target.AppName) != true)) continue;
            if (f[start..].Count(c => c == '\n') > options.MaxLineBreaksCrossed) continue;
            if (!session.Adopt(win.Before, at)) continue;
            _orphans.Remove(o);
            Enqueue(new PendingWrite(o.Layer, session.Generation, o.Before.Length, o.Before.Length + o.Original.Length, o.Original, o.Replacement, now, keys.LatestKeySeq, o.Words));
            return;
        }
    }

    /// <summary>Tries the rightmost eligible write (so offsets to its left stay valid). Returns true if one landed.</summary>
    public bool TryWrite(ITextTarget? target)
    {
        long now = clock.NowMs;
        // D205 (stress fuzzer, D203: about a quarter of fixes lost when the user clicks back or presses an edit key while
        // fixes wait for a pause): a fix whose typing session ended is dropped, as before, but now counted and said why,
        // like every other drop (D124), so real use shows how often it happens. Counts only, never text.
        _queue.RemoveAll(w =>
        {
            if (w.Generation == session.Generation) return false;
            counters.Dropped(); LastDropReason = "session-break"; WriteDropped?.Invoke(w.Layer, $"session-break after={session.LastBreak}");
            return true;
        });
        _queue.RemoveAll(w =>
        {
            bool expired = now - w.CreatedAtMs > options.WriteDeadlineMs;
            if (expired) { counters.Dropped(); LastDropReason = "expired"; WriteDropped?.Invoke(w.Layer, $"expired waiting={w.Waiting}"); }   // D124: never silent
            return expired;
        });
        if (target is not null && _orphans.Count > 0) Rescue(target, now);   // D207
        if (target is null || _queue.Count == 0) return false;

        // Keys the hook has seen but we haven't processed mean our view of the typed text is stale (D6).
        if (keys.LatestKeySeq != session.LastKeySeq) return false;

        foreach (var w in _queue.OrderByDescending(w => w.Start).ToArray())
        {
            if (!Ready(w, now)) { w.Waiting = "no-gap"; continue; }
            if (w.Layer != Layer.Instant && Learning.Tunables.EnterInstantOnlyWhileHeld.On && OnlyInstantNow?.Invoke() == true) { w.Waiting = "enter-held"; continue; }
            if (!QuietEnough(w, target.AppName, now)) { w.Waiting = "no-pause"; continue; }
            return Execute(w, target);
        }
        return false;
    }

    /// <summary>
    /// D98, user report (Intercom note, "didn't catch that"): in a program where a fix stepped to with the arrow keys has
    /// gone wrong, a fix with more than a few characters between it and the caret waits for a real pause, not a 150 ms gap
    /// between two keys. Every such failure in Edge had the user typing during the check: Edge applies a long run of
    /// arrow keys out of step with a key typed straight after it (D28), so the next key landed inside the fix. A short
    /// tail is deleted and typed again (D28), with no arrow keys, and is not held back. No program is named (4.1.a).
    /// </summary>
    private bool QuietEnough(PendingWrite w, string app, long now)
    {
        if (w.Layer == Layer.Undo || session.Typed.Length - w.End <= 3) return true;
        // D117 (screen tests on GitHub's slower machines): a fix far back or on an earlier line is a long run of arrow keys,
        // and a browser can take a while to apply it. A Shift pressed for the next capital while it was still moving the
        // caret back turned the last Right presses into a selection, and the capital replaced it: "Is the Wednesday …
        // Hi Paul, " became "IsI really", 79 characters gone. Such a fix waits for a real pause (4.6.b: 1.5 s), so the user
        // is very unlikely to be typing while it is applied. Both values are in the brain (LongFixDistance, LongFixQuietMs).
        int distance = session.Typed.Length - w.End;
        bool longFix = distance > options.LongFixDistance || session.Typed.AsSpan(w.End).Contains('\n');
        if (longFix && now - keys.LastKeyAtMs < options.LongFixQuietMs) return false;
        if (Health is null) return true;
        return now - keys.LastKeyAtMs >= options.ShakyAppGapMs || !Health.ArrowsShaky(app);
    }

    /// <summary>D119: when the last fix went in, so the next waits for the editor to settle.</summary>
    private long _lastWriteAtMs = long.MinValue / 2;
    private bool _lastWriteWasLong;   // D119: far back or across a line: the ones an editor takes a while to apply

    private bool Ready(PendingWrite w, long now)
    {
        if (w.Layer == Layer.Undo) return true;   // the user asked for it and is waiting
        if (now < w.NotBeforeMs) return false;    // D167: a refused placement waits a moment before its next try
        // D119 (screen tests on GitHub): two fixes sent in the same instant. After the first returned with Ctrl+End, Slate's
        // own idea of the caret hadn't caught up, so the second's 277 Left presses started from the first fix's place and
        // changed "Wi-fi" to "Wi-ri"; on a heavy page two long retypes back to back left the read behind and the queue was
        // cleared. The next fix waits a moment after the last one.
        if (_lastWriteWasLong && now - _lastWriteAtMs < options.WriteSettleMs) return false;
        bool gap = now - keys.LastKeyAtMs >= options.WriteGapMs && !keys.ModifierHeld;   // 4.6.c
        // D100, user report "why all caps? stop doing that" (Intercom: "REPRESENTATIVE Mickey"): the instant fix went out
        // while Shift was down for the next word's capital, and was typed in capitals. Never while a modifier is held.
        if (w.Layer == Layer.Instant)
            return !keys.ModifierHeld && ((keys.LatestKeySeq == w.KeySeqAtDecision && now - keys.LastKeyAtMs >= options.InstantQuietMs) || gap);   // D6, D47

        if (!gap) return false;
        // 4.6.a/b: while actively typing, the word being typed and the word before it are off limits.
        bool active = now - session.LastKeyAtMs < options.ActiveTypingMs && !session.EndsSentence;
        if (active)
        {
            var (ps, _) = session.LastTwoWords();
            if (w.End > ps || w.Start >= ps) return false;
        }
        return true;
    }

    private bool Execute(PendingWrite w, ITextTarget target)
    {
        string typed = session.Typed;
        if (w.End > typed.Length || typed[w.Start..w.End] != w.Original) { Drop(w, "text-moved"); return false; }
        // D107 (4.2): never a fix inside text that came with a paste (read in as context only).
        if (w.Layer != Layer.Undo && w.Start < Math.Min(session.ProtectedEnd, typed.Length)) { Drop(w, "pasted"); return false; }
        string tail = typed[w.End..];
        // D39 (was D8, "never"): a fix may reach back over a couple of line breaks the user typed in this session
        // ("...the popup." Enter Enter "Apologies"): every editor tested moves over a paragraph break in one Left, and the
        // field is checked against the typed text before writing and verified after. Fast typists start the next
        // paragraph before the AI's fix arrives, and those fixes were all dropped (user report, Intercom).
        if (tail.Count(c => c == '\n') > options.MaxLineBreaksCrossed) { Drop(w, "too-many-lines"); return false; }

        var win = target.ReadWindow();
        if (IsDesynced(win.TargetId)) { Drop(w, "desynced"); return false; }
        // A busy app sometimes can't be read for a moment: keep the edit and try again next tick; the deadline drops it
        // if the field never comes back (found by E2E: one failed read lost a correction).
        if (!win.CaretKnown) { w.Waiting = "unreadable"; return false; }
        if (session.TrimUnshown(win.Before, clock.NowMs) is > 0 and var unshown) Mismatch?.Invoke($"write unshown={unshown}: keys recorded that never reached the field (D124)");
        if (!session.MatchesField(win.Before))
        {
            if (session.FieldBehind(win.Before)) { w.Waiting = "field-behind"; return false; }   // the app hasn't drawn the last keys yet: next tick
            // D42: the field changed in a way we didn't type (the app's own autocorrect, a paste). Start again from
            // what it shows instead of ending the session: this paragraph keeps being corrected.
            if (_refusedGeneration != session.Generation) { _refusedResyncs = 0; _refusedGeneration = session.Generation; }
            if (_refusedResyncs == 0)   // D81: once per run of the same disagreement, not every tick
            {
                counters.FieldMismatch();
                Mismatch?.Invoke("write " + MismatchKind.Describe(session.Typed, win.Before));   // D74, D76: kinds of character only
            }
            // D61: refused if the read is behind the keys (next tick); D74: OnResynced keeps the queue
            if (session.Resync(win.Before)) _refusedResyncs = 0;
            else if (++_refusedResyncs == 1) _refusedSinceMs = clock.NowMs;
            else if (_refusedResyncs >= StuckLimit && clock.NowMs - _refusedSinceMs >= StuckMs) GiveUp(win.TargetId, target.AppName);
            return false;
        }
        _refusedResyncs = 0;
        typed = session.Typed;   // may have adopted host autocorrect case/quotes
        if (typed[w.Start..w.End] != w.Original) { Drop(w, "changed-on-read"); return false; }
        // D169: an insertion whose text before it isn't as the model saw it is out of date (an instant fix went in beside
        // it since): left (a miss, never a letter in the wrong place). An answer's own fixes go right to left, so they
        // never change what is before a later one of theirs.
        if (w.Original.Length == 0 && w.Before is { Length: > 0 } seen && (w.Start < seen.Length || typed[(w.Start - seen.Length)..w.Start] != seen))
        { Drop(w, "context-moved"); return false; }
        // D167: the sentence start's capital, if the field now shows nothing (or a sentence's end) before the word.
        if (w.CapitalIfSentenceStart && w.Replacement.Length > 0 && char.IsLower(w.Replacement[0]))
        {
            string fieldBefore = TextNorm.Comparable(win.Before), sinceWord = TextNorm.Comparable(typed[w.Start..]);
            if (fieldBefore.EndsWith(sinceWord, StringComparison.Ordinal))
            {
                string pre = fieldBefore[..^sinceWord.Length].TrimEnd(' ', '\t', '"', '\'', '(');
                if (pre.Length == 0 || pre[^1] is '.' or '!' or '?' or '\n') w.Replacement = char.ToUpperInvariant(w.Replacement[0]) + w.Replacement[1..];
            }
        }
        if (keys.LatestKeySeq != session.LastKeySeq) return false;   // a key slipped in during the read
        // D60: a fix that starts where the typed record starts must not be the tail of a longer word in the field. A
        // session that began mid-word ("Lo|oking") saw "oking" as a word and the instant layer made it "king", leaving
        // "Loking" (CI screen tests, CKEditor). The field is the truth: a letter right before means it's a fragment.
        if (w.Start == 0 && StartsMidWord(win.Before, typed)) { Drop(w, "fragment"); return false; }
        if (w.WholeWord && !IsWholeWord(typed, w.Start, w.End)) { Drop(w, "no-longer-a-word"); return false; }   // D61
        // D127, chaos typing on GitHub ("he" fixed to "the" became "tthe", "tttthe" in every editor): an AI answer that
        // was on its way when the same word was fixed is moved along by that fix, and "he" still matched, inside "the".
        // The whole word where a fix lands must be the word it was made for.
        if (w.Layer == Layer.Ai && !StillAimed(typed, w))
        {
            Drop(w, "word-changed");
            return false;
        }

        // D84: never the same mistake twice, and never a change that looks like one (capitals from nowhere, a doubled word).
        if (w.Layer != Layer.Undo)
        {
            var (wordsBefore, wordsAfter) = WriteGuard.WholeWords(typed, w.Start, w.End, w.Replacement);
            if (Mistakes?.IsKnown(wordsBefore, wordsAfter) == true) { Drop(w, "known-mistake"); return false; }
            // D212 (user report, Claude app: one character at the caret deleted by the AI eight times in 90 seconds, each
            // time typed back): the same fix again in the same place, soon after it was made, means the user took it
            // back, whether or not they finished the word (D185 only looked when a word was finished). Not made again,
            // and remembered as a mistake, as an undo is (4.8.c).
            if (RepeatOfRecentFix?.Invoke(wordsBefore, wordsAfter, TextBeforeWord(typed, w.Start), session.Generation) == true)
            {
                Mistakes?.Remember(wordsBefore, wordsAfter);
                Drop(w, "repeat-after-undo");
                return false;
            }
            if (WriteGuard.Problem(wordsBefore, wordsAfter) is { } why)
            {
                Mistakes?.Remember(wordsBefore, wordsAfter);
                Drop(w, "guard-" + why);
                return false;
            }
        }
        // D90, user report (Intercom): a fix with an "@name" mention, or an object the field shows in its place, between it
        // and the caret is never written. Editors turn a mention into one block: a single Left or Backspace covers all of
        // it, so arrows land in the wrong place and retyping deletes the tag (and "@" opens the people picker again).
        // D93: nor one that changes such an object itself (Intercom's mention reads as U+FFFC, without its "@").
        if (w.Layer != Layer.Undo && (tail.Contains('￼') || w.Original.Contains('￼') || w.Replacement.Contains('￼')
                                      || Text.Tokeniser.Tokenise(typed).Any(t => t.IsMention && t.End > w.Start)))
        {
            Drop(w, "mention-in-way");
            return false;
        }
        // D157 (E2E, CKEditor: an instant fix that couldn't be placed before Enter landed after it, across the new
        // paragraph, and the next line came out "HIi"): an instant fix is for the word just typed. Once a line break
        // follows it the moment has passed: it is left (a miss, never damage), and the AI may still fix the word.
        if (w.Layer == Layer.Instant && tail.Contains('\n')) { Drop(w, "instant-across-line"); return false; }
        int caretDistance = TextNorm.Elements(tail);
        int deleteCount = TextNorm.Elements(w.Original);
        // D28: a short tail of spaces and punctuation (usually just the key that finished the word) is deleted and typed
        // again rather than stepped over with Left/Right. Edge applied the arrow keys out of step with a key typed
        // straight after the batch, leaving "thed og" (found by E2E). No arrow keys, nothing to fall out of step.
        bool retype = caretDistance is > 0 and <= 3 && tail.All(c => c is ' ' or '\t' || char.IsPunctuation(c));
        bool learntRetype = !target.RetypeInsteadOfArrows && Health?.RetypeIn(target.AppName) == true;   // D95
        // D122: a fix on an earlier line is written by putting the caret on it through UI Automation where the field allows
        // it (no arrow keys to miscount across a line break), checked before anything is typed. Unless that has gone
        // wrong in this program too (then D121's miss). So is a long fix on the caret's own line (D117's pause applies to
        // both): retyping 91 characters took the heavy Intercom page longer than the check waits, and stepping that far
        // with arrows is what goes wrong in such editors; placed, only the replacement is typed.
        // D125, user report (Intercom note: "unfortunatelytunately"): short arrow-key fixes went wrong there too (6 and 5
        // characters back: text doubled, then a learnt retype lost 10). Every fix that would step with arrows is placed;
        // only D28's short retype of the space or punctuation after the word stays as it is.
        // D143 (screen test on the heavy Intercom page: "tye " retyped came out "tythe", and the next word lost its "We"):
        // two of the retype's four Backspaces were applied after the keys that followed. In a browser the short retype is
        // placed too, so no Backspace is ever sent there; desktop programs keep D28's retype.
        bool placed = w.Layer != Layer.Undo && caretDistance > 0
                      && target.CanPlaceCaret && Learning.Tunables.PlaceEnabled.On && Health?.PlaceUnsafe(target.AppName) != true;   // D155: a switch in the brain
        // D121: a program where a fix on an earlier line went wrong gets fixes on the caret's own line only (D122: unless placed).
        // D213 (GitHub's app run, Firefox on a 1024-wide screen: "fro a" came out "frora"): a line wrapped in a narrow box is
        // two lines there too. Firefox takes one more arrow press at the wrap, so the fix went in one character off.
        if (!placed && w.Layer != Layer.Undo && Health?.SameLineOnly(target.AppName) == true
            && (tail.Contains('\n') || (Learning.Tunables.WriteSameScreenLine.On && target.WrapsBack(caretDistance) == true))) { Drop(w, "same-line-only"); return false; }
        bool shortRetype = retype;   // D143: the fall-back when placing is refused
        if (placed) retype = false;
        else if ((target.RetypeInsteadOfArrows || learntRetype) && caretDistance > 0)
        {
            // D46: CKEditor (Teams) applies arrow keys after the edits that follow them, so delete back and retype. D89:
            // so does any program where a fix stepped to with arrows has gone wrong (learnt, WhatsApp's editor). Never
            // across a line break: retyping it means pressing Enter, and Enter sends the message in Teams and WhatsApp.
            // D109 tried retyping across a line break with Shift+Enter: in CKEditor a 131-character retype that included one
            // came out with capitals and "<" for ",", so fixes on an earlier line stay skipped there (a miss, never damage).
            if (target.RetypeInsteadOfArrows && (tail.Contains('\n') || caretDistance > options.RetypeMaxDistance)) { Drop(w, "retype-unsafe"); return false; }
            // D101, user report "if I press a new line it stops correcting": a program that only learnt to retype (D89)
            // dropped every fix on an earlier line. Arrow keys work there often enough, and D99 puts a caret left short
            // back, so the fix is stepped to instead.
            retype = !(tail.Contains('\n') || caretDistance > options.RetypeMaxDistance);
        }
        // D100: Shift (or Ctrl, Alt) pressed during the read: wait for it to be let go, next tick.
        if (w.Layer != Layer.Undo && keys.ModifierHeld) return false;
        // D105: the last look for a key, right before sending: the checks above (mistakes, words, mentions) take long
        // enough for a key to arrive, and a key that reaches the app before the batch puts the whole fix one place off
        // ("oe has" fixed to "oerhas", real-typing test). Edge itself never reorders a batch and later keys (probe).
        if (keys.LatestKeySeq != session.LastKeySeq) return false;
        long seqAtWrite = keys.LatestKeySeq;
        // D118, user reports (Intercom email: "Best Wishes,w", "update. y", "uuupdate"): after a fix on an earlier line the
        // Right presses didn't carry the caret back across the line break, so it stopped at the end of the line above and
        // the user's next letter went there. When the user is typing at the very end of the field (nothing after the
        // caret), the way back is Ctrl+End instead, which lands at the end however the editor counts its line breaks.
        bool toEnd = !placed && !retype && w.Layer != Layer.Undo && caretDistance > 0 && tail.Contains('\n') && TextNorm.Comparable(win.After).Length == 0;
        bool sent = placed
            ? target.ApplyEditPlaced(w.Original, tail, w.Replacement, seqAtWrite)
            : toEnd
            ? target.ApplyEditThenEnd(caretDistance, deleteCount, w.Replacement, seqAtWrite)
            : w.Layer == Layer.Undo
            ? (retype ? target.ApplyEdit(0, caretDistance + deleteCount, w.Replacement + tail) : target.ApplyEdit(caretDistance, deleteCount, w.Replacement))
            // D105: fenced: applied only if no key got to the app after this look (undo runs with Ctrl held, so it isn't).
            : retype
                ? target.ApplyEdit(0, caretDistance + deleteCount, w.Replacement + tail, seqAtWrite)
                : target.ApplyEdit(caretDistance, deleteCount, w.Replacement, seqAtWrite);
        // D105: a key seen between that look and the send most likely reached the app first (logged with the outcome).
        bool raced = keys.LatestKeySeq != seqAtWrite;
        if (!sent && target.LastEditBlocked) return false;   // nothing reached the app: the next tick tries again
        // D143: a short fix the field wouldn't show selected (Claude and ChatGPT do now and then) is retyped as before (D28)
        // rather than missed; any other refused fix is dropped, nothing typed (D122).
        if (!sent && placed && target.LastEditRefused && shortRetype && w.Layer != Layer.Undo)
        {
            // D152 (stress run, Slate: "apologisw " and the user's "y in se" lost): keys came in while placing was tried, so
            // the record's caret distance is already out of date. The fence would refuse the retype, but on a busy PC the
            // keyboard hook ran seconds behind and some of its Backspaces got through. Nothing is sent; the next quiet tick
            // tries again (D144).
            if (keys.LatestKeySeq != seqAtWrite) { w.Waiting = "place-refused"; return false; }
            placed = false;
            retype = true;
            sent = target.ApplyEdit(0, caretDistance + deleteCount, w.Replacement + tail, seqAtWrite);
            if (!sent && target.LastEditBlocked) return false;
        }
        // D144 (Chrome/Slate on GitHub: "not-selected", and "their" stayed): a refusal is often only the field being slow to
        // show the selection; nothing was typed, so the fix waits for the next tick and is tried again, three times in all.
        if (!sent && placed && target.LastEditRefused && ++w.PlaceRefusals < Learning.Tunables.PlaceRetries.Int) { w.Waiting = "place-refused"; w.NotBeforeMs = clock.NowMs + Learning.Tunables.PlaceRetryGapMs.Int; return false; }
        if (!sent && placed && target.LastEditRefused) { Health?.PlaceRefused(target.AppName); Drop(w, "place-refused"); return false; }   // D122: nothing typed; D162: counted

        // Compared the way the field reports text (D42): a blank line counts once however the editor shows it.
        string before = TextNorm.Comparable(win.Before);
        string newTyped = typed[..w.Start] + w.Replacement + tail;
        // D146: the read may be shorter than the record (read only so far back): then the expected text is the record's.
        int typedLen = TextNorm.Comparable(typed).Length;
        string expectedBefore = (before.Length >= typedLen ? before[..^typedLen] : "") + TextNorm.Comparable(newTyped);
        if (!sent)
        {
            // Nothing was sent (focus had moved to another app): nothing to verify, nothing damaged.
            Drop(w, "not-sent");
            session.Break(SessionBreakReason.FocusChange);
            return false;
        }
        int reach = caretDistance + TextNorm.Elements(w.Replacement) + 2;   // D120: the check must see the fix itself
        if (!target.Verify(expectedBefore, win.After, reach)
            && (placed   // D122: the repairs step with arrow keys, which is what a placed fix avoids
                || (!RepairedCase(target, w, expectedBefore, win.After, retype, caretDistance, tail, seqAtWrite)
                    && !RepairedCaret(target, expectedBefore, win.After, retype ? 0 : caretDistance, seqAtWrite))))   // 4.6.d, D84, D99
        {
            counters.Desync();
            Health?.VerifyFailed(target.AppName);   // D81
            if (placed) Health?.PlaceFailed(target.AppName);   // D122
            else if (tail.Contains('\n') && w.Layer != Layer.Undo) Health?.LineFixFailed(target.AppName);   // D121
            // D95: which way the failed fix was written (no text), so a report like "not picking it up" can be answered.
            WriteDropped?.Invoke(w.Layer, $"verify-failed {(placed ? "placed" : retype ? "retype" : "arrows")} distance={caretDistance} lines={tail.Count(c => c == '\n')}{(raced ? " raced" : "")}");
            if (!placed && !retype && caretDistance > 0 && Health is not null && !Health.RetypeIn(target.AppName))
            {
                Health.ArrowsFailed(target.AppName);   // D89: this program's fixes are retyped from now on
                ArrowsFailed?.Invoke(target.AppName);
            }
            // D95: retyping, chosen because arrows had failed here, failed too: count it, so the way that works wins.
            else if (retype && learntRetype && caretDistance > 0) Health?.RetypeFailed(target.AppName);
            _queue.Clear();
            Desynced?.Invoke(win.TargetId);
            // D42: a mismatch after writing is usually the app's own doing (autocorrect, how it stores a line break), not
            // damage, so start again from what the field now shows and keep correcting. Only a field that keeps
            // surprising us (three times in a minute) is left alone for the rest of the session, as 4.6.d says.
            var recent = _verifyFailures.TryGetValue(win.TargetId, out var list) ? list : _verifyFailures[win.TargetId] = [];
            recent.RemoveAll(at => clock.NowMs - at > 60_000);
            recent.Add(clock.NowMs);
            var fresh = target.ReadWindow();
            if (recent.Count >= 3 || !fresh.CaretKnown)
            {
                session.Break(SessionBreakReason.Desync);
                _desynced[win.TargetId] = session.Generation;   // the rest of this session only
            }
            else session.Resync(fresh.Before);   // D61: refused if this read lags; the next check finds the mismatch
            return false;
        }

        _queue.Remove(w);
        _lastWriteAtMs = clock.NowMs;   // D119
        _lastWriteWasLong = caretDistance > options.LongFixDistance || tail.Contains('\n') || (retype && caretDistance > 20);
        int delta = w.Replacement.Length - (w.End - w.Start);
        foreach (var other in _queue.ToArray())
        {
            if (other.Start >= w.End) { other.Start += delta; other.End += delta; }
            else if (other.End > w.Start) _queue.Remove(other);   // overlapped the edit just written
        }
        session.ApplyOwnEdit(w.Start, w.End, w.Replacement);
        if (w.Layer == Layer.Instant) counters.Instant();
        else if (w.Layer == Layer.Ai) counters.Ai();
        if (w.Layer != Layer.Undo) Health?.Written(target.AppName);   // D81
        // D64: what the user feels, from the key that finished the word or sentence to the fix being in the field.
        if (w.Layer is Layer.Instant or Layer.Ai && w.KeyAtMs >= 0)
            counters.Timings.Record(w.Layer == Layer.Instant ? "instant.keyToFix" : "ai.keyToFix", clock.NowMs - w.KeyAtMs);

        var notice = new CorrectionNotice(win.TargetId, w.Layer, caretDistance, TextNorm.Elements(w.Replacement), seqAtWrite, w.Original, w.Replacement, retype);
        Written?.Invoke(notice, w, newTyped);
        return true;
    }

    /// <summary>A write that was dropped and why (a reason code, never text).</summary>
    public event Action<Layer, string>? WriteDropped;

    /// <summary>
    /// D74: the record was resynced from the field. A queued fix whose text from its start to the caret is unchanged in
    /// the new record is moved to the same place in it; the rest are dropped, counted and logged. Before, every queued fix
    /// vanished silently on a resync (the endurance run lost 1 instant fix in 6 this way while typing fast in Notepad).
    /// </summary>
    public void OnResynced(string oldTyped, long oldGeneration)
    {
        string now = session.Typed;
        foreach (var w in _queue.Where(q => q.Generation == oldGeneration).ToArray())
        {
            string tail = w.Start <= oldTyped.Length ? oldTyped[w.Start..] : "";
            if (tail.Length > 0 && now.EndsWith(tail, StringComparison.Ordinal))
            {
                int delta = now.Length - oldTyped.Length;
                w.Start += delta;
                w.End += delta;
                w.Generation = session.Generation;
            }
            else Drop(w, "cleared-on-resync");
        }
    }

    /// <summary>D74, D76: the field didn't match the typed record before a write (kinds of character, never text).</summary>
    public event Action<string>? Mismatch;



    /// <summary>
    /// D61: no letter, digit or apostrophe right before typed[start..end], and the space or punctuation that ended the
    /// word still after it. A word fix is decided at that separator; if the word now touches the caret, the user deleted
    /// the separator and is still working on the word (and the field's text after the caret can be hidden behind Edge's
    /// suggestion, so it can't be trusted to show what follows).
    /// </summary>
    private static bool IsWholeWord(string typed, int start, int end)
    {
        static bool Joins(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’';
        return (start == 0 || !Joins(typed[start - 1])) && end < typed.Length && !Joins(typed[end]);
    }

    /// <summary>D60: true when the field shows a letter or digit right before the start of the typed record.</summary>
    private static bool StartsMidWord(string fieldBefore, string typed)
    {
        string f = TextNorm.Comparable(fieldBefore), t = TextNorm.Comparable(typed);
        int at = f.Length - t.Length - 1;
        return at >= 0 && t.Length > 0 && f.EndsWith(t, StringComparison.Ordinal) && char.IsLetterOrDigit(f[at]);
    }

    /// <summary>D84: changes that were mistakes, never made again. Null: none remembered.</summary>
    public Health.MistakeMemory? Mistakes { get; set; }

    /// <summary>D84: a fix landed in the wrong case and was typed again (program name only).</summary>
    public event Action<string>? CaseRepaired;

    /// <summary>D89: a fix stepped to with arrow keys failed its check; the program's fixes are retyped from now on.</summary>
    public event Action<string>? ArrowsFailed;

    /// <summary>
    /// D84, user report "things are all uppercase": the fix landed, but in capitals it wasn't sent in (Shift or Caps Lock
    /// caught our keys, or the app changed them). If the field shows exactly the expected text except for letter case,
    /// and nothing was typed since, the same edit is sent again once and checked again.
    /// </summary>
    private bool RepairedCase(ITextTarget target, PendingWrite w, string expectedBefore, string after, bool retype, int caretDistance, string tail, long seqAtWrite)
    {
        if (keys.LatestKeySeq != seqAtWrite) return false;
        var fresh = target.ReadWindow();
        if (!fresh.CaretKnown) return false;
        string b = TextNorm.Comparable(fresh.Before);
        int n = Math.Min(expectedBefore.Length, TextNorm.Comparable(w.Replacement + tail).Length + 16);
        string want = expectedBefore[^n..];
        if (!b.EndsWith(want, StringComparison.OrdinalIgnoreCase) || b.EndsWith(want, StringComparison.Ordinal)) return false;
        int replaced = TextNorm.Elements(w.Replacement);
        bool sent = retype ? target.ApplyEdit(0, caretDistance + replaced, w.Replacement + tail) : target.ApplyEdit(caretDistance, replaced, w.Replacement);
        if (!sent || !target.Verify(expectedBefore, after)) return false;
        CaseRepaired?.Invoke(target.AppName);
        return true;
    }

    /// <summary>D99: a fix landed but the caret was left short of the user's place (program name and count only).</summary>
    public event Action<string, int>? CaretRepaired;

    /// <summary>
    /// D99, user report (Intercom email, "DWGfFile"): the fix landed, but the editor lost some of the Right presses that
    /// step back to the user's place, so the caret sat inside the text and the next keys the user typed went there. If the
    /// field shows exactly the expected text with the caret a few characters short, and nothing was typed since, the
    /// missing Right presses are sent and the fix is checked again.
    /// </summary>
    private bool RepairedCaret(ITextTarget target, string expectedBefore, string after, int caretDistance, long seqAtWrite)
    {
        if (caretDistance == 0 || keys.LatestKeySeq != seqAtWrite) return false;
        var fresh = target.ReadWindow();
        if (!fresh.CaretKnown) return false;
        int shortBy = TextNorm.CaretShort(expectedBefore, fresh.Before, fresh.After, caretDistance);
        if (shortBy == 0 || keys.LatestKeySeq != seqAtWrite || !target.MoveCaretRight(shortBy) || !target.Verify(expectedBefore, after)) return false;
        CaretRepaired?.Invoke(target.AppName, shortBy);
        return true;
    }

    /// <summary>D81: the field is stuck disagreeing with the record: drop what's queued, leave it alone this session, learn it.</summary>
    private void GiveUp(string targetId, string app)
    {
        foreach (var w in _queue.ToArray()) Drop(w, "stuck");
        _desynced[targetId] = session.Generation;
        _refusedResyncs = 0;
        Health?.Stuck(app);
        Stuck?.Invoke(app);
    }

    /// <summary>D81: a field was given up on as stuck (program name only).</summary>
    public event Action<string>? Stuck;

    /// <summary>Why the last write was dropped (a reason code, never text): for tests and the diagnostics log.</summary>
    public string LastDropReason { get; private set; } = "";

    private static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// D127: a fix of whole words must still sit on word edges (no word runs on across either end); a fix of a few letters
    /// inside a word must still be inside the word it was made for.
    /// </summary>
    private static bool StillAimed(string typed, PendingWrite w)
    {
        // D134 (real-use run on GitHub's CPU, answers 2-6 s late: "for t thehe project", "a thet th of thee end"): a word
        // the model adds ("the") carries no word of its own to check. Its place must be between words, and the word it
        // adds must not already be there (a late answer adding it a second time).
        if (w.Original.Length == 0 && w.Words.Count == 0)
        {
            bool insideWord = w.Start > 0 && w.Start < typed.Length && char.IsLetterOrDigit(typed[w.Start - 1]) && char.IsLetterOrDigit(typed[w.Start]);
            string added = w.Replacement.Trim();
            string next = new(typed.AsSpan(Math.Min(w.Start, typed.Length)).TrimStart().ToArray().TakeWhile(c => !char.IsWhiteSpace(c)).ToArray());
            string prev = new(typed[..Math.Min(w.Start, typed.Length)].TrimEnd().Reverse().TakeWhile(c => !char.IsWhiteSpace(c)).Reverse().ToArray());
            bool alreadyThere = added.Length > 0 && (string.Equals(Letters(next), Letters(added.Split(' ')[0]), StringComparison.OrdinalIgnoreCase)
                                                    || string.Equals(Letters(prev), Letters(added.Split(' ')[^1]), StringComparison.OrdinalIgnoreCase));
            return !insideWord && !alreadyThere;
        }
        if (w.Words.Count == 0) return true;
        if (Letters(w.Original) == Letters(string.Concat(w.Words)))
        {
            bool startOk = w.Start == 0 || w.Start >= typed.Length || !char.IsLetterOrDigit(typed[w.Start - 1]) || !char.IsLetterOrDigit(typed[w.Start]);
            bool endOk = w.End == 0 || w.End >= typed.Length || !char.IsLetterOrDigit(typed[w.End]) || !char.IsLetterOrDigit(typed[w.End - 1]);
            return startOk && endOk;
        }
        return Letters(WriteGuard.WholeWords(typed, w.Start, w.End, w.Replacement).Before) == Letters(string.Concat(w.Words));
    }

    private void Drop(PendingWrite w, string reason)
    {
        _queue.Remove(w);
        counters.Dropped();
        LastDropReason = reason;
        WriteDropped?.Invoke(w.Layer, reason);
    }
}
