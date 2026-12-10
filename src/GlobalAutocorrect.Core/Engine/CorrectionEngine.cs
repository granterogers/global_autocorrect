using GlobalAutocorrect.Core.Ai;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Session;
using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Core.Telemetry;
using GlobalAutocorrect.Core.Text;
using GlobalAutocorrect.Core.Undo;
using GlobalAutocorrect.Core.Write;

namespace GlobalAutocorrect.Core.Engine;

/// <summary>What the engine needs from outside. The personal dictionary is passed as two delegates.</summary>
public sealed record EngineDeps(
    IClock Clock,
    IKeyMonitor Keys,
    ISpellChecker Speller,
    ISuggester Suggester,
    ILlmClient? Llm,
    Func<string, bool> IsPersonalWord,
    Func<string, bool> AddPersonalWord,
    Counters Counters,
    Action<string>? ObserveWord = null,           // 7.3: prediction history, word counts only
    Func<string, bool>? NoteUnrecognised = null,  // 8.5: auto-learn after 3 uses; true when the word was added
    Action<string?, string?, string>? ObservePhrase = null,  // D40: (two back, one back, word) within a sentence
    Func<string, string, long>? PairCount = null,  // D37/D38: corpus count of a word pair
    Func<string, long>? WordCount = null,          // D37: corpus count of a word
    Action<string?>? PhraseWord = null,            // D142: each plain word finished, null where a phrase must stop
    ISpellChecker? SpanishSpeller = null,          // D220: es_ES; null: Spanish is only recognised, never corrected
    ISuggester? SpanishSuggester = null,
    IReadOnlyList<Text.LanguagePack>? Languages = null);   // D235: the language packs the user added, each corrected

/// <summary>
/// Feature A end to end (0.2): instant layer on each finished word, AI layer on sentence ends and pauses, all writes
/// through the write gate, plus undo. Not thread-safe: the host calls it from one thread. Typing never waits on it (4.6.e).
/// </summary>
public sealed class CorrectionEngine
{
    private readonly EngineOptions _o;
    private readonly EngineDeps _d;
    private readonly InstantCorrector _instant;
    private readonly Dictionary<string, InstantCorrector> _instantFor = new(StringComparer.Ordinal);   // D220, D235: by language
    private readonly IReadOnlyList<Text.LanguagePack> _packs;   // D235: Spanish (D220) and the added packs
    private readonly ISpellChecker? _english;                    // the English dictionary, when there is another language to tell apart
    private readonly TidyRules _tidy;
    private readonly AiTrigger? _ai;
    private readonly WriteGate _gate;
    private readonly UndoManager _undo = new();

    public TypingSession Session { get; } = new();
    public ITextTarget? Target { get; private set; }
    public bool Paused { get; set; }
    public Counters Counters => _d.Counters;
    public double LastAiLatencyMs => _ai?.LastLatencyMs ?? 0;
    public double TypicalAiLatencyMs => _ai?.TypicalLatencyMs ?? 0;
    public bool AiInFlight => _ai?.InFlight ?? false;
    public int QueuedWrites => _gate.Count;

    /// <summary>Tests only: queue a write as if a layer had decided it (D127: a late answer for a word already fixed).</summary>
    public void EnqueueForTest(PendingWrite w) => _gate.Enqueue(w);
    public string LastDropReason => _gate.LastDropReason;
    public CorrectionRecord? LastCorrection => _undo.Last;

    /// <summary>D81: what the app learns per program and how carefully it writes there.</summary>
    public Health.AppHealth? Health { get => _gate.Health; set => _gate.Health = value; }

    /// <summary>D81: a field was given up on as stuck (program name only).</summary>
    public event Action<string>? Stuck;

    /// <summary>D84: changes that turned out to be mistakes, never made again.</summary>
    public Health.MistakeMemory? Mistakes { get => _gate.Mistakes; set => _gate.Mistakes = value; }

    /// <summary>D84: something was learnt from a mistake: "undone", "typed-back", "guard-..." or "case-repaired" (never text).</summary>
    public event Action<string>? LearntFromMistake;

    /// <summary>
    /// D84: the user finished a word exactly where one of our recent fixes was, and it is the word as it was before the
    /// fix: they typed it back. That fix was a mistake, as surely as an undo (4.8.c), and is treated the same way.
    /// </summary>
    private void NoticeTypedBack(FinishedWord fw)
    {
        int end = fw.Start + fw.Word.Length;
        string typed = Session.Typed;
        TextWindow? field = null;   // D185: read at most once, and only for a word that is a recent fix's original
        foreach (var rec in _undo.Recent.ToArray())
        {
            // The word just finished ends the words as they were before the fix, and isn't what the fix made.
            if (!rec.WordsBefore.EndsWith(fw.Word, StringComparison.OrdinalIgnoreCase) || string.Equals(fw.Word, rec.WordsAfter, StringComparison.Ordinal)) continue;
            bool samePlace = rec.Generation == Session.Generation && rec.WordsStart == fw.Start
                             && string.Equals(fw.Word, rec.WordsBefore, StringComparison.OrdinalIgnoreCase);
            if (!samePlace && !TypedBackInItsPlace(rec, typed, end, ref field)) continue;
            _undo.Recent.Remove(rec);
            Mistakes?.Remember(rec.WordsBefore, rec.WordsAfter);
            foreach (var w in UndoManager.WordsToLearn(rec)) _d.AddPersonalWord(w);   // as an undo does (4.8.c)
            _d.Counters.Undo();
            Health?.Undone(Target?.AppName ?? "");
            LearntFromMistake?.Invoke("typed-back");
        }
    }

    /// <summary>
    /// D212, user: "if I correct it more than once, that means I don't want you to recorrect it". A fix about to be made is
    /// one made recently (within Learn.TypedBackWithinSeconds) with the same words before and after, after the same text
    /// (Learn.TypedBackContextChars of it): the user took that fix back, or the text would be fixed already. A fix with
    /// nothing before it never counts (D189: a cleared box and a new message).
    /// </summary>
    private bool RepeatOfRecentFix(string before, string after, string textBefore, long generation)
    {
        if (!Learning.Tunables.LearnRepeatIsUndo.On) return false;
        string pre = TextNorm.Normalise(textBefore);
        foreach (var rec in _undo.Recent)
        {
            if (_d.Clock.NowMs - rec.AtMs > (long)(Learning.Tunables.TypedBackWithinSeconds.Value * 1000)) continue;
            if (!string.Equals(rec.WordsBefore, before, StringComparison.OrdinalIgnoreCase) || !string.Equals(rec.WordsAfter, after, StringComparison.Ordinal)) continue;
            // The same typing session and the very same place: the same typo twice in a message is two fixes, and a box
            // cleared and typed again is a new session (D189), not a rejection; D185 judges a fix deleted and typed back
            // after a restart.
            if (rec.Generation == generation && rec.WordsStart == textBefore.Length && pre.Length > 0) return true;
        }
        return false;
    }

