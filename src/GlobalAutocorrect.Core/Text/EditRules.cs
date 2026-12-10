using GlobalAutocorrect.Core.Instant;

namespace GlobalAutocorrect.Core.Text;

public enum RejectReason
{
    None,
    ProtectedTokenChanged,
    TooManyChanges,
    TouchesProtectedToken,
    PersonalDictionary,
    CrossesLine,
    TooDissimilar,
    NotAValidWord,
    ReplacesValidWithInvalid,
    NotAFunctionWord,
    StyleCapitalisation,
    SplitsAValidWord,
    AddsQuestionMark,   // D129
    DoublesPunctuation,   // D136
    SpellingVariant,    // D133
    AfterNumber,        // D133
    RepeatsAWord,       // D148
    NewAllCaps,         // D194
    LineEndMark,        // D196
    CapitalisationChangesMore,   // D197
    DropsSymbol,        // D209
    NextToRefused,      // D210
}

public sealed record EditVerdict(TextEdit Edit, bool Accepted, RejectReason Reason);

public sealed record RuleResult(IReadOnlyList<EditVerdict> Verdicts, RejectReason WholeRejection)
{
    public IReadOnlyList<TextEdit> Accepted => WholeRejection == RejectReason.None
        ? Verdicts.Where(v => v.Accepted).Select(v => v.Edit).ToArray()
        : [];
}

/// <summary>
/// The "no rewrite" rule (4.5): keeps edits that fix mistakes and drops anything that changes the user's wording.
/// </summary>
public sealed class EditRules(EditRuleSettings settings, ISpellChecker speller, Func<string, bool> isPersonalWord)
{
    private readonly HashSet<string>? _customFunctionWords = ReferenceEquals(settings.FunctionWords, EditRuleSettings.DefaultFunctionWords)
        ? null : new(settings.FunctionWords, StringComparer.OrdinalIgnoreCase);

    /// <summary>4.5.b: a small word the AI may add or drop. D175: the brain's "Words.Function" unless the settings name their own.</summary>
    private bool IsFunctionWord(string w) => _customFunctionWords?.Contains(w) ?? Learning.WordLists.Function.Contains(w);

    public EditRuleSettings Settings => settings;

    /// <summary>How UIA shows an embedded object in a field's text (a mention chip, an image, a link).</summary>
    public const char ObjectChar = '￼';

    /// <summary>D37: corpus counts of a word pair and of a word, so a real word is split only when the pair is far more
    /// common ("anew" → "a new"), never otherwise ("inorganic" → "in organic"). Null: real words are never split.</summary>
    public Func<string, string, long>? PairCount { get; init; }
    public Func<string, long>? WordCount { get; init; }

    private bool SplitIsClearlyMeant(TextEdit e) =>
        PairCount is not null && WordCount is not null && e.OriginalWords.Count == 1 && e.NewWords.Count == 2
        && PairCount(e.NewWords[0], e.NewWords[1]) >= 3 * Math.Max(1, WordCount(e.OriginalWords[0]));

