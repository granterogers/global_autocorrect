using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Session;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Core.Telemetry;
using GlobalAutocorrect.Core.Text;
using GlobalAutocorrect.Core.Write;

namespace GlobalAutocorrect.Core.Ai;

/// <summary>
/// The AI layer (4.4): at a sentence end or a pause, sends the current sentence plus up to two before it, diffs the
/// cleaned text, applies the "no rewrite" rules and queues the surviving edits. The request runs while the user keeps
/// typing (12.3); only the write waits.
/// </summary>
public sealed class AiTrigger(EngineOptions options, IClock clock, ILlmClient llm, EditRules rules, Counters counters)
{
    private sealed record Pending(Task<LlmResult> Task, long RequestedAtMs, string Context, int ContextStartInTyped, long Generation, long KeySeq, long KeyAtMs)   // KeyAtMs: D64
    {
        /// <summary>D220: "en", or "es" for a Spanish request (Spanish prompt and rules).</summary>
        public string Language { get; init; } = "en";
    }

    /// <summary>D220, D235: the rules for a request in each other language (with its dictionary). A language not here is never sent.</summary>
    public IReadOnlyDictionary<string, EditRules> LanguageRules { get; init; } = new Dictionary<string, EditRules>();

    /// <summary>D220, D235: the language packs and English dictionary <see cref="LanguageGuess"/> weighs.</summary>
    public IReadOnlyList<LanguagePack> Packs { get; init; } = [];
    public Instant.ISpellChecker? EnglishSpeller { get; init; }

    /// <summary>D234, D235: whether a language with rules is corrected now (the user's and the brain's switches).</summary>
    public Func<string, bool> Corrects { get; init; } = _ => true;

    private string? LanguageOf(string text) => LanguageGuess.Language(text, Packs, EnglishSpeller);

    /// <summary>D220: the language the field was last written in, as the engine remembers it (null: English or not known).</summary>
    public Func<string?>? Remembered { get; init; }

    /// <summary>
    /// D220: what to send of <paramref name="ctx"/>: from where its last run of sentences in one language starts, and that
    /// language ("en" or "es"); null when it is another language, or Spanish with Spanish correction off. Before, a context
    /// of English and then Spanish went to the model whole, which "corrected" the Spanish towards English, and the edits
    /// were refused or written over Spanish words.
    /// </summary>
    private (int From, string Language)? SendablePart(string ctx)
    {
        int from = Learning.Tunables.LangSentenceCheck.On ? LanguageGuess.SameLanguageTail(ctx, Packs, EnglishSpeller) : 0;
        string part = ctx[from..];
        string? lang = LanguageOf(part);
        // Too few words to tell ("Vale, ok."), in a field that was being written in Spanish: still Spanish.
        if (lang is null && LanguageGuess.EnglishWords(part) == 0 && Remembered?.Invoke() is { } remembered) lang = remembered;
        if (lang is null) return (from, "en");
        return LanguageRules.ContainsKey(lang) && Corrects(lang) ? (from, lang) : null;
    }

    private Pending? _pending;
    private int _pendingShift;   // D45: own fixes written earlier in the text since the request went out
    private int _pendingStaleFrom = int.MaxValue;   // D229: the answer's positions from here on moved (context offsets)

    /// <summary>
    /// D45: one of our fixes was written at [<paramref name="start"/>, <paramref name="end"/>) while a request is out.
    /// If it lies before that request's context, the reply's positions move by the same amount. Two lines finished with
    /// Enter in a row lost every fix of the second: the first line's fixes landed first and moved the text under it.
    /// </summary>
    public void NoteOwnEdit(int start, int end, int replacementLength)
    {
        if (_pending is null) return;
        int ctxAt = _pending.ContextStartInTyped + _pendingShift;
        if (end <= ctxAt) _pendingShift += replacementLength - (end - start);
        // D229 (stress fuzzer, seed 10866: "laee!" became "laet!"): a fix of ours written inside the text a request is out
        // for moves everything after it, so the answer's positions from there on no longer fit. A one-letter fix still
        // "matched" at its old place, one letter off. Its edits from that point are not written; the text is asked again.
        else if (start < ctxAt + _pending.Context.Length) _pendingStaleFrom = Math.Min(_pendingStaleFrom, Math.Max(0, start - ctxAt));
    }
    private long _lastTriggerSeq = -1;
    private bool _rerun;