    /// <summary>
    /// D185, user: "if I remove your correction and type the same thing again, that's my way of saying I don't want that
    /// word corrected". Deleting a fix with Ctrl+Backspace, a selection or a click restarts the typing session, so the
    /// fix's position and session (D84's match) no longer line up with the word typed back. It is in the fix's place when
    /// the words as they were before the fix were typed again, recently, right after the same text that was before them:
    /// the same typo typed again somewhere else follows other text, and must not teach the app the typo. The typed record
    /// is checked first; if it restarted too recently to show enough of that text, the field is read once.
    /// D189 (a test on LinkedIn: the user cleared the message and typed it again, and the first word's capital was
    /// learnt as unwanted): the text before the words must still be the text from before the fix, not typed again. So a
    /// fix with nothing before it (the start of a line or field) never counts here, and neither does one whose text
    /// before it was typed again after the typing session restarted: that is a cleared box and a new message.
    /// </summary>
    private bool TypedBackInItsPlace(CorrectionRecord rec, string typed, int end, ref TextWindow? field)
    {
        if (_d.Clock.NowMs - rec.AtMs > (long)(Learning.Tunables.TypedBackWithinSeconds.Value * 1000)) return false;
        string ctx = TextNorm.Normalise(rec.WordsContext);
        int need = Math.Min(ctx.Length, Learning.Tunables.TypedBackContextChars.Int);
        if (need == 0) return false;   // D189: nothing before the fix to show it is still in its place
        int start = end - rec.WordsBefore.Length;
        if (start >= 0 && end <= typed.Length && string.Equals(typed[start..end], rec.WordsBefore, StringComparison.OrdinalIgnoreCase))
        {
            string pre = typed[..start];
            // D189: the record restarted since the fix and holds text before the words: that text was typed again.
            if (rec.Generation != Session.Generation && pre.Length > 0) return false;
            if (Before(TextNorm.Normalise(pre), whole: false) is { } fromRecord) return fromRecord;
        }

        // The typed record restarted after the fix was deleted: what the field shows before the caret decides.
        field ??= Target?.ReadWindow();
        if (field is not { CaretKnown: true } w || w.TargetId != rec.TargetId) return false;
        string f = TextNorm.Normalise(w.Before);
        int at = f.LastIndexOf(rec.WordsBefore, StringComparison.OrdinalIgnoreCase);
        // The words end at the caret, give or take the space or punctuation that finished them (a field may lag a key).
        if (at < 0 || f[(at + rec.WordsBefore.Length)..].Any(char.IsLetterOrDigit) || f.Length - (at + rec.WordsBefore.Length) > 3) return false;
        return Before(f[..at], whole: true) ?? false;

        // True or false when the text before the words shows enough to say; null when the typed record is too short to tell.
        bool? Before(string pre, bool whole)
        {
            if (pre.Length < need) return whole ? false : null;
            return string.Equals(pre[^need..], ctx[^need..], StringComparison.Ordinal);
        }
    }

    /// <summary>After each verified write: underline it (4.7).</summary>
    public event Action<CorrectionNotice>? Corrected;
    public event Action<string>? Desynced;

    /// <summary>A queued write that was dropped and why (a reason code, never text).</summary>
    public event Action<Layer, string>? WriteDropped;

    /// <summary>D74: the field didn't match the typed record before a write (codes and lengths only).</summary>
    public event Action<string>? Mismatch;

    /// <summary>D246: the AI's edits that were not written and why (reason codes and counts, never text).</summary>
    public event Action<string>? AiRefused;

    public CorrectionEngine(EngineOptions options, EngineDeps deps)
    {
        _o = options.Validate();
        _d = deps;
        _instant = new InstantCorrector(deps.Speller, deps.Suggester, deps.IsPersonalWord);
        var packs = new List<Text.LanguagePack>();
        if (deps.SpanishSpeller is { } es) packs.Add(Text.LanguagePack.Spanish(es, deps.SpanishSuggester));   // D220
        packs.AddRange((deps.Languages ?? []).Where(p => p.Code != "es" || deps.SpanishSpeller is null));
        _packs = packs;
        _english = packs.Count > 0 ? deps.Speller : null;
        foreach (var pack in packs)
            if (pack.Suggester is { } suggester)
                _instantFor[pack.Code] = new InstantCorrector(pack.Speller, suggester, deps.IsPersonalWord) { Language = pack.Code };
        _tidy = new TidyRules(deps.Speller);
        if (deps.Llm is not null)
            _ai = new AiTrigger(_o, deps.Clock, deps.Llm, new EditRules(_o.Rules, deps.Speller, deps.IsPersonalWord) { PairCount = deps.PairCount, WordCount = deps.WordCount }, deps.Counters)
            {
                Sweep = deps.PairCount is null ? null : new NonWordSweep(deps.Speller, deps.Suggester, deps.IsPersonalWord, deps.PairCount),
                // D49: not in the dictionary, the personal dictionary or the UK word list.
                IsObviousNonWord = _o.RevisitAfterMs <= 0 ? null : w => !deps.Speller.IsValid(w) && !deps.IsPersonalWord(w)
                    && !(deps.Suggester.Lookup(w.ToLowerInvariant(), 1) is [{ Distance: 0 }]),
                // D220: Spanish sent as Spanish, with rules that know Spanish words; the field's language as remembered.
                // A Spanish message holds names and English words too ("Oliver", "email"): either dictionary will do there.
                // D235: the same for every language pack.
                LanguageRules = packs.ToDictionary(p => p.Code, p => new EditRules(_o.Rules, new EitherSpeller(p.Speller, deps.Speller), deps.IsPersonalWord), StringComparer.Ordinal),
                Packs = packs,
                EnglishSpeller = _english,
                Corrects = Corrects,
                Remembered = Remembered,
            };
        _gate = new WriteGate(_o, deps.Clock, deps.Keys, Session, deps.Counters);
        if (_ai is not null) _ai.Extended += _gate.Shift;   // D43
        if (_ai is not null) _ai.Mismatch += d => Mismatch?.Invoke(d);   // D76
        if (_ai is not null) _ai.Refused += d => AiRefused?.Invoke(d);   // D246
        _gate.Written += (notice, w, typedAfter) =>
        {
            if (w.Layer != Layer.Undo) _undo.Record(notice, w, typedAfter, Session.Generation, _d.Clock.NowMs);
            _ai?.NoteOwnEdit(w.Start, w.End, w.Replacement.Length);   // D45
            _pendingLearn.RemoveAll(p => w.Words.Contains(p.Word, StringComparer.OrdinalIgnoreCase));   // it was a typo
            Corrected?.Invoke(notice);
        };
        _gate.Desynced += id => { _undo.Clear(); Desynced?.Invoke(id); };
        _gate.WriteDropped += (layer, reason) => WriteDropped?.Invoke(layer, reason);
        _gate.Mismatch += d => Mismatch?.Invoke(d);
        _gate.Stuck += app => Stuck?.Invoke(app);   // D81
        _gate.CaseRepaired += _ => LearntFromMistake?.Invoke("case-repaired");   // D84
        _gate.ArrowsFailed += _ => LearntFromMistake?.Invoke("arrows-failed");   // D89
        _gate.CaretRepaired += (_, n) => LearntFromMistake?.Invoke($"caret-repaired short={n}");   // D99
        _gate.WriteDropped += (_, reason) => { if (reason.StartsWith("guard-", StringComparison.Ordinal) || reason == "known-mistake") LearntFromMistake?.Invoke(reason); };
        Session.Resynced += _gate.OnResynced;   // D74
        Session.Breaking += _gate.OnBreaking;   // D207
        _gate.RepeatOfRecentFix = RepeatOfRecentFix;   // D212
        if (_ai is not null)
        {
            _ai.LateAnswer = _gate.AddOrphans;   // D207
            Session.Breaking += (old, gen, reason) =>
            {
                if (reason is not (SessionBreakReason.FocusChange or SessionBreakReason.Desync or SessionBreakReason.Overflow)) _ai.RequestOnBreak(old, gen);
            };
        }
    }

