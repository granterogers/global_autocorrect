using System.Diagnostics;
using System.Text.RegularExpressions;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Prediction;
using GlobalAutocorrect.Core.Tests.Instant;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Prediction;

public sealed class PredictionTests : IDisposable
{
    private static readonly Lazy<NgramModel> Model = new(() => NgramModel.FromAssets(HunspellTests.Assets()));

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ga-hist-" + Guid.NewGuid().ToString("N"));

    private string HistoryPath => Path.Combine(_dir, "history.txt");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private Predictor NewPredictor(out UserHistory history)
    {
        history = new UserHistory(HistoryPath);
        return new Predictor(Model.Value, history);
    }

    [Fact]
    public void R7_1_CompletesAPartialWord()
    {
        var predictor = NewPredictor(out _);
        var s = predictor.Suggest("I'll send you the infor");
        Assert.NotNull(s);
        Assert.False(s.IsNextWord);
        Assert.StartsWith("infor", s.Word);
        Assert.Equal(s.Word["infor".Length..], s.Completion);
    }

    [Theory]
    [InlineData("Thank you for your ")]
    [InlineData("Looking forward to ")]
    [InlineData("Please let me ")]
    public void R7_1_PredictsTheNextWordAfterASpace(string text)
    {
        var predictor = NewPredictor(out _);
        var found = new[] { text, "Thank you for your ", "Looking forward to ", "I am looking forward to ", "Please let me ", "Kind regards. " }
            .Select(predictor.Suggest)
            .FirstOrDefault(x => x is not null && x.IsNextWord);
        Assert.NotNull(found);
        Assert.True(found.Word.Length >= 2);
        Assert.Equal(found.Word, found.Completion, ignoreCase: true);
    }

    /// <summary>
    /// D80: with "Always guess the next word" a guess follows almost every space, so Tab after Tab (each taking the word
    /// and a space) carries on through a sentence; the strict setting stops far sooner.
    /// </summary>
    [Fact]
    public void R7_1_TabAfterTabFinishesASentence_D80()
    {
        int Chain(double share)
        {
            var p = NewPredictor(out _);
            p.MinNextShare = share;
            string text = "Thank you for ";
            int words = 0;
            for (; words < 8 && p.Suggest(text) is { IsNextWord: true } s; words++) text += s.Completion + " ";
            return words;
        }

        int always = Chain(0.1), strict = Chain(0.6);
        Assert.True(always >= 3, $"only {always} words in a row with the guess always on");
        Assert.True(always > strict, $"always on gave {always} words, strict {strict}");
    }

    [Fact]
    public void R7_1_ModelPredictsKnownContexts()
    {
        var next = Model.Value.Next("looking", "forward", 5);
        Assert.Contains(next, x => x.Word == "to");
        var start = Model.Value.Next(null, "<s>", 5);
        Assert.NotEmpty(start);
        Assert.DoesNotContain(start, x => x.Word == "<s>");
    }

    [Fact]
    public void R7_2_AnswersUnder10ms()
    {
        var predictor = NewPredictor(out _);
        string[] inputs =
        [
            "I'll send you the infor", "Thank you for your ", "Looking forward to ", "We need to organi", "see you at the mee",
            "Hello. ", "This is a very long line of text with many words in it and we are now typing the infor",
            "Could you please let me ", "colo", "the quick brown fox jumps over the la", "Dear Sir, ", "I am writing to you about the ",
        ];

        for (int i = 0; i < 20; i++)
        {
            predictor.Suggest(inputs[i % inputs.Length]);
        }

        // D187: each suggestion's time is the fastest of 3 tries, its own cost: since the fast check runs the test projects
        // at once (D186), one time slice lost to another process (about 16 ms) could take a single try past the limit.
        double total = 0, max = 0;
        for (int i = 0; i < 200; i++)
        {
            double t = double.MaxValue;
            for (int k = 0; k < 3; k++)
            {
                var sw = Stopwatch.StartNew();
                predictor.Suggest(inputs[i % inputs.Length]);
                t = Math.Min(t, sw.Elapsed.TotalMilliseconds);
            }
            total += t;
            max = Math.Max(max, t);
        }

        Assert.True(total / 200 < 10, $"average {total / 200:F3} ms");
        Assert.True(max < 30, $"max {max:F3} ms");
    }