    public RuleResult Filter(string original, string cleaned, IReadOnlyList<TextEdit> edits)
    {
        var origTokens = Tokeniser.Tokenise(original);

        // D175: the rule as 4.5.d wrote it, from the brain (off since D173).
        if (Learning.Tunables.RuleWholeRejectOnProtected.On && !ProtectedMultiset(origTokens).SequenceEqual(ProtectedMultiset(Tokeniser.Tokenise(cleaned))))
            return Reject(edits, RejectReason.ProtectedTokenChanged);
        // 4.5.d: numbers, URLs and emails are never changed. D173 (user report, "that would be apprectea d.77", never
        // fixed): the model dropped the stray "77", and one changed number threw away every fix in the paragraph. Each edit
        // that touches or adds one is refused on its own instead (Judge), and the rest of the correction stands (user's call).

        // D19: a word "changes" when its spelling does; case, apostrophe, punctuation and spacing fixes don't count.
        int words = origTokens.Count(t => t.IsWord);
        // D36: fixing a word that isn't a word isn't a change of wording, so a badly garbled paragraph can still be fixed.
        int changed = edits.Where(e => e.Kind is EditKind.Substitution or EditKind.Insertion or EditKind.Deletion)
                           .Where(e => !(settings.LenientWithNonWords && e.Kind == EditKind.Substitution && AllNonWords(e.OriginalWords)))
                           .Sum(e => Math.Max(e.OriginalWords.Count, e.NewWords.Count));
        // D110, user report (Intercom: "Thakms," alone on the last line, never fixed): on a line of one word, fixing it is not a rewrite.
        // A one-word line was always "more than half changed", so a capitalised sign-off ("Thakms,", "Regadrs,") could not
        // be fixed at all (a lower-case non-word was let through by D36). The single word still faces every other rule.
        // D192, user report (Intercom: "Best Wihes," never fixed): a two-word line had the same problem, one word fixed being
        // half of it, over the brain's 0.4. On a line of up to Rules.OneChangeLineWords words, one changed word is allowed.
        bool shortLine = Learning.Tunables.RuleOneWordLine.On && words <= Math.Max(1, Learning.Tunables.RuleOneChangeLineWords.Int);
        if (shortLine ? changed > 1 : changed > settings.MaxChangedWordRatio * words)
            return Reject(edits, RejectReason.TooManyChanges);

        var verdicts = edits.Select(e => Judge(original, origTokens, e, edits)).ToArray();
        // D210 (the real model on generated messages: "gret \"great\" to" answered as "great \"great to" was split into
        // deleting `gret "`, inserting "great", and a space before the closing quote; the first two were refused, the space
        // went in alone: `"great "`). An edit within a character of a refused one is part of the same change and is
        // refused with it: a fix can become a miss this way, never the other way round.
        if (Learning.Tunables.RuleRefuseNextToRefused.On)
        {
            bool changedAny = true;
            while (changedAny)
            {
                changedAny = false;
                for (int i = 0; i < verdicts.Length; i++)
                {
                    if (!verdicts[i].Accepted) continue;
                    var e = verdicts[i].Edit;
                    // D213: a refused change of case alone ("Of" → "of" on a Title Case line) leaves nothing half-done next to it.
                    if (verdicts.Any(v => !v.Accepted && v.Reason != RejectReason.StyleCapitalisation && v.Edit.Start <= e.End + 1 && e.Start <= v.Edit.End + 1))
                    {
                        verdicts[i] = new EditVerdict(e, false, RejectReason.NextToRefused);
                        changedAny = true;
                    }
                }
            }
        }
        return new RuleResult(verdicts, RejectReason.None);
    }

    private static string Trim(string w) => w.Trim('.', ',', ';', ':', '!', '?', '"', '(', ')', '\'');

    private static int ToneMarks(string s) => s.Count(c => c is '?' or '!');

    /// <summary>D148: the word before the edit, its words, and the word after: a pair the same, which the typed words didn't have.</summary>
    private static bool MakesRepeat(IReadOnlyList<Token> origTokens, TextEdit e)
    {
        string? before = null, after = null;
        foreach (var t in origTokens)
        {
            if (!t.IsWord) continue;
            if (t.End <= Math.Min(e.Start, e.SpanStart)) before = t.Text;
            else if (t.Start >= Math.Max(e.End, e.SpanEnd)) { after = t.Text; break; }
        }
        static bool HasPair(IEnumerable<string?> words)
        {
            string? last = null;
            foreach (var w in words)
            {
                if (w is null) continue;
                string t = Trim(w);
                if (t.Length > 0 && last is not null && string.Equals(t, last, StringComparison.OrdinalIgnoreCase)) return true;
                last = t;
            }
            return false;
        }
        return HasPair([before, .. e.NewWords, after]) && !HasPair([before, .. e.OriginalWords, after]);
    }

    /// <summary>D196: the edit removes or replaces a "," ";" or ":" that ends its line, or adds something after one.</summary>
    private static bool TouchesLineEndMark(string original, TextEdit e)
    {
        static bool IsMark(char c) => c is ',' or ';' or ':';
        bool LineEndsAt(int i)
        {
            while (i < original.Length && original[i] is ' ' or '\t') i++;
            return i == original.Length || original[i] is '\n' or '\r';
        }
        if (e.End > e.Start && IsMark(original[e.End - 1]) && LineEndsAt(e.End))
            return e.Replacement.Length == 0 || e.Replacement[^1] != original[e.End - 1];
        // inserted (or replacing nothing but spaces) right after a line-ending mark: "again," → "again,."
        return e.Start > 0 && IsMark(original[e.Start - 1]) && LineEndsAt(e.Start) && e.Replacement.Trim().Length > 0;
    }

    /// <summary>D197: every character typed is still there, in order, case aside: a capital fix may add a mark, not take one.</summary>
    private static bool KeepsEveryCharacter(string typed, string replacement)
    {
        int j = 0;
        foreach (char c in replacement)
            if (j < typed.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(typed[j])) j++;
        return j == typed.Length;
    }