    /// <summary>Focus moved to another field (or none). Breaks the typing session.</summary>
    public void SetTarget(ITextTarget? target)
    {
        _targetOk = null;
        Target = target;
        Session.Break(SessionBreakReason.FocusChange);
        _gate.Clear();
    }

    public void OnInput(KeyInput k)
    {
        // D73: Chromium can announce focus on the field being typed in long after typing began (nightly CI: 22 characters
        // in, mid-word). If the focused field still shows exactly what was typed, it is the same field: carry on.
        if (k.Kind == KeyKind.FocusChange && Target is not null && Session.Length >= 3
            && Target.ReadWindow() is { CaretKnown: true } w && Session.MatchesField(w.Before))
            return;
        if (k.Kind == KeyKind.Char && k.Char == '\n') NoticeEnter();   // D154: before Apply, while the record still has the line
        var effect = Session.Apply(k);
        if (k.Kind is KeyKind.FocusChange or KeyKind.Click) _targetOk = null;   // possibly a different field now
        if (Paused || Target is null) { _ownSpaceAt = -1; return; }
        TakesOwnSpaceBack(k);   // D216

        if (effect.Word is { } typedBack && _undo.Recent.Count > 0) NoticeTypedBack(typedBack);   // D84: before it could be "fixed" again
        string? fix = null;
        if (effect.Word is not null) LookAtField();   // D220: the field's language, at the first word typed in it
        // D116: a paragraph that reads as another language (Spanish...) is left as typed: no instant fixes, no tidying.
        // D220: Spanish gets the Spanish instant layer instead.
        string? lang = (effect.Word is not null || (k.Kind == KeyKind.Char && char.IsWhiteSpace(k.Char))) ? LanguageAt(effect.Word) : null;
        bool foreign = lang is not null;
        if (effect.Word is { } fw && _o.InstantEnabled)
        {
            fix = WordFixFor(fw, lang);
            if (fix is not null)
            {
                _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, fw.Start, fw.End, fw.Word, fix, _d.Clock.NowMs, k.Seq) { WholeWord = true, CapitalIfSentenceStart = fw.Start == 0 && _o.TidySpacing });   // D167
                _gate.TryWrite(Target);   // straight away if nothing else was typed (4.3.a)
            }
        }
        bool aiStartsNow = effect.SentenceEnded && _ai is not null && _o.AiEnabled;
        // D55: spacing and punctuation, decided at the space or Enter after them (only when no word was fixed on this key).
        // On a key that sends the sentence to the AI, the AI fixes it instead: an instant edit inside a request's text
        // would leave that request's positions out of date, and one of the two writes would be dropped.
        if (fix is null && !aiStartsNow && !foreign && _o.InstantEnabled && _o.TidySpacing && k.Kind == KeyKind.Char && char.IsWhiteSpace(k.Char)
            && _tidy.Find(Session.Typed) is { } t)
        {
            _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, t.Start, t.End, t.Original, t.Replacement, _d.Clock.NowMs, k.Seq));
            _gate.TryWrite(Target);
        }
        // D245: "later ." at a sentence end, or in Spanish, was left to the AI or left as typed, and stayed. Queued before
        // the AI starts: the AI's fixes are all to its left, so their places don't move when it lands.
        // At a space only: at Enter the line break is in the record already, and the held Enter has had its turn.
        else if (fix is null && (aiStartsNow || foreign) && k.Kind == KeyKind.Char && k.Char is ' ' or '\t'
                 && MarkSpaceFix(Session.Length - 1, foreign) is { } m)
        {
            _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, m.Start, m.End, m.Original, m.Replacement, _d.Clock.NowMs, k.Seq));
            _gate.TryWrite(Target);
        }
        if (effect.Word is { } learnt) Learn(learnt.Word, corrected: fix is not null, learnt.Start, fix, foreign);
        if (effect.Word is { } finished) NoteLanguage(finished);   // D220
        // D142: a phrase stops at a sentence end, a line break, and anything that isn't typing on (a click, a paste, a
        // shortcut, moving the caret, another field).
        if (effect.SentenceEnded || (k.Kind == KeyKind.Char && k.Char == '\n') || k.Kind is not (KeyKind.Char or KeyKind.Backspace))
            _d.PhraseWord?.Invoke(null);
        if (aiStartsNow)
            _ai!.Start(Session, Target, _gate.IsDesynced);   // 4.4.a sentence end
    }

    private int _ownSpaceAt = -1;
    private long _ownSpaceGeneration;

    /// <summary>D245: a space before the mark that ends the chunk at <paramref name="end"/>, not already being fixed.</summary>
    private TidyFix? MarkSpaceFix(int end, bool otherLanguage)
    {
        if (!_o.InstantEnabled || !_o.TidySpacing || !Learning.Tunables.TidySpaceBeforePunctuation.On || !Learning.Tunables.TidyMarkSpaceAlways.On) return null;
        return TidyRules.SpaceBeforeMark(Session.Typed, end, otherLanguage) is { } m && !_gate.HasFrom(Layer.Instant, m.Start) ? m : null;
    }

    /// <summary>
    /// D245: Enter straight after "word ." (or straight after a completion's own space, before the mark is even read) is
    /// held, so the space goes before the line break does. Cheap: it runs on every tick.
    /// </summary>
    private bool MarkSpaceMayNeedFixing()
    {
        if (!_o.InstantEnabled || Session.Length < 2) return false;
        if (_ownSpaceAt >= 0 && _ownSpaceAt == Session.Length - 1 && _ownSpaceGeneration == Session.Generation && Learning.Tunables.SuggestMarkTakesSpace.On) return true;
        if (!_o.TidySpacing || !Learning.Tunables.TidySpaceBeforePunctuation.On || !Learning.Tunables.TidyMarkSpaceAlways.On) return false;
        string t = Session.Typed;
        return t[^1] is '.' or ',' or ';' or ':' or '!' or '?' && TidyRules.SpaceBeforeMark(t, t.Length, otherLanguage: false) is not null;
    }

    /// <summary>
    /// D216 (user report, Intercom: "I click on tab to autocomplete... then I put a period, and there's a space before the
    /// period"): Tab types the word and a space (D80); a full stop, comma or other mark typed straight after goes where the
    /// space is, as on a phone keyboard. The space was the app's own, so this is never the user's spacing changed. D55's
    /// tidy did this only at the next space, and on a key that sends the sentence to the AI (Enter after "."), left it to
    /// the AI, which kept it. Any other key first, and the space is the user's to keep.
    /// </summary>
    private bool TakesOwnSpaceBack(KeyInput k)
    {
        // D219 (the human typist, sandbox: "it's been a while !" after a completion): Shift, pressed for "!", "?" or ":",
        // came first and cleared the note. Keys that change nothing in the text leave it for the mark behind them.
        if (k.Kind == KeyKind.Other) return false;
        int at = _ownSpaceAt;
        _ownSpaceAt = -1;
        if (at < 0 || !Learning.Tunables.SuggestMarkTakesSpace.On || k.Kind != KeyKind.Char || k.Char is not ('.' or ',' or ';' or ':' or '!' or '?')) return false;
        string typed = Session.Typed;
        if (Session.Generation != _ownSpaceGeneration || typed.Length != at + 2 || typed[at] != ' ' || typed[at + 1] != k.Char) return false;
        _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, at, at + 2, " " + k.Char, k.Char.ToString(), _d.Clock.NowMs, k.Seq));
        _gate.TryWrite(Target!);   // straight away; Enter typed next is held until it is in (D154, D157)
        return true;
    }

    /// <summary>D116: the paragraph being typed, as far as the typed record goes.</summary>
    /// <summary>
    /// D141 (stress runs: the first word of a message, "fungers", stayed small): the typed record can't say what is before
    /// its first word, but the field can. A sentence starts there if nothing is before it, or a ".", "?", "!" or line break.
    /// </summary>
    /// <param name="wordEnd">Where the first word ends in the typed record: the field must show at least that much of it.</param>
    private bool FieldStartsASentenceHere(int wordEnd)
    {
        if (Target?.ReadWindow() is not { CaretKnown: true } w) return false;
        string before = TextNorm.Normalise(w.Before), typed = Session.Typed;
        // D149 (stress run: "fungers" small again, in the chat box): keys held during a placed write reach the field a
        // moment later, so the field can be a key or two behind the record. Any of the record's start that the field ends
        // with will do, as long as it includes the whole word.
        for (int shown = typed.Length; shown >= Math.Max(1, wordEnd); shown--)
        {
            if (!before.EndsWith(typed.AsSpan(0, shown), StringComparison.Ordinal)) continue;
            string pre = before[..^shown].TrimEnd(' ', '\t', '"', '\'', '(');
            return pre.Length == 0 || pre[^1] is '.' or '!' or '?' or '\n';
        }
        return false;
    }

    /// <summary>
    /// D116: the paragraph being typed reads as another language. D213: or the sentence holding <paramref name="word"/> does,
    /// as the AI layer judges it: on a line of English and then German, "im" was made "I'm".
    /// D220: the language at <paramref name="word"/> (null: English): its paragraph's, else its sentence's, else, while
    /// the sentence so far has no English word in it, the language the field was last written in. The first words of a
    /// Spanish sentence ("Claro", "Vale") are too few to tell, and were fixed as English typos.
    /// </summary>
    private string? LanguageAt(FinishedWord? word)
    {
        if (ParagraphLanguage() is { } p) return p;
        if (word is not { } w) return null;
        string sentence = Text.LanguageGuess.SentenceAt(Session.Typed, w.Start);
        if (Learning.Tunables.LangSentenceCheck.On && LanguageOf(sentence) is { } l) return l;
        return Text.LanguageGuess.EnglishWords(sentence) == 0 ? Remembered() : null;
    }

    /// <summary>
    /// D220 (stress run 102: "Oliiver," alone on an English email's greeting line, typed after a Spanish message in the same
    /// box, stayed as typed in every editor): the language at <paramref name="word"/> comes only from what the field
    /// remembers, its own paragraph and sentence saying nothing.
    /// </summary>
    private bool OnlyRemembered(FinishedWord word)
    {
        return ParagraphLanguage() is null && LanguageOf(Text.LanguageGuess.SentenceAt(Session.Typed, word.Start)) is null;
    }

    /// <summary>D220, D235: the language <paramref name="text"/> reads as, weighing every language pack (null: English).</summary>
    private string? LanguageOf(string text)
    {
        // D238: a finished word asks about the same paragraph and sentence several times (LanguageAt, NoteLanguage,
        // OnlyRemembered); each answer is worked out once.
        for (int i = 0; i < _langMemo.Length; i++)
            if (_langMemo[i].Text is { } t && string.Equals(t, text, StringComparison.Ordinal)) return _langMemo[i].Lang;
        string? lang = Text.LanguageGuess.Language(text, _packs, _english);
        _langMemo[_langMemoNext] = (text, lang);
        _langMemoNext = (_langMemoNext + 1) % _langMemo.Length;
        return lang;
    }

    private readonly (string? Text, string? Lang)[] _langMemo = new (string?, string?)[4];
    private int _langMemoNext;

    /// <summary>
    /// D220, D234, D235: <paramref name="code"/> is corrected as itself: it has a pack (the user added it), and Spanish
    /// only with the brain's and the user's switch on.
    /// </summary>
    private bool Corrects(string code) => _instantFor.ContainsKey(code)
        && (code != "es" || (Learning.Tunables.LangCorrectSpanish.On && _o.CorrectSpanish));

    // D220: the language each field was last written in (by the field's id; "" when it isn't known), and when.
    private readonly Dictionary<string, (string Lang, long AtMs)> _languages = new(StringComparer.Ordinal);
    private string _fieldId = "";
    private long _fieldLookedAt = -1;

    // D234: the program the field belongs to ("" when not known), for the language it was last written in.
    private string _appKey = "";

    /// <summary>
    /// D220: the language the field was last written in. D234 (user: "often I'm in WhatsApp typing Spanish and it's not
    /// detected"): else the language last written in the same program, for longer. A chat app's message box comes back
    /// as a new field after each message is sent, so the field alone forgot the language at every message, and a short
    /// message's first words ("Si", "Jaja") were too few to tell.
    /// </summary>
    private string? Remembered()
    {
        long now = _d.Clock.NowMs;
        double minutes = Learning.Tunables.LangRememberMinutes.Value;
        if (minutes > 0 && _languages.TryGetValue(_fieldId, out var r) && now - r.AtMs <= minutes * 60_000) return r.Lang;
        double appMinutes = Learning.Tunables.LangAppRememberMinutes.Value;
        return appMinutes > 0 && _appKey.Length > 0 && _languages.TryGetValue(AppKey, out var a) && now - a.AtMs <= appMinutes * 60_000 ? a.Lang : null;
    }

    private string AppKey => "app:" + _appKey;

    private void Remember(string? lang)
    {
        if (lang is null)
        {
            _languages.Remove(_fieldId);
            if (_appKey.Length > 0) _languages.Remove(AppKey);
            return;
        }
        _languages[_fieldId] = (lang, _d.Clock.NowMs);
        if (_appKey.Length > 0) _languages[AppKey] = (lang, _d.Clock.NowMs);
        while (_languages.Count > 64) _languages.Remove(_languages.MinBy(kv => kv.Value.AtMs).Key);
    }

    /// <summary>D220: after each word, what its paragraph or sentence says about the field's language.</summary>
    private void NoteLanguage(FinishedWord word)
    {
        if (_packs.Count == 0) return;   // without another language's dictionary, D116/D213 as before
        string sentence = Text.LanguageGuess.SentenceAt(Session.Typed, word.Start);
        if ((ParagraphLanguage() ?? LanguageOf(sentence)) is { } lang) Remember(lang);
        else if (Text.LanguageGuess.EnglishWords(sentence) >= 2) Remember(null);   // a sentence that is clearly English
    }

    /// <summary>
    /// D220: once per typing session, at its first word: which field this is, and what the text already above the caret
    /// says about its language (a reply under a Spanish message, a Spanish email being continued).
    /// </summary>
    private void LookAtField()
    {
        if (_fieldLookedAt == Session.Generation || _packs.Count == 0 || Target is null) return;
        _fieldLookedAt = Session.Generation;
        if (Learning.Tunables.LangRememberMinutes.Value <= 0 && !Learning.Tunables.LangFieldContext.On) return;
        if (Target.ReadWindow() is not { CaretKnown: true } w) return;
        _fieldId = w.TargetId ?? "";
        _appKey = Target.AppName ?? "";   // D234
        if (!Learning.Tunables.LangFieldContext.On) return;
        string before = TextNorm.Normalise(w.Before), typed = Session.Typed;
        if (before.EndsWith(typed, StringComparison.Ordinal)) before = before[..^typed.Length];
        if (before.Length > 400) before = before[^400..];
        if (before.Trim().Length == 0) return;
        if (LanguageOf(before) is { } lang) Remember(lang);
        else if (Text.LanguageGuess.EnglishWords(before) >= 3) Remember(null);
    }

    /// <summary>
    /// D242: the language of the paragraph being typed, as <see cref="LanguageOf"/> would give it. The paragraph's words
    /// up to its last space are counted once (<see cref="Text.LanguageGuess.Tally"/>) and only the rest at each ask: it was
    /// asked about whole, with both dictionaries, at every word (and at every word's first letter, D238), so the work and
    /// garbage grew with the paragraph, and a long email made typing lag.
    /// </summary>
    private string? ParagraphLanguage()
    {
        string t = Session.Typed;
        if (ReferenceEquals(t, _paraAsked)) return _paraLang;   // the same text: Typed is the same string until it changes
        int end = t.Length > 0 && t[^1] == '\n' ? t.Length - 1 : t.Length;
        int start = end == 0 ? 0 : t.LastIndexOf('\n', end - 1) + 1;
        bool same = _paraTally is not null && _paraStart == start && _paraCut <= end
            && string.CompareOrdinal(t, start, _paraText, start, _paraCut - start) == 0;
        if (!same)
        {
            _paraTally = new Text.LanguageGuess.Tally(_packs, _english);
            _paraStart = _paraCut = start;
        }
        _paraText = t;
        int cut = start;
        for (int i = end - 1; i >= start; i--)
            if (char.IsWhiteSpace(t[i])) { cut = i + 1; break; }
        if (cut > _paraCut) { _paraTally!.Add(t, _paraCut, cut); _paraCut = cut; }
        Text.LanguageGuess.Tally all = _paraTally!;
        if (end > _paraCut) { all = all.Copy(); all.Add(t, _paraCut, end); }
        _paraAsked = t;
        return _paraLang = all.Verdict();
    }

    private Text.LanguageGuess.Tally? _paraTally;
    private string _paraText = "";
    private int _paraStart, _paraCut;
    private string? _paraAsked;
    private string? _paraLang;

    private bool? _targetOk;

    /// <summary>
    /// Words are learnt (prediction history 7.3, auto-learn 8.5) only from a field the app may read: never a password
    /// field, an excluded app or an elevated window (8.3, 8.4, 10.8), and never while paused. The field is checked once
    /// per focus, not per word.
    /// </summary>
    private (long Generation, int Start) _lastLearnt = (-1, -1);

    private void Learn(string word, bool corrected, int start, string? fix, bool foreign = false)
    {
        if (_d.ObserveWord is null && _d.NoteUnrecognised is null && _d.ObservePhrase is null && _d.PhraseWord is null) return;
        // A word is finished by its punctuation and again by the space after it ("sir? "): learn it once.
        if (_lastLearnt == (Session.Generation, start)) return;
        _lastLearnt = (Session.Generation, start);
        _targetOk ??= Target!.ReadWindow().CaretKnown;
        if (_targetOk != true) return;
        string meant = fix ?? word;   // learn what the user meant: the instant fix if there was one
        // D142: phrases are made of plain words only: a number, link, email, @mention, unknown word, pasted text or
        // another language stops the phrase there, so none of them is ever kept.
        bool plain = !foreign && start >= Session.ProtectedEnd && meant.All(c => char.IsLetter(c) || c is '\'' or '’' or '-')
                     && (_d.Speller.IsValid(meant) || _d.IsPersonalWord(meant));
        _d.PhraseWord?.Invoke(plain ? meant : null);
        if (_d.Speller.IsValid(meant) || _d.IsPersonalWord(meant))
        {
            _d.ObserveWord?.Invoke(meant.ToLowerInvariant());
            if (_d.ObservePhrase is not null)
            {
                var (w1, w2) = WordsBefore(start);
                _d.ObservePhrase(w1, w2, meant);
            }
        }
        else if (!corrected && _d.NoteUnrecognised is not null) _pendingLearn.Add((word, _d.Clock.NowMs));
    }

    private static readonly System.Text.RegularExpressions.Regex WordOrStop =
        new(@"\p{L}+(?:['’]\p{L}+)*|[.!?\n]", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// D40: the two words before <paramref name="start"/> in the same sentence of what was typed; a sentence start is
    /// <c>"&lt;s&gt;"</c>. Before what this session typed, nothing is known, so the context is shorter rather than guessed.
    /// </summary>
    private (string? W1, string? W2) WordsBefore(int start)
    {
        var tokens = WordOrStop.Matches(Session.Typed[..Math.Min(start, Session.Typed.Length)]).Select(m => m.Value).ToList();
        static bool Stop(string t) => t is "." or "!" or "?" or "\n";
        const string S = Prediction.UserHistory.SentenceStart;
        if (tokens.Count == 0) return (null, null);                     // start of what this session saw: unknown
        if (Stop(tokens[^1])) return (null, S);                         // first word of a sentence
        string? w1 = tokens.Count < 2 ? null : Stop(tokens[^2]) ? S : tokens[^2];
        return (w1, tokens[^1]);
    }

    /// <summary>
    /// An unrecognised word only counts towards auto-learn (8.5) once it has survived a few seconds without being
    /// corrected; a typo the AI keeps fixing must never end up in the dictionary.
    /// </summary>
    private readonly List<(string Word, long At)> _pendingLearn = [];
    private static int LearnAfterMs => Learning.Tunables.LearnAfterMs.Int;   // D155

    private void SettleLearning()
    {
        long now = _d.Clock.NowMs;
        for (int i = _pendingLearn.Count - 1; i >= 0; i--)
        {
            if (now - _pendingLearn[i].At < LearnAfterMs) continue;
            _d.NoteUnrecognised!(_pendingLearn[i].Word);
            _pendingLearn.RemoveAt(i);
        }
    }

    /// <summary>
    /// D154 (user: "hold Enter … until the fix is in"): Enter is held in a field that sends on Enter. Ask the AI about the
    /// line now, without waiting for the pause, so its fixes can go in before the message is sent.
    /// </summary>
    public void CheckLineNow()
    {
        if (Paused || Target is null || _ai is null || !_o.AiEnabled) return;
        if (_ai.Unchecked(Session) && !_ai.InFlight) _ai.Start(Session, Target, _gate.IsDesynced);
    }

    /// <summary>D154: an AI answer, a retry or a fix is still on its way for what has been typed.</summary>
    /// <summary>The instant fix for a finished word (4.3, D92), with a sentence start's capital (D141), or null.</summary>
    /// <summary>
    /// D220: the instant fix for <paramref name="fw"/> in <paramref name="lang"/>: English, Spanish, or none for another
    /// language. Remembered Spanish alone is too weak for an instant fix in either language: the word goes to the AI, which
    /// sees its sentence (stress run 102: "Oliiver," after a Spanish message stayed as typed; "aor", meant "or", on an English
    /// line after a mixed one became Spanish "por").
    /// </summary>
    private string? WordFixFor(FinishedWord fw, string? lang) => lang switch
    {
        null => InstantFixFor(fw, _instant),
        { } code when Corrects(code) => OnlyRemembered(fw) ? null : InstantFixFor(fw, _instantFor[code]),
        _ => null,
    };

    /// <summary>
    /// D220: the instant layer's answer alone (no field reads). In English, a word of three letters or more that the Spanish
    /// dictionary has and the English one hasn't ("Bueno" became "Been", "Oye" "One", "necesito" "necessity") is left for
    /// the AI while its sentence has no English word yet.
    /// </summary>
    private string? RawFix(FinishedWord fw, InstantCorrector corrector)
    {
        if (corrector == _instant && Learning.Tunables.LangSpanishWordGuard.On && _packs.Count > 0 && fw.Word.Length >= 3
            && !_d.Speller.IsValid(fw.Word) && _packs.Any(p => p.Speller.IsValid(fw.Word))   // D235: any added language
            && Text.LanguageGuess.EnglishWords(Text.LanguageGuess.SentenceAt(Session.Typed, fw.Start)) == 0)
            return null;
        return corrector.TryCorrect(fw.Word, fw.IsSentenceStart, fw.PreviousWord, Target!.NamesNearby);
    }

    private string? InstantFixFor(FinishedWord fw, InstantCorrector corrector)
    {
        string? fix = RawFix(fw, corrector);
        // D141 (stress runs: "fungers" at a line's start became "fingers"): D55 capitalises a sentence start only on a
        // key where no word was fixed, and the instant fix keeps the case as typed, so a fixed first word stayed small.
        // With tidying on, the fix carries the sentence start's capital itself.
        if (fix is { Length: > 0 } && _o.TidySpacing && char.IsLower(fix[0]) && (fw.IsSentenceStart || (fw.Start == 0 && FieldStartsASentenceHere(fw.End))))
            fix = char.ToUpperInvariant(fix[0]) + fix[1..];
        return fix;
    }

    private long _aheadSeq = -1, _aheadGeneration = -1;
    private bool _aheadFix;

    /// <summary>
    /// D156 (stress: "provkded." then Enter: Enter itself finished the word, so its fix was placed across the new line
    /// and the break was lost): would the word at the caret be fixed if it were finished now? Worked out once per key.
    /// </summary>
    public bool WordAtEndWouldBeFixed()
    {
        if (Paused || Target is null || !_o.InstantEnabled) return false;
        if (MarkSpaceMayNeedFixing()) return true;   // D245
        if (_aheadSeq == Session.LastKeySeq && _aheadGeneration == Session.Generation) return _aheadFix;
        _aheadSeq = Session.LastKeySeq; _aheadGeneration = Session.Generation;
        if (Session.WordAtEnd() is not { } fw) return _aheadFix = false;
        // D238 (user: "typing is still stuck and slow to see the letter that I type"): the language is worked out once per
        // word, at its first letter, not again at every key. Weighing the whole paragraph with both dictionaries (D220) on
        // every key made about 300 KB of garbage per key; the collections that followed held the keyboard hook, which runs
        // in this process, and every key with it. The words before the one being typed decide the language anyway.
        if (_aheadLangGeneration != Session.Generation || _aheadLangStart != fw.Start)
        {
            _aheadLangGeneration = Session.Generation;
            _aheadLangStart = fw.Start;
            _aheadLang = LanguageAt(fw);
            _aheadOnlyRemembered = _aheadLang is not null && OnlyRemembered(fw);
        }
        _aheadFix = _aheadLang switch
        {
            null => RawFix(fw, _instant),
            { } code when Corrects(code) => _aheadOnlyRemembered ? null : RawFix(fw, _instantFor[code]),
            _ => null,
        } is not null;
        return _aheadFix;
    }

    private long _aheadLangGeneration = -1;
    private int _aheadLangStart = -1;
    private string? _aheadLang;
    private bool _aheadOnlyRemembered;

    /// <summary>
    /// D156: Enter is held. Its word is fixed now, on its own line, as the Enter would have had it fixed after; the
    /// Enter then goes once the fix is in. True if a fix was queued.
    /// </summary>
    public bool FinishWordForEnter()
    {
        if (Paused || Target is null || !_o.InstantEnabled) return false;
        // D245: "for hours ." Enter: the space goes first. A mark typed straight after a completion already has its write.
        if (Session.Length > 0 && Session.Typed[^1] is '.' or ',' or ';' or ':' or '!' or '?'
            && MarkSpaceFix(Session.Length, LanguageAt(null) is not null) is { } m)
        {
            _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, m.Start, m.End, m.Original, m.Replacement, _d.Clock.NowMs, _d.Keys.LatestKeySeq));
            _gate.TryWrite(Target);
            return true;
        }
        if (Session.WordAtEnd() is not { } fw) return false;
        if (WordFixFor(fw, LanguageAt(fw)) is not { } fix) return false;   // D220
        _gate.Enqueue(new PendingWrite(Layer.Instant, Session.Generation, fw.Start, fw.End, fw.Word, fix, _d.Clock.NowMs, _d.Keys.LatestKeySeq) { WholeWord = true });
        _gate.TryWrite(Target);
        return true;
    }

    /// <summary>D156: an instant fix (the word just finished) is waiting to be written.</summary>
    /// <summary>D222: set by the input loop; true while Enter is held for an instant fix (no AI write may go then).</summary>
    public Func<bool>? OnlyInstantNow { get => _gate.OnlyInstantNow; set => _gate.OnlyInstantNow = value; }

    public bool InstantFixPending => !Paused && Target is not null && _gate.Has(Layer.Instant);

    /// <summary>
    /// D224 (human typist, CKEditor: Enter held 1.6 s for an instant fix 45 characters back): what a held Enter waits
    /// for is the fix of the last word (and its punctuation); a fix further back lands as well after Enter, on its own
    /// line. With <c>Enter.HoldForLastWordOnly</c> off, any instant fix.
    /// </summary>
    public bool InstantFixPendingAtEnd
    {
        get
        {
            if (Paused || Target is null) return false;
            if (!Learning.Tunables.EnterHoldForLastWordOnly.On) return _gate.Has(Layer.Instant);
            string typed = Session.Typed;
            int end = typed.Length;
            while (end > 0 && char.IsWhiteSpace(typed[end - 1])) end--;
            int from = end;
            while (from > 0 && !char.IsWhiteSpace(typed[from - 1])) from--;
            return _gate.HasFrom(Layer.Instant, from);
        }
    }

    /// <summary>
    /// D254, user: "when I start a new line quickly ... that somehow trips you up" (an Intercom email: nothing on any line
    /// fixed, each line ended with Enter straight away). Does the line being typed hold a word the AI would likely fix: a
    /// word that isn't in the dictionary, the personal words or the word list (never a name mid-sentence, a number, a
    /// link, code or a mention), in English? Then Enter waits for the line's AI pass (<c>Enter.LineHoldMs</c>), so its
    /// fixes land on their own line, not behind a line break where some programs can't write them. Worked out once per key.
    /// </summary>
    public bool LineHasLikelyTypo()
    {
        if (Paused || Target is null || _ai is null || !_o.AiEnabled) return false;
        string typed = Session.Typed;
        if (ReferenceEquals(typed, _typoAsked)) return _typoLine;   // the same text: Typed is the same string until it changes
        _typoAsked = typed;
        // D238's lesson: nothing that grows with the text at every key. The line's finished words are looked at once each
        // (from where the last look stopped); at each key only the word being typed is.
        int from = typed.LastIndexOf('\n') + 1;
        if (from != _typoFrom || _typoGeneration != Session.Generation || typed.Length < _typoScanned)
        {
            (_typoFrom, _typoScanned, _typoFound, _typoSentenceStart, _typoGeneration) = (from, from, false, true, Session.Generation);
        }
        int cut = typed.Length;
        while (cut > _typoScanned && !char.IsWhiteSpace(typed[cut - 1])) cut--;
        if (cut > _typoScanned)
        {
            if (!_typoFound) _typoFound = LikelyTypoIn(typed, _typoScanned, cut, ref _typoSentenceStart);
            else _ = LikelyTypoIn(typed, _typoScanned, cut, ref _typoSentenceStart);
            _typoScanned = cut;
        }
        bool start = _typoSentenceStart;
        bool found = _typoFound || LikelyTypoIn(typed, cut, typed.Length, ref start, suggester: false);
        return _typoLine = found && ParagraphLanguage() is null;   // English lines only (another language's words aren't typos)
    }

    /// <summary>D254: a word in <paramref name="typed"/>[<paramref name="from"/>..<paramref name="to"/>] the AI would likely fix.</summary>
    private bool LikelyTypoIn(string typed, int from, int to, ref bool sentenceStart, bool suggester = true)
    {
        if (to <= from) return false;
        bool found = false;
        foreach (var t in Text.Tokeniser.Tokenise(typed[from..to]))
        {
            if (!t.IsWord) { if (t.Text.IndexOfAny(['.', '!', '?']) >= 0) sentenceStart = true; continue; }
            bool start = sentenceStart;
            sentenceStart = false;
            if (found) continue;
            string w = t.Text;
            if (t.IsProtected || w.Length < 2 || !w.All(char.IsLetter)) continue;
            if (!start && char.IsUpper(w[0])) continue;   // a name
            if (_d.Speller.IsValid(w) || _d.IsPersonalWord(w) || Learning.WordLists.Known.Contains(w)) continue;
            if (suggester && _d.Suggester.Lookup(w.ToLowerInvariant(), 1) is [{ Distance: 0 }]) continue;
            found = true;
        }
        return found;
    }

    private string? _typoAsked;
    private int _typoFrom = -1, _typoScanned;
    private long _typoGeneration = -1;
    private bool _typoFound, _typoSentenceStart = true, _typoLine;

    public bool LineFixesPending => !Paused && Target is not null && ((_ai is not null && _o.AiEnabled && (_ai.InFlight || _ai.RetryPending)) || _gate.Count > 0);

    // D154: just after Enter, one look at the field: empty means it sent the message (a chat box).
    private long _sendCheckAt;
    private bool _sendCheckHadText;

    private int _sendNewlineAt;

    private void NoticeEnter()
    {
        _sendCheckHadText = Session.Typed.TrimEnd('\n').Trim().Length > 0;
        _sendNewlineAt = Session.Length;   // where this Enter's line break goes in the record
        _sendCheckAt = _d.Clock.NowMs + Learning.Tunables.EnterSendCheckMs.Int;
    }

    private void CheckEnterSent()
    {
        if (_sendCheckAt == 0 || _d.Clock.NowMs < _sendCheckAt) return;
        _sendCheckAt = 0;
        if (!_sendCheckHadText || Health is null || Target is null) return;
        // D161: sent if the box shows only what was typed after this Enter, nothing of the message before it: empty, or
        // the start of the next message for a fast typist, who has usually begun it by the time of this look.
        string typed = Session.Typed;
        if (_sendNewlineAt >= typed.Length || typed[_sendNewlineAt] != '\n') return;   // the record has changed since
        string since = TextNorm.Comparable(typed[(_sendNewlineAt + 1)..]);
        if (Target.ReadWindow() is { CaretKnown: true } w && TextNorm.Comparable(w.Before) == since && TextNorm.Comparable(w.After).Trim().Length == 0)
        {
            Health.EnterSent(Target.FieldKey);
            // D161 (Teams, the user's PC: 201 "typed has a line break, the field a letter" mismatches in 3 days, up to 57
            // a minute): the message was sent and the box emptied, but the record kept the old text and every check
            // disagreed with the field. The record starts again from what the box shows.
            Session.Resync(w.Before);
        }
    }

    /// <summary>Called every ~25 ms (or as virtual time advances): pause trigger, AI results, queued writes.</summary>
    public void Tick()
    {
        if (Paused || Target is null) return;
        CheckEnterSent();
        if (_pendingLearn.Count > 0) SettleLearning();
        if (_ai is not null && _o.AiEnabled)
        {
            var ready = _ai.Poll(Session, out bool rerun);
            foreach (var w in ready) _gate.Enqueue(w);
            if (rerun || _ai.PauseDue(Session) || _ai.RetryDue(Session)) _ai.Start(Session, Target, _gate.IsDesynced);   // 4.4.a pause; D65 retry
            else if (_gate.Count == 0) _ai.TryRevisit(Session, Target, _gate.IsDesynced);       // D49: look back once paused
        }
        _gate.TryWrite(Target);
    }

    /// <summary>
    /// Types an accepted suggestion at the caret (7.4) as our own tagged input, and adds it to the typed buffer so the
    /// session stays in step with the field.
    /// </summary>
    public bool InsertAtCaret(string text)
    {
        if (Target is null || text.Length == 0 || Paused) return false;
        // Same gate as every write: never into a password field, excluded app or elevated window (8.3, 8.4, 10.8).
        if (!Target.ReadWindow().CaretKnown) return false;
        if (!Target.ApplyEdit(0, 0, text)) return false;
        Session.ApplyOwnEdit(Session.Length, Session.Length, text);
        _ownSpaceAt = text.EndsWith(' ') ? Session.Length - 1 : -1;   // D216: the space Tab typed after the word
        _ownSpaceGeneration = Session.Generation;
        // D216 (sandbox, Intercom's heavy page: Tab, then ". Enter Kind regards"): the page was still taking the
        // completion's letters when the next check read it, saw the field short of the record, started the record again
        // from the field, and a fix then placed while the letters were still landing put the user's next keys before the
        // completion. Nothing goes on until the field shows the completion (or the wait runs out, and the usual in-step
        // checks decide). The user's keys meanwhile reach the app in order; only the engine waits.
        string want = TextNorm.Normalise(text).TrimEnd();
        for (int waited = 0; waited < Learning.Tunables.SuggestShownWaitMs.Int; waited += 20)
        {
            var w = Target.ReadWindow();
            if (!w.CaretKnown || TextNorm.Normalise(w.Before).TrimEnd().EndsWith(want, StringComparison.Ordinal)) break;
            Thread.Sleep(20);
        }
        return true;
    }

    /// <summary>
    /// Undo the most recent correction (4.8). Global = the shortcut, from anywhere in the same field (4.8.b, D9); the app
    /// only uses this. Local = straight after it, nothing typed and the caret unmoved (4.8.a): the app no longer takes
    /// Ctrl+Z (D34), so local is only reached from tests.
    /// </summary>
    public UndoResult Undo(bool global)
    {
        var rec = _undo.Last;
        if (rec is null) return UndoResult.NothingToUndo;
        if (Target is null) return UndoResult.Failed;
        if (global)
        {
            // D9: only the field that holds the correction; never act on whatever else has focus.
            var probe = Target.ReadWindow();
            if (!probe.CaretKnown) return UndoResult.Failed;
            if (probe.TargetId != rec.TargetId) return UndoResult.OtherField;
        }

        UndoResult result;
        string typed = Session.Typed;
        int end = rec.Start + rec.Replacement.Length;
        if (rec.Generation == Session.Generation && end <= typed.Length && typed[rec.Start..end] == rec.Replacement)
        {
            _gate.Enqueue(new PendingWrite(Layer.Undo, Session.Generation, rec.Start, end, rec.Replacement, rec.Original, _d.Clock.NowMs, _d.Keys.LatestKeySeq));
            result = _gate.TryWrite(Target) ? UndoResult.Reverted : UndoResult.Failed;
        }
        else if (!global)
        {
            return UndoResult.TextChanged;
        }
        else
        {
            var win = Target.ReadWindow();
            if (!win.CaretKnown) return UndoResult.Failed;
            if (win.TargetId != rec.TargetId) return UndoResult.OtherField;
            if (UndoManager.Locate(rec, win.Before) is not { } at) return UndoResult.TextChanged;
            if (!Target.ApplyEdit(at.CaretDistance, at.DeleteCount, rec.Original)) return UndoResult.Failed;
            string before = TextNorm.Normalise(win.Before);
            string expected = before[..at.ReplacementStart] + rec.Original + before[(at.ReplacementStart + rec.Replacement.Length)..];
            if (!Target.Verify(expected, win.After)) { _d.Counters.Desync(); return UndoResult.Failed; }
            Session.Break(SessionBreakReason.Navigation);   // the typed buffer no longer lines up with the field
            result = UndoResult.Reverted;
        }

        if (result == UndoResult.Reverted)
        {
            foreach (var w in UndoManager.WordsToLearn(rec)) _d.AddPersonalWord(w);   // 4.8.c
            _d.Counters.Undo();
            Health?.Undone(Target.AppName);   // D81: a fix the user didn't want
            Mistakes?.Remember(rec.WordsBefore, rec.WordsAfter);   // D84: and never that change again
            LearntFromMistake?.Invoke("undone");
            _undo.Clear();
        }
        return result;
    }
}