    public bool InFlight => _pending is not null;

    /// <summary>D38: fixes obvious misspellings the model's reply left behind. Null turns it off ("Cautious").</summary>
    public NonWordSweep? Sweep { get; init; }

    /// <summary>D43: characters taken in at the front of the typed buffer, so queued writes can move with them.</summary>
    public event Action<int>? Extended;

    /// <summary>D76: the field didn't match the typed record when the AI was asked (kinds of character, never text).</summary>
    public event Action<string>? Mismatch;

    /// <summary>
    /// D246: the model's edits that were not written and why: rule reason codes, "other-language" (D116) and counts, never
    /// text (8.6). A stress run's miss in three editors, fixed in every replay, left no trace in the log.
    /// </summary>
    public event Action<string>? Refused;

    /// <summary>D49: true for a word that is obviously not a word (no dictionary, personal dictionary or UK word list).</summary>
    public Func<string, bool>? IsObviousNonWord { get; init; }

    private readonly HashSet<string> _revisited = new(StringComparer.Ordinal);
    private long _revisitGeneration = -1;
    private static int MaxRevisitsPerSession => Learning.Tunables.AiMaxRevisits.Int;   // D155

    /// <summary>
    /// D49 (the user's idea): once the user has paused, look back over everything typed in this stretch (the typed
    /// buffer, up to 4,000 characters, across paragraphs) for a finished sentence that still holds an obvious
    /// misspelling, and send that sentence (with the one before it, for context) to the AI again. Each sentence once.
    /// The first pass can miss: the model's fix was refused, or arrived while the text was moving.
    /// </summary>
    public bool TryRevisit(TypingSession session, ITextTarget target, Func<string, bool> isDesynced)
    {
        if (IsObviousNonWord is null || _pending is not null || clock.NowMs - session.LastKeyAtMs < options.RevisitAfterMs) return false;
        if (_revisitGeneration != session.Generation) { _revisited.Clear(); _revisitGeneration = session.Generation; }
        if (_revisited.Count >= MaxRevisitsPerSession) return false;
        // D213 (GitHub's app run: 5-6% of a core at rest after typing): a record that turned up nothing to look back at is
        // not spell-checked again on every 25 ms tick while the user is away; only once it changes.
        var state = (session.Generation, session.LastKeySeq, session.Length);
        if (state == _revisitQuiet) return false;
        string typed = session.Typed;
        var spans = FinishedSentences(typed);
        for (int k = spans.Count - 1; k >= 0; k--)
        {
            var (s, e) = spans[k];
            string key = s + ":" + typed[s..e];
            if (_revisited.Contains(key) || !HasObviousNonWord(typed[s..e]) || LanguageOf(typed[s..e]) is not null) continue;   // D116, D220
            _revisited.Add(key);
            var win = target.ReadWindow();
            if (!win.CaretKnown || isDesynced(win.TargetId) || !session.MatchesField(win.Before)) return false;
            int ctxStart = k > 0 && !typed.AsSpan(spans[k - 1].Start, s - spans[k - 1].Start).Contains('\n') ? spans[k - 1].Start : s;
            string ctx = typed[ctxStart..e];
            if (SendablePart(ctx) is not { Language: "en" } part) continue;   // D220: the sentence before in another language
            ctxStart += part.From; ctx = ctx[part.From..];
            counters.AiRequest();
            _pendingShift = 0; _pendingStaleFrom = int.MaxValue;
            _pending = new Pending(llm.CleanAsync(ctx, CancellationToken.None), clock.NowMs, ctx, ctxStart, session.Generation, session.LastKeySeq,
                KeyAtMs: -1);   // D64: a look-back, seconds after the last key by design: not a wait the user feels
            return true;
        }
        _revisitQuiet = state;
        return false;
    }