    /// <summary>D197: the edit covers a list bullet ("- ", "* ", "• " starting a line) and its replacement drops it.</summary>
    private static bool RemovesBullet(string original, TextEdit e)
    {
        // D209 (the real model on generated lists: "⇥- order" became "⇥Order"): after spaces or Tabs too, and numbered and
        // lettered markers ("1.", "2)", "a)", "(i)"), not only "- ", "* " and "• " at the very start of a line.
        int lineStart = e.Start == 0 ? 0 : original.LastIndexOf('\n', e.Start - 1) + 1;
        var m = ListMarker.Match(original, lineStart);
        if (!m.Success || m.Index != lineStart) return false;
        var mark = m.Groups["mark"];
        if (e.End <= mark.Index || e.Start >= mark.Index + mark.Length) return false;   // the edit doesn't touch the marker
        return !e.Replacement.Contains(mark.Value, StringComparison.Ordinal);
    }

    private static readonly System.Text.RegularExpressions.Regex ListMarker = new(
        @"\G[ \t]*(?<mark>[-*•]|\d{1,3}[.)]|[a-zA-Z][.)]|\((?:[ivxlc]+|\d{1,3}|[a-z])\))[ \t]", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// D213: the edit leaves fewer accented letters than the user typed ("café" → "cafe", "jalapeño" → "jalapeno"; the real
    /// model also took the letter itself: "naïve" → "nave", a word Hunspell knows).
    /// </summary>
    private static bool DropsAccent(TextEdit e)
    {
        static int Accents(IEnumerable<string> words) => words.Sum(w => w.Count(c => char.IsLetter(c) && c > 'z'));
        return Accents(e.NewWords) < Accents(e.OriginalWords);
    }

    /// <summary>D211: the edit's text has a word in capitals (two letters or more) and its replacement has none.</summary>
    private static bool LosesCapitals(TextEdit e)
    {
        static bool AllCaps(string w) { var l = w.Where(char.IsLetter).ToArray(); return l.Length >= 2 && l.All(char.IsUpper); }
        return e.OriginalWords.Any(AllCaps) && !e.NewWords.Any(AllCaps);
    }

    /// <summary>
    /// D209 (the real model on generated messages: "&amp;", emoji, "[draft]" and quote marks the user typed were deleted as
    /// if they were slips): a symbol the user typed stays. Each one in the edit's text must still be in its replacement.
    /// </summary>
    private static bool DropsSymbol(string original, TextEdit e)
    {
        static bool Kept(char c) => c is '\t' or '&' or '#' or '@' or '%' or '[' or ']' or '(' or ')' or '{' or '}' or '"' or '“' or '”'   // D213: a Tab too (a table row's columns became spaces)
            or '*' or '/' or '\\' or '|' or '~' or '^' or '=' or '+' or '<' or '>' or '£' or '$' or '€'
            || char.IsSurrogate(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.OtherSymbol;
        string was = original[e.Start..e.End];
        if (!was.Any(Kept)) return false;
        var left = e.Replacement.Where(Kept).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        foreach (var g in was.Where(Kept).GroupBy(c => c))
            if (left.GetValueOrDefault(g.Key) < g.Count()) return true;
        return false;
    }

    private EditVerdict Judge(string original, IReadOnlyList<Token> origTokens, TextEdit e, IReadOnlyList<TextEdit> all)
    {
        RejectReason Why()
        {
            if (original.AsSpan(e.Start, e.End - e.Start).ContainsAny('\r', '\n') || e.Replacement.ContainsAny('\r', '\n'))
                return RejectReason.CrossesLine;   // D8
            // D129: never a "?" or "!" the user didn't type.
            if (!settings.AddQuestionMarks && ToneMarks(e.Replacement) > ToneMarks(original[e.Start..e.End])) return RejectReason.AddsQuestionMark;
            // D136 (stress run, a model that repeats a word: "Georgia, Georgia," arrived as the word and a lone ","): a mark
            // inserted right beside the same mark the user typed is never a fix, it makes ",,".
            if (Learning.Tunables.RuleNoDoubledPunctuation.On && e.Start == e.End && e.Replacement.Length > 0 && e.Replacement.All(c => char.IsPunctuation(c))
                && ((e.Start > 0 && original[e.Start - 1] == e.Replacement[0]) || (e.Start < original.Length && original[e.Start] == e.Replacement[^1])))
                return RejectReason.DoublesPunctuation;
            // D196 (generated emails, D195: "Thanks again," became "Thanks again"): a "," ";" or ":" ending a line is the
            // writer's: a greeting, a sign-off, a list's lead-in, or a sentence they're about to carry on. Asked about that
            // line alone, the model ends it with a full stop. Never removed, replaced or followed by another mark.
            if (Learning.Tunables.RuleKeepLineEndMark.On && TouchesLineEndMark(original, e)) return RejectReason.LineEndMark;
            // D197 (generated lists, D195: "- print the agenda" became "Print the agenda"): a capital fix changes the case of
            // letters, and loses nothing; the word diff can fold a dropped "- " into one, and the bullet went with it.
            if (Learning.Tunables.RuleCapitalisationOnlyCase.On && e.Kind == EditKind.Capitalisation
                && !KeepsEveryCharacter(original[e.Start..e.End], e.Replacement))   // a mark added before it is fine ("afternoon. Something")
                return RejectReason.CapitalisationChangesMore;
            // D197: nor by any other fix ("- cloeltc" -> "Collect"): a list's bullet at the start of a line stays.
            if (Learning.Tunables.RuleCapitalisationOnlyCase.On && RemovesBullet(original, e)) return RejectReason.CapitalisationChangesMore;
            if (Learning.Tunables.RuleKeepSymbols.On && DropsSymbol(original, e)) return RejectReason.DropsSymbol;   // D209
            // D213 (the torture set: "café" became "cafe", "naïve" "naive" and "nave"): an accent the user typed is never taken away.
            if (Learning.Tunables.RuleKeepAccents.On && DropsAccent(e))
                return RejectReason.DropsSymbol;
            // D211 (the real model on generated messages: "TODO:" became "to do"): a word the user typed in capitals (an
            // acronym: ASAP, FYI, URGENT, TODO) stays in capitals. A typo in one may still be fixed into capitals
            // ("UGRENT" → "URGENT"), and D96's held Shift at a sentence start ("IT shouldn't") is judged below as before.
            if (Learning.Tunables.RuleKeepAllCaps.On && e.Kind != EditKind.Capitalisation && LosesCapitals(e)) return RejectReason.DropsSymbol;
            // D93: an embedded object (U+FFFC: Intercom's @mention, an image, a link) is not stray punctuation. The model
            // dropped it as one, and the write deleted the user's tag (user report, twice).
            // Right next to one counts too: deleting the space after it joins the tag to the next word.
            int from = Math.Max(0, Math.Min(e.Start, e.SpanStart) - 1), to = Math.Min(original.Length, Math.Max(e.End, e.SpanEnd) + 1);
            if (original.AsSpan(from, to - from).Contains(ObjectChar) || e.Replacement.Contains(ObjectChar))
                return RejectReason.TouchesProtectedToken;
            Token? previousWord = null;
            foreach (var t in origTokens)
            {
                if (t.IsWord && t.End <= e.SpanStart) previousWord = t;
                if (!t.IsWord || t.End <= e.SpanStart || t.Start >= e.SpanEnd) continue;
                // D133: a short word right after a number is a unit or short form ("10 mins", "5 hrs", "2 pcs"), not a typo.
                if (Learning.Tunables.RuleUnitAfterNumber.On && previousWord is { } p && (p.Flags & TokenFlags.Number) != 0 && t.Text.Count(char.IsLetter) <= 5 && t.Start >= e.SpanStart && IsKnown(t.Text))   // a typo after a number ("9 Mya") is still fixed
                    return RejectReason.AfterNumber;
                previousWord = t;
                // Run-together words like "nextFriday" look code-like; re-spacing them changes no characters, so it's allowed.
                // Numbers, URLs and emails are never touched, not even their spacing (4.5.d).
                bool hardProtected = (t.Flags & (TokenFlags.Number | TokenFlags.Url | TokenFlags.Email | TokenFlags.Mention)) != 0;   // D90
                if (hardProtected || (t.IsProtected && e.Kind != EditKind.Spacing)) return RejectReason.TouchesProtectedToken;
                if (isPersonalWord(t.Text)) return RejectReason.PersonalDictionary;
                if (Learning.WordLists.NeverChange.Contains(Trim(t.Text))) return RejectReason.PersonalDictionary;   // D175: the brain's never-change words
                if (Feedback.PersonalRules.Active.Keeps(Trim(t.Text))) return RejectReason.PersonalDictionary;   // D236: the user's own
            }
            // D173: nothing above touched a number, URL, email or mention, so one in the replacement is new ("3pm" → "4pm"
            // arrives as a deletion and an insertion, "at" → "at 7" as an insertion).
            if (ProtectedMultiset(Tokeniser.Tokenise(e.Replacement)).Any()) return RejectReason.TouchesProtectedToken;
            // D133: a correctly spelled word is never swapped for its other spelling ("adaptor" → "adapter", "colour" → "color").
            if (Learning.Tunables.RuleNoSpellingVariant.On && e.OriginalWords.Count == e.NewWords.Count
                && e.OriginalWords.Zip(e.NewWords).Any(p => EverydayWords.SpellingVariant(Trim(p.First), Trim(p.Second), IsKnown(Trim(p.First)))))   // either way, known to the dictionary or not ("adaptor" isn't)
                return RejectReason.SpellingVariant;
            // D148 (stress run, a model that repeats a word: "by th" → "by by the"): an edit never makes the same word twice
            // in a row where the user hadn't typed it twice.
            if (Learning.Tunables.RuleNoRepeatedWord.On && MakesRepeat(origTokens, e)) return RejectReason.RepeatsAWord;
            // D194 (stress run, "MMMum," arrived as "MUM,"): an edit never makes an all-capitals word out of one the user
            // didn't type in capitals. A capital nobody typed is a stupid mistake. Real caps words (IT, NASA) typed as such stay.
            if (Learning.Tunables.RuleNoNewAllCaps.On && e.OriginalWords.Count == e.NewWords.Count
                && e.OriginalWords.Zip(e.NewWords).Any(p => IsAllCaps(p.Second) && !IsAllCaps(p.First)))
                return RejectReason.NewAllCaps;
            switch (e.Kind)
            {
                // D37: a space never splits a real word: "inorganic" → "in organic" keeps every letter but changes the
                // meaning (user report). Splitting a run-together non-word ("onyour") is still a fix.
                case EditKind.Spacing when Learning.Tunables.RuleNoSplitOfValidWord.On && e.NewWords.Count > e.OriginalWords.Count && e.OriginalWords.All(IsKnown) && !SplitIsClearlyMeant(e):
                    return RejectReason.SplitsAValidWord;
                case EditKind.Spacing or EditKind.Punctuation or EditKind.Apostrophe:
                    return RejectReason.None;   // 4.5.a
                case EditKind.Capitalisation:
                    return CapitalisationOk(original, e, all) ? RejectReason.None : RejectReason.StyleCapitalisation;
                case EditKind.Insertion or EditKind.Deletion:
                    var w = e.Kind == EditKind.Insertion ? e.NewWords : e.OriginalWords;
                    return w.All(IsFunctionWord) ? RejectReason.None : RejectReason.NotAFunctionWord;   // 4.5.b
                case EditKind.Substitution:
                    return JudgeSubstitution(e);
                default:
                    return RejectReason.TooDissimilar;   // 4.5.c
            }
        }

        var reason = Why();
        return new EditVerdict(e, reason == RejectReason.None, reason);
    }

    private static bool IsAllCaps(string w)
    {
        var letters = w.Where(char.IsLetter).ToList();
        return letters.Count >= 2 && letters.All(char.IsUpper);
    }

    /// <summary>
    /// A capital is a fix at a sentence start, or where the lower-case form isn't a word on its own ("london", "monday",
    /// "i"). Capitalising an ordinary word mid-sentence ("senior analyst" → "Senior Analyst") is style, not a mistake (4.4.d).
    /// </summary>
    private bool CapitalisationOk(string original, TextEdit e, IReadOnlyList<TextEdit> all)
    {
        string before = original[..e.SpanStart].TrimEnd();
        bool sentenceStart = before.Length == 0 || before[^1] is '.' or '!' or '?' or '\n'
                             || EndsSentenceJustBefore(original, e, all);
        foreach (var (a, b) in e.OriginalWords.Zip(e.NewWords))
        {
            if (a == b) continue;
            bool onlyFirstLetter = a[1..] == b[1..];
            // Sentence start: "the" → "The".
            if (sentenceStart && onlyFirstLetter && char.IsLower(a[0]) && char.IsUpper(b[0])) continue;
            // D96: Shift held a key too long at a sentence start: "IT shouldn't" → "It shouldn't" (user report). "IT" is a
            // word (information technology), so the model, which has the context, decides; only at a sentence start.
            if (sentenceStart && Capitals.HeldShift(a) == b) continue;
            // A stray capital mid-sentence: "On" → "on". D213: not on a line in Title Case, where every capital is meant.
            if (!sentenceStart && onlyFirstLetter && char.IsUpper(a[0]) && char.IsLower(b[0]) && speller.IsValid(b) && !InTitleCaseLine(original, e.SpanStart)) continue;
            // What was typed isn't a word as written: proper nouns and "i" ("london" → "London", "i" → "I"). The
            // dictionary lists "i" as a letter, so the pronoun and its contractions are named here.
            if (!speller.IsValid(a) || a is "i" || a.StartsWith("i'", StringComparison.Ordinal)) continue;
            return false;
        }
        return true;
    }

    /// <summary>
    /// D213 (the torture set: "Minutes Of The Board Meeting" became "Minutes of the Board Meeting"): the line holding
    /// <paramref name="at"/> is written in Title Case, a heading or subject line: three words or more, and most of them
    /// (Rules.TitleCaseShare) start with a capital.
    /// </summary>
    private static bool InTitleCaseLine(string original, int at)
    {
        if (!Learning.Tunables.RuleKeepTitleCase.On) return false;
        at = Math.Clamp(at, 0, original.Length);
        int s = at > 0 ? original.LastIndexOf('\n', at - 1) + 1 : 0, e = original.IndexOf('\n', at);
        var words = Tokeniser.Tokenise(original[s..(e < 0 ? original.Length : e)]).Where(t => t.IsWord && char.IsLetter(t.Text[0])).ToList();
        return words.Count >= 3 && words.Count(t => char.IsUpper(t.Text[0])) >= Learning.Tunables.RuleTitleCaseShare.Value * words.Count;
    }

    /// <summary>
    /// D31: the same reply ends a sentence right before this word ("afternoon something" → "afternoon? Something"), so the
    /// capital is a sentence start even though the user's text has no full stop there yet.
    /// </summary>
    private static bool EndsSentenceJustBefore(string original, TextEdit e, IReadOnlyList<TextEdit> all) =>
        e.Replacement.TakeWhile(c => !char.IsLetter(c)).Any(c => c is '.' or '!' or '?')   // "? S" in one edit
        || all.Any(p => !ReferenceEquals(p, e) && p.End <= e.SpanStart && string.IsNullOrWhiteSpace(original[p.End..e.SpanStart])
                     && p.Replacement.TrimEnd() is { Length: > 0 } r && r[^1] is '.' or '!' or '?');

    /// <summary>
    /// D31: a fix and a dropped function word next to it can be aligned as one edit ("si" → "is the"). Judge the fix on
    /// its own and allow the function word as 4.5.b would.
    /// </summary>
    private RejectReason JudgeSubstitution(TextEdit e)
    {
        if (settings.LenientWithNonWords && AllNonWords(e.OriginalWords) && NonWordFixOk(e)) return RejectReason.None;   // D36
        var reason = JudgeSubstitutionAlone(e);
        int extra = e.NewWords.Count - e.OriginalWords.Count;
        // D133 (real-use run: "att end training" → "at the end of training"): a fix that brings two or more words of its
        // own, around a real word, rewrites the sentence. One added small word stays allowed ("si" → "is the").
        if (extra >= 2) return RejectReason.TooDissimilar;
        if (reason == RejectReason.None || extra <= 0) return reason;
        // Only when the fix itself is tight: "stationfor" → "station at" must not pass as "stationfor" → "station" (D26).
        if (string.Concat(e.OriginalWords.Select(Similarity.Key)).Length > string.Concat(e.NewWords.Take(e.OriginalWords.Count).Select(Similarity.Key)).Length + 1
            && string.Concat(e.OriginalWords.Select(Similarity.Key)).Length > string.Concat(e.NewWords.Skip(extra).Select(Similarity.Key)).Length + 1)
            return reason;
        // The rest must be a real spelling fix. Same letters in another case ("Spare room" → "The spare room") is an
        // added article plus a lost capital, which the capitalisation rule judges, not a typo (found on the tuning set).
        bool IsFix(IEnumerable<string> words) => !string.Equals(string.Join(' ', e.OriginalWords), string.Join(' ', words), StringComparison.OrdinalIgnoreCase);
        var tail = e.NewWords.Skip(e.OriginalWords.Count).ToArray();
        if (tail.All(IsFunctionWord) && IsFix(e.NewWords.Take(e.OriginalWords.Count)) && JudgeSubstitutionAlone(e with { NewWords = e.NewWords.Take(e.OriginalWords.Count).ToArray() }) == RejectReason.None)
            return RejectReason.None;
        var head = e.NewWords.Take(extra).ToArray();
        if (head.All(IsFunctionWord) && IsFix(e.NewWords.Skip(extra)) && JudgeSubstitutionAlone(e with { NewWords = e.NewWords.Skip(extra).ToArray() }) == RejectReason.None)
            return RejectReason.None;
        return reason;
    }

    /// <summary>
    /// D36: not a word as typed. Lower-case words the dictionary doesn't know, and stray single letters other than "a"
    /// and "I". Capitalised unknown words are treated as names and keep the strict rules.
    /// </summary>
    private bool IsNonWord(string w)
    {
        if (w.Length == 0 || !w.Any(char.IsLetter) || w.Any(char.IsDigit)) return false;
        if (w.Length == 1) return w is not ("a" or "A" or "i" or "I");
        return !char.IsUpper(w[0]) && !IsKnown(w);
    }

    private bool AllNonWords(IReadOnlyList<string> words) => words.Count > 0 && words.All(IsNonWord);

    /// <summary>
    /// D36: a fix of a non-word. The result must be real words. Small words added at either end are allowed
    /// ("gorecastsays" → "the forecast says"); what remains must be close in letters: 0.5 apart, or up to
    /// <see cref="EditRuleSettings.MaxNonWordDistance"/> when the first letter is kept ("ovwared" → "over"). A split must
    /// still be nearly exact, so a word swap can't hide in it ("stationfor" → "station at", D26). A stray letter may become
    /// a small word that contains it ("t" → "the").
    /// </summary>
    private bool NonWordFixOk(TextEdit e)
    {
        if (!e.NewWords.All(w => IsKnown(w) || char.IsUpper(w[0]))) return false;
        string a = string.Concat(e.OriginalWords.Select(Similarity.Key));
        if (a.Length == 1)
            return e.NewWords.Count == 1 && IsFunctionWord(e.NewWords[0]) && Similarity.Key(e.NewWords[0]).Contains(a[0]);
        var nw = e.NewWords;
        // D48: a run-together non-word split with a small word dropped inside it ("aboutkitchen" → "about the kitchen",
        // "surelast" → "sure the last"): the other words' letters must match what was typed almost exactly.
        if (nw.Count >= 2 && nw.Any(IsFunctionWord))
        {
            string content = string.Concat(nw.Where(w => !IsFunctionWord(w)).Select(Similarity.Key));
            if (content.Length >= 3 && Similarity.DamerauLevenshtein(a, content) <= 1) return true;
        }
        for (int head = 0; head < nw.Count; head++)
        {
            if (head > 0 && !IsFunctionWord(nw[head - 1])) break;
            for (int tail = 0; head + tail < nw.Count; tail++)
            {
                if (tail > 0 && !IsFunctionWord(nw[nw.Count - tail])) break;
                var rest = nw.Skip(head).Take(nw.Count - head - tail).ToArray();
                string b = string.Concat(rest.Select(Similarity.Key));
                if (b.Length == 0) continue;
                // A dropped small word may only explain added letters, never missing ones: "stationfor" → "station" + "at"
                // would hide "for" becoming "at".
                if (head + tail > 0 && a.Length > b.Length + 1) continue;
                int d = Similarity.DamerauLevenshtein(a, b);
                double norm = Similarity.NormDist(a, b);
                // The first letter kept, or an extra or swapped first key ("tpargaea" → "paragraphs": the p comes second).
                bool start = a[0] == b[0] || (a.Length > 1 && a[1] == b[0]);
                // D173 (user report, "apprectea d." → "appreciated." refused): pieces that are none of them words, joined
                // into one word. D26 guards splits, where a word swap can hide ("stationfor" → "station at"); a join of
                // non-words has no wording of the user's to swap, so it takes the ordinary closeness bar, first letter kept.
                bool joinOfNonWords = Learning.Tunables.RuleJoinNonWords.On && rest.Length == 1 && e.OriginalWords.Count > 1 && head + tail == 0
                                      && norm <= settings.MaxNormalisedDistance && a[0] == b[0];
                if (rest.Length != e.OriginalWords.Count && d > 1 && !joinOfNonWords && Instant.TypoChannel.TwoSlipLikelihood(a, b) < Instant.TypoChannel.TwoLikelySlips) continue;
                if (norm <= settings.MaxNormalisedDistance || (norm <= settings.MaxNonWordDistance && start)) return true;
            }
        }
        return false;
    }

    private RejectReason JudgeSubstitutionAlone(TextEdit e)
    {
        string a = string.Concat(e.OriginalWords.Select(Similarity.Key));
        string b = string.Concat(e.NewWords.Select(Similarity.Key));
        // D27: one likely keyboard slip (neighbouring key, doubled key, swap) is a typo however short the word is:
        // "q" → "a" is distance 1.0 normalised but the most typical slip there is.
        int distance = Similarity.DamerauLevenshtein(a, b);
        bool oneLikelySlip = settings.AcceptLikelyKeyboardSlips
                             && e.OriginalWords.Count == e.NewWords.Count && distance == 1
                             && Instant.TypoChannel.Likelihood(a, b) >= Instant.TypoChannel.ExtraNeighbour;
        // D30: two likely slips ("by" → "but", "to" → "got", "hteoosition" → "the position") are a typo too, but not two
        // random edits: at most one of them may be an unusual slip.
        bool twoLikelySlips = settings.AcceptLikelyKeyboardSlips && distance == 2
                              && Instant.TypoChannel.TwoSlipLikelihood(a, b) >= Instant.TypoChannel.TwoLikelySlips;
        // D190 (user report, LinkedIn: "I sent you en email" left as typed): in a two-letter word one letter is half of it,
        // past the closeness bar (three letters and up are under it), so a slip there was refused unless the keys were
        // neighbours. It is a typo when the word the model gives back is a function word ("an", "is", "it") and the typed
        // one is neither a function word nor common English. Lower case only: a capitalised one may be a name ("Ed", "Al").
        // Exactly two letters: a one-letter word keeps D27's neighbouring-key test ("q" → "a" yes, "q" → "I" no).
        bool shortFunctionSlip = Learning.Tunables.RuleShortFunctionWordSlip.On && distance == 1 && a.Length == 2
                                 && e.OriginalWords.Count == 1 && e.NewWords.Count == 1 && !char.IsUpper(e.OriginalWords[0][0])
                                 // D248 (stress runs: "reschedule uy appointment" left as typed): or a common English word
                                 // ("my", "me", "we"), when what was typed is no word at all.
                                 && (Learning.WordLists.Function.Contains(e.NewWords[0])
                                     || (Learning.Tunables.RuleShortCommonWordSlip.On && Learning.WordLists.English.Contains(e.NewWords[0]) && !IsKnown(e.OriginalWords[0])))
                                 && !Learning.WordLists.Function.Contains(e.OriginalWords[0]) && !Learning.WordLists.English.Contains(e.OriginalWords[0]);
        bool likelySlips = oneLikelySlip || twoLikelySlips || shortFunctionSlip;
        if (!likelySlips && Similarity.NormDist(a, b) > settings.MaxNormalisedDistance) return RejectReason.TooDissimilar;
        // When words are split or merged, the letters must be almost the same; otherwise a long run-together word
        // dilutes the distance and hides a word swap ("stationfor" → "station at").
        if (e.OriginalWords.Count != e.NewWords.Count && distance > 1 && !twoLikelySlips) return RejectReason.TooDissimilar;

        // D16: never trade a correctly spelt word for one that isn't valid en_GB-ise (blocks Americanisation, 3.4).
        bool origValid = e.OriginalWords.All(IsKnown);
        foreach (var w in e.NewWords)
        {
            if (IsKnown(w)) continue;
            if (origValid) return RejectReason.ReplacesValidWithInvalid;
            if (!char.IsUpper(w[0])) return RejectReason.NotAValidWord;   // unknown capitalised words may be names
        }
        return RejectReason.None;
    }

    // D31: a possessive or "is" contraction of a known word ("heating's") is known too; the dictionary lists few of them.
    private bool IsKnown(string w) =>
        speller.IsValid(w) || isPersonalWord(w) || EverydayWords.Contains(w) || (w.Length > 2 && w.EndsWith("'s", StringComparison.OrdinalIgnoreCase) && speller.IsValid(w[..^2]));

    private static IEnumerable<string> ProtectedMultiset(IEnumerable<Token> tokens) =>
        tokens.Where(t => t.IsWord && (t.Flags & (TokenFlags.Number | TokenFlags.Url | TokenFlags.Email | TokenFlags.Mention)) != 0)
              .Select(t => t.Text).Order(StringComparer.Ordinal);

    private static RuleResult Reject(IReadOnlyList<TextEdit> edits, RejectReason why) =>
        new(edits.Select(e => new EditVerdict(e, false, why)).ToArray(), why);
}