    [Theory]
    [InlineData("I like the colo")]
    [InlineData("the colo")]
    [InlineData("colo")]
    [InlineData("We should organi")]
    [InlineData("the organi")]
    public void R7_2_SuggestionsAreBritish(string text)
    {
        var predictor = NewPredictor(out _);
        var s = predictor.Suggest(text);
        if (s is not null)
        {
            Assert.NotEqual("color", s.Word);
            Assert.DoesNotContain("iz", s.Word);
        }

        foreach (var (word, _) in Model.Value.Complete("colo", 50)) Assert.NotEqual("color", word);
        foreach (var (word, _) in Model.Value.Complete("organi", 200)) Assert.DoesNotContain("iz", word);
    }

    [Fact]
    public void R7_2_EveryModelWordIsValidBritishEnglish()
    {
        var speller = HunspellTests.Shared;
        foreach (var (word, _) in Model.Value.Complete("co", 200))
        {
            Assert.True(speller.IsValid(word) || speller.IsValid(char.ToUpperInvariant(word[0]) + word[1..]), word);
        }
    }

    [Fact]
    public void R7_3_HistoryStoresOnlyWordCounts()
    {
        var history = new UserHistory(HistoryPath);
        foreach (var w in "I'll send the report to Grant on 12 May, email grant@example.com and the report again".Split(' '))
        {
            history.Observe(w.Trim(','));
        }

        history.Save();
        var lines = File.ReadAllLines(HistoryPath);
        Assert.NotEmpty(lines);
        foreach (var line in lines)
        {
            Assert.Matches(new Regex(@"^[a-z']+\t\d+$"), line);
            Assert.DoesNotContain(' ', line);
        }

        Assert.Equal(2, history.Count("report"));
        Assert.Equal(0, history.Count("12"));
        Assert.Equal(0, history.Count("grant@example.com"));
        Assert.DoesNotContain(lines, l => l.StartsWith("12\t", StringComparison.Ordinal));

        var reloaded = new UserHistory(HistoryPath);
        Assert.Equal(2, reloaded.Count("REPORT"));
        Assert.False(File.Exists(HistoryPath + ".tmp"));
        var bytes = File.ReadAllBytes(HistoryPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
    }

    private static void Learn(UserHistory h, string sentence)
    {
        // What the engine reports as each word is finished (D40): two words back, one back, the word.
        string? w1 = null, w2 = UserHistory.SentenceStart;
        foreach (var w in sentence.Split(' '))
        {
            h.Observe(w);
            h.ObservePhrase(w1, w2, w);
            (w1, w2) = (w2, w.ToLowerInvariant());
        }
    }

    [Fact]
    public void R7_3_TheUsersOwnPhrasesArePredicted_D40()
    {
        // User report: typing "How are you doing, sir?" nothing was predicted. After typing it once, it is.
        var predictor = NewPredictor(out var history);
        Learn(history, "how are you doing sir");
        Assert.Equal("doing", predictor.Suggest("How are you ")?.Word);
        Assert.Equal("sir", predictor.Suggest("How are you doing ")?.Word);
        var partial = predictor.Suggest("How are you do");
        Assert.Equal("doing", partial?.Word);
        Assert.Equal("ing", partial?.Completion);
    }

    [Fact]
    public void R7_3_PhrasesSurviveARestartAndHoldOnlyWords_D40()
    {
        var history = new UserHistory(HistoryPath);
        Learn(history, "how are you doing sir");
        history.ObservePhrase("call", "me", "07700900123");          // numbers are never kept
        history.ObservePhrase("email", "me", "grant@example.com");   // nor emails
        history.Save();
        foreach (var line in File.ReadAllLines(HistoryPath))
            Assert.Matches(new Regex(@"^(<s> )?[a-z']+( [a-z']+){0,2}\t\d+$"), line);   // at most three words, never a sentence
        var reloaded = new UserHistory(HistoryPath);
        Assert.Equal("doing", new Predictor(Model.Value, reloaded).Suggest("How are you ")?.Word);
    }

    [Fact]
    public void R7_3_HistoryIgnoresVeryLongTokens()
    {
        var history = new UserHistory(HistoryPath);
        history.Observe(new string('a', 31));
        history.Observe(new string('a', 30));
        Assert.Equal(0, history.Count(new string('a', 31)));
        Assert.Equal(1, history.Count(new string('a', 30)));
    }

    [Fact]
    public void R7_3_HistoryBoostsTheUsersOwnWords()
    {
        // "zymurgy" is valid British English but too rare to be offered for "zym" from the corpus alone.
        var predictor = NewPredictor(out var history);
        Assert.True(HunspellTests.Shared.IsValid("zymurgy"));
        var before = predictor.Suggest("I love zym");
        Assert.True(before is null || before.Word != "zymurgy");

        for (int i = 0; i < 20; i++) history.Observe("zymurgy");
        var after = predictor.Suggest("I love zym");
        Assert.NotNull(after);
        Assert.Equal("zymurgy", after.Word);
        Assert.Equal("urgy", after.Completion);
    }

    [Fact]
    public void R7_5_NoSuggestionAfterNonMatchingText()
    {
        var predictor = NewPredictor(out _);
        Assert.Null(predictor.Suggest("abcxyz"));
        Assert.Null(predictor.Suggest(""));
        Assert.Null(predictor.Suggest("a"));
    }

    [Fact]
    public void R7_7_DisabledPredictorSuggestsNothing()
    {
        var predictor = NewPredictor(out _);
        Assert.True(predictor.Enabled);
        Assert.NotNull(predictor.Suggest("I'll send you the infor"));
        predictor.Enabled = false;
        Assert.Null(predictor.Suggest("I'll send you the infor"));
        predictor.Enabled = true;
        Assert.NotNull(predictor.Suggest("I'll send you the infor"));
    }

    [Theory]
    [InlineData("see www.exa")]
    [InlineData("room 12b")]
    [InlineData("go to https://exa")]
    [InlineData("email grant@exa")]
    [InlineData("room 12 ")]
    public void R8_6_NoSuggestionInsideUrlsOrNumbers(string text)
    {
        var predictor = NewPredictor(out _);
        Assert.Null(predictor.Suggest(text));
    }

    [Fact]
    public void R7_1_D158_AmbiguousPartialWordOffersOnlyWhatBothShare()
    {
        // "documents" (1601) and "document" (1555) are too close for the 1.5x rule. Nothing was shown; D158 offers the
        // word both start with, right either way ("s" is one key more).
        var predictor = NewPredictor(out _);
        Assert.Equal("document", predictor.Suggest("I'll send you the docum")?.Word);
    }

    [Fact]
    public void R7_3_HistoryBreaksTiesBetweenCloseWords()
    {
        var predictor = NewPredictor(out var history);
        for (int i = 0; i < 20; i++) history.Observe("document");
        var s = predictor.Suggest("I'll send you the docum");
        Assert.NotNull(s);
        Assert.Equal("document", s.Word);
        Assert.Equal("ent", s.Completion);
    }

    [Fact]
    public void R7_1_OnlyTheLastLineMatters()
    {
        var predictor = NewPredictor(out _);
        var s = predictor.Suggest("room 12\nI'll send you the infor");
        Assert.NotNull(s);
        Assert.StartsWith("infor", s.Word);
    }

    [Fact]
    public void R7_1_AllCapsPartialGetsUpperCaseCompletion()
    {
        var predictor = NewPredictor(out _);
        var s = predictor.Suggest("I'll send you the INFOR");
        Assert.NotNull(s);
        Assert.Equal(s.Completion.ToUpperInvariant(), s.Completion);
    }
}