    private (long, long, int) _revisitQuiet = (-1, -1, -1);

    private bool HasObviousNonWord(string sentence) =>
        Tokeniser.Tokenise(sentence).Any(t => t.IsWord && !t.IsProtected && t.Length >= 2 && char.IsLower(t.Text[0])
                                              && t.Text.All(char.IsLetter) && IsObviousNonWord!(t.Text));

    /// <summary>[start, end) of each sentence that has been finished (a full stop, ! or ? then a space, or a line break).</summary>
    private static List<(int Start, int End)> FinishedSentences(string s)
    {
        var list = new List<(int, int)>();
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            bool stop = s[i] == '\n' || (s[i] is '.' or '!' or '?' && i + 1 < s.Length && char.IsWhiteSpace(s[i + 1]));
            if (!stop) continue;
            int end = s[i] == '\n' ? i : i + 1;
            if (end > start && s[start..end].Trim().Length > 0) list.Add((start, end));
            start = i + 1;
            while (start < s.Length && s[start] == ' ') start++;
        }
        return list;
    }

    /// <summary>D154: something has been typed since the last request (the line isn't checked as it stands).</summary>
    public bool Unchecked(TypingSession session) => session.Length > 0 && session.LastKeySeq != _lastTriggerSeq;

    /// <summary>D154: a failed read is waiting for its retry.</summary>
    public bool RetryPending => _retryPending;

    /// <summary>4.4.a: true when the user has paused long enough and typed something since the last request.</summary>
    public bool PauseDue(TypingSession session) =>
        session.Length > 0 && session.LastKeySeq != _lastTriggerSeq && clock.NowMs - session.LastKeyAtMs >= options.PauseMs
        && clock.NowMs >= _retryAtMs;

    // A read that fails (a busy app) doesn't use up the trigger: retry shortly, a few times (found by E2E in ProseMirror).
    private long _retryAtMs = long.MinValue;
    private long _failedSeq = -1;
    private int _failedReads;
    private bool _retryPending;
    // D65: browsers draw a key tens of milliseconds after it arrives, so a read at the sentence end often hasn't caught
    // up. It used to wait for the 700 ms pause trigger (CI timings: a third of browser AI fixes took ~900 ms with an
    // instant model). Now it tries again every 40 ms, for up to 800 ms, while no new key arrives.
    private static int RetryAfterMs => Learning.Tunables.AiRetryAfterMs.Int;   // D155
    private static int MaxReadRetries => Learning.Tunables.AiMaxReadRetries.Int;

    private void ReadFailed(TypingSession session)
    {
        if (_failedSeq != session.LastKeySeq) { _failedSeq = session.LastKeySeq; _failedReads = 0; }
        if (++_failedReads >= MaxReadRetries)
        {
            _lastTriggerSeq = session.LastKeySeq;   // give up on this text: a password box etc.
            Mismatch?.Invoke("ai gave up: the field could not be read in step with the keys (D124)");   // never silent
        }
        _retryAtMs = clock.NowMs + RetryAfterMs;
        _retryPending = _failedReads < MaxReadRetries;
    }

    /// <summary>D65: a read that failed or lagged is due another try (no key has arrived since).</summary>
    public bool RetryDue(TypingSession session) =>
        _retryPending && _pending is null && session.LastKeySeq == _failedSeq && clock.NowMs >= _retryAtMs;

    /// <summary>
    /// D207: the typing session ends (a click back into the text, an edit key) right after a paragraph the model hasn't
    /// seen: it is sent now, from the record that ends, and its answer comes back late, so its fixes are kept and written
    /// at the next pause if the field still shows their text (WriteGate.Orphan). Nothing is sent while another is waiting.
    /// </summary>
    public void RequestOnBreak(string oldTyped, long oldGeneration)
    {
        if (_pending is not null || !Learning.Tunables.WriteKeepAcrossBreaks.On) return;
        int end = oldTyped.Length;
        while (end > 0 && oldTyped[end - 1] is '\n' or ' ') end--;
        if (end == 0) return;
        int paraStart = oldTyped.LastIndexOf('\n', end - 1) + 1;
        string para = oldTyped[paraStart..end];
        if (_checkedGeneration == oldGeneration && _checked.Contains(para)) return;   // the model has seen it as it stands
        int ctxStart = paraStart + SentenceSplitter.StartOfLastSentences(para, options.ContextSentences);
        string ctx = oldTyped[Math.Max(ctxStart, paraStart)..end];
        if (ctx.Trim().Length < 3 || SendablePart(ctx) is not { } part) return;   // D116, D220
        ctx = ctx[part.From..];
        if (ctx.Trim().Length < 3) return;
        counters.AiRequest();
        _pendingShift = 0; _pendingStaleFrom = int.MaxValue;
        _pending = new Pending(llm.CleanAsync(ctx, part.Language, CancellationToken.None), clock.NowMs, ctx, 0, oldGeneration, -1, clock.NowMs) { Language = part.Language };
    }

    public void Start(TypingSession session, ITextTarget target, Func<string, bool> isDesynced)
    {
        if (_pending is not null) { _rerun = true; return; }
        _retryPending = false;   // set again below if this read fails too (D65)
        var win = target.ReadWindow();
        if (!win.CaretKnown) { ReadFailed(session); return; }   // 4.1.b, 10.6.c (retried shortly)
        if (isDesynced(win.TargetId)) { _lastTriggerSeq = session.LastKeySeq; Mismatch?.Invoke("ai skipped: field left alone after desyncs (D124)"); return; }
        if (session.TrimUnshown(win.Before, clock.NowMs) is > 0 and var unshown) Mismatch?.Invoke($"ai unshown={unshown}: keys recorded that never reached the field (D124)");
        if (!session.MatchesField(win.Before))
        {
            if (session.FieldBehind(win.Before)) { ReadFailed(session); return; }   // the app hasn't drawn the last keys yet
            // D42: the field differs from what was typed (the app's own autocorrect, a paste): carry on from what it shows.
            counters.FieldMismatch();
            Mismatch?.Invoke("ai " + MismatchKind.Describe(session.Typed, win.Before));   // D76: kinds of character only
            if (!session.Resync(win.Before)) { ReadFailed(session); return; }   // D61: the read is behind the keys
        }
        _lastTriggerSeq = session.LastKeySeq;
        // D43: the whole paragraph, not only what was typed since the last click or paste.
        if (options.FixWholeParagraph && session.ExtendToParagraph(win.Before) is > 0 and var added) Extended?.Invoke(added);

        // D42: the context comes from the typed buffer, which was just checked against the field (and reaches back to the
        // paragraph start, D43), so edit positions are in typed coordinates by construction. Taken from the field text,
        // they were off by one for every blank line an editor reports as a single break.
        string before = session.Typed;
        const int typedStart = 0;
        // D8: one paragraph only. If the caret is just after Enter, that's the paragraph that has just ended: it used to
        // be the empty new one, so a paragraph finished with Enter never reached the AI at all (user report, Intercom).
        int end = before.Length;
        while (end > 0 && before[end - 1] == '\n' && end > typedStart) end--;
        int paraStart = end == 0 ? 0 : before.LastIndexOf('\n', end - 1) + 1;
        // D101: a paragraph finished with Enter while a request was in flight (or a read lagged) was never sent: the follow-up
        // request saw the caret in the next paragraph. Any of the last few paragraphs whose final text the AI hasn't seen
        // goes first; the current one follows as soon as that answer is in.
        if (_checkedGeneration != session.Generation || _checked.Count > 200) { _checked.Clear(); _checkedGeneration = session.Generation; }
        bool earlier = false;
        if (EarlierUnchecked(before, paraStart) is { } older)
        {
            (paraStart, end) = older;
            earlier = true;
            _rerun = true;
        }
        _checked.Add(before[paraStart..end]);
        int ctxStart = paraStart + SentenceSplitter.StartOfLastSentences(before[paraStart..end], options.ContextSentences);   // 4.4.b
        ctxStart = Math.Max(ctxStart, paraStart);
        string ctx = earlier ? before[ctxStart..end] : before[ctxStart..];
        if (ctx.Trim().Length == 0 || before.Length <= Math.Max(ctxStart, typedStart)) return;
        // D116: another language: not sent, not corrected. D220: Spanish is, as Spanish; only the sentences at the end in one language.
        if (SendablePart(ctx) is not { } part) return;
        ctxStart += part.From; ctx = ctx[part.From..];
        if (ctx.Trim().Length == 0) return;

        counters.AiRequest();
        _pendingShift = 0; _pendingStaleFrom = int.MaxValue;
        _pending = new Pending(llm.CleanAsync(ctx, part.Language, CancellationToken.None), clock.NowMs, ctx, ctxStart - typedStart,
            session.Generation, session.LastKeySeq, session.LastKeyAtMs) { Language = part.Language };
    }

    /// <summary>
    /// Collects a finished result. It is only used once the clock has moved past request time plus the model's
    /// latency, which in production is always true and lets the eval run on virtual time with real model latency.
    /// </summary>
    /// <summary>D207: fixes from an answer that came back after its typing session ended.</summary>
    public Action<IReadOnlyList<Write.WriteGate.Orphan>>? LateAnswer { get; set; }

    public IReadOnlyList<PendingWrite> Poll(TypingSession session, out bool rerun)
    {
        rerun = false;
        var p = _pending;
        if (p is null || !p.Task.IsCompleted) return [];
        if (p.Task.IsFaulted || p.Task.IsCanceled)
        {
            _pending = null;
            counters.AiFailure();
            rerun = TakeRerun();
            return [];
        }
        var result = p.Task.Result;
        if (clock.NowMs < p.RequestedAtMs + (long)result.LatencyMs) return [];
        _pending = null;
        rerun = TakeRerun();
        LastLatencyMs = result.LatencyMs;
        counters.Timings.Record("ai.model", result.LatencyMs);   // D64
        _recent.Enqueue(result.LatencyMs);
        if (_recent.Count > 20) _recent.Dequeue();
        if (p.Generation != session.Generation)
        {
            // D207: the typing session ended while the model was answering (a click back into the text, an edit key): its
            // fixes are kept with the text around them, to be found again in the field at the next pause, not lost.
            if (LateAnswer is not null && Learning.Tunables.WriteKeepAcrossBreaks.On)
            {
                string late = AlignToContext(p.Context, result.Text);
                var lateVerdicts = RulesFor(p).Filter(p.Context, late, WordDiff.Compute(p.Context, late));
                // Right to left, each against the text as the model saw it, so earlier offsets stay as they were.
                var kept = lateVerdicts.Accepted
                    .Where(e => EditInRequestLanguage(p, e))
                    .OrderByDescending(e => e.Start)
                    .Select(e => Write.WriteGate.Keep(Layer.Ai, p.Context, e.Start, e.End, e.Replacement, clock.NowMs, e.OriginalWords))
                    .OfType<Write.WriteGate.Orphan>()
                    .ToList();
                if (kept.Count > 0) LateAnswer(kept);
            }
            return [];
        }

        string cleaned = AlignToContext(p.Context, result.Text);
        var verdicts = RulesFor(p).Filter(p.Context, cleaned, WordDiff.Compute(p.Context, cleaned));
        counters.Rejected(verdicts.Verdicts.Count(v => !v.Accepted));
        var writes = new List<PendingWrite>();
        int staleFrom = _pendingStaleFrom;
        int otherLanguage = 0;
        foreach (var e in verdicts.Accepted)
        {
            if (!EditInRequestLanguage(p, e)) { otherLanguage++; continue; }   // D116: a sentence in another language
            if (e.End > staleFrom || e.Start >= staleFrom) { rerun = true; continue; }   // D229: moved since: asked again
            int s = p.ContextStartInTyped + _pendingShift + e.Start, en = p.ContextStartInTyped + _pendingShift + e.End;
            if (s < 0) continue;   // D5: outside what the user typed this session
            writes.Add(new PendingWrite(Layer.Ai, p.Generation, s, en, p.Context[e.Start..e.End], KeepTypedCapital(p.Context, e), clock.NowMs, p.KeySeq, e.OriginalWords)
            { KeyAtMs = p.KeyAtMs, Before = e.Start == e.End ? p.Context[Math.Max(0, e.Start - 3)..e.Start] : null });   // D169
        }
        if (Refused is not null && (verdicts.WholeRejection != RejectReason.None || otherLanguage > 0 || verdicts.Verdicts.Any(v => !v.Accepted)))   // D246
        {
            var why = verdicts.Verdicts.Where(v => !v.Accepted).GroupBy(v => v.Reason).Select(g => $"{g.Key}={g.Count()}").ToList();
            if (verdicts.WholeRejection != RejectReason.None) why.Insert(0, $"whole:{verdicts.WholeRejection}");
            if (otherLanguage > 0) why.Add($"other-language={otherLanguage}");
            Refused($"lang={p.Language} edits={verdicts.Verdicts.Count} {string.Join(" ", why)}");
        }
        // D193 (user report, Intercom: "Best Wihes," would become "Best wishes,"): a spelling fix keeps the capital the user
        // typed. The model writes sign-offs its own way ("Best wishes,"), and a capital the user chose is their style, not a
        // mistake (4.5). Only a one-word fix whose spelling changes, typed Capitalised (not all capitals), model's word in
        // lower case. Switch: Ai.KeepTypedCapital. The edit is the smallest change ("Wi" → "wis"), so the capital is only
        // at stake when it starts at the word's first letter; otherwise the typed capital is left untouched anyway.
        static string KeepTypedCapital(string context, TextEdit e)
        {
            if (!Learning.Tunables.AiKeepTypedCapital.On || e.Kind != EditKind.Substitution || e.OriginalWords.Count != 1 || e.NewWords.Count != 1) return e.Replacement;
            string typed = e.OriginalWords[0], model = e.NewWords[0];
            bool capitalised = typed.Length > 1 && char.IsUpper(typed[0]) && typed.Skip(1).Any(char.IsLower);
            if (!capitalised || model.Length == 0 || !char.IsLower(model[0]) || string.Equals(typed, model, StringComparison.OrdinalIgnoreCase)) return e.Replacement;
            int wordAt = context.IndexOf(typed, Math.Max(0, e.SpanStart), StringComparison.Ordinal);
            if (wordAt != e.Start || e.Replacement.Length == 0 || e.Replacement[0] != model[0]) return e.Replacement;
            return char.ToUpperInvariant(e.Replacement[0]) + e.Replacement[1..];
        }
        if (Sweep is not null && p.Language == "en" && rules.Settings.LenientWithNonWords)   // D220: the sweep is English
        {
            foreach (var f in Sweep.Find(p.Context, verdicts.Accepted, verdicts.Verdicts.Where(v => !v.Accepted).Select(v => v.Edit).ToArray()))
            {
                int s = p.ContextStartInTyped + _pendingShift + f.Start;
                if (s < 0) continue;   // D5
                if (f.End > staleFrom || f.Start >= staleFrom) { rerun = true; continue; }   // D229
                writes.Add(new PendingWrite(Layer.Ai, p.Generation, s, p.ContextStartInTyped + _pendingShift + f.End, f.Original, f.Replacement, clock.NowMs, p.KeySeq, [f.Original]) { KeyAtMs = p.KeyAtMs });
            }
        }
        return writes;
    }

    private EditRules RulesFor(Pending p) => LanguageRules.TryGetValue(p.Language, out var r) ? r : rules;

    /// <summary>
    /// D116: an edit in a sentence of another language is dropped. D220: in a Spanish request, one in a sentence that reads
    /// as English or a third language is.
    /// </summary>
    private bool EditInRequestLanguage(Pending p, TextEdit e)
    {
        string sentence = LanguageGuess.SentenceAt(p.Context, e.Start);
        string? lang = LanguageOf(sentence);
        if (p.Language == "en") return lang is null;
        if (!(lang == p.Language || (lang is null && LanguageGuess.EnglishWords(sentence) == 0))) return false;
        // The Spanish rules know English words too (names, "email"), but only to fix a word that is no word at all:
        // a Spanish word never becomes an English one ("Oye" → "One").
        return Packs.FirstOrDefault(pk => pk.Code == p.Language)?.Speller is not { } own || !e.OriginalWords.Any(w => Bare(w) is { Length: > 0 } b && own.IsValid(b))
            || e.NewWords.All(w => Bare(w) is not { Length: > 0 } b || own.IsValid(b));
        static string Bare(string w) => w.Trim().Trim('.', ',', ';', ':', '!', '?', '¿', '¡', '"', '\'', '(', ')');
    }

    /// <summary>
    /// The model returns trimmed text and tends to end every reply with a full stop. Keep the user's own leading and
    /// trailing whitespace (the space they just typed must survive), and don't add closing punctuation to a sentence the
    /// user hasn't finished: they are still typing after it.
    /// </summary>
    public static string AlignToContext(string context, string modelText)
    {
        string trimmed = context.TrimEnd();
        string lead = context[..(context.Length - context.TrimStart().Length)];
        string trail = context[trimmed.Length..];
        string text = modelText.Trim();
        bool userEnded = trimmed.Length > 0 && trimmed[^1] is '.' or '!' or '?';
        if (!userEnded && text.Length > 0 && text[^1] is '.' or '!' && !trimmed.EndsWith(text[^1]))
            text = text[..^1];
        return lead + text + trail;
    }

    private readonly Queue<double> _recent = new();

    /// <summary>Median of the last 20 clean-ups: the "typical clean-up time" on the Home page (9.3.a).</summary>
    public double TypicalLatencyMs
    {
        get
        {
            if (_recent.Count == 0) return 0;
            var s = _recent.Order().ToArray();
            return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
        }
    }

    /// <summary>Latency of the last completed request (6.3.d, 9.3.a).</summary>
    public double LastLatencyMs { get; private set; }

    // D101: paragraphs as the AI last saw them, this session.
    private readonly HashSet<string> _checked = new(StringComparer.Ordinal);
    private long _checkedGeneration = -1;

    /// <summary>D101: [start, end) of the latest of the few paragraphs before <paramref name="currentStart"/> whose text, as it
    /// stands, was never sent to the AI. Null if they all were.</summary>
    private (int Start, int End)? EarlierUnchecked(string typed, int currentStart)
    {
        int end = currentStart, seen = 0;
        while (end > 0 && seen < options.ParagraphsLookedBack)
        {
            while (end > 0 && typed[end - 1] == '\n') end--;
            if (end == 0) break;
            int start = typed.LastIndexOf('\n', end - 1) + 1;
            string p = typed[start..end];
            if (p.Trim().Length > 0)
            {
                seen++;
                if (!_checked.Contains(p) && p.Any(char.IsLetter)) return (start, end);
            }
            end = start;
        }
        return null;
    }

    private bool TakeRerun()
    {
        bool r = _rerun;
        _rerun = false;
        return r;
    }
}
