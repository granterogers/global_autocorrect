using GlobalAutocorrect.Core.Text;
using GlobalAutocorrect.DataGen;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.EvalData;

/// <summary>D213: the torture set's generator: slips only in plain words, everything kept as typed, every kind made.</summary>
public sealed class TortureSetTests
{
    private static readonly string[] Paragraphs =
    [
        "please let me know if the meeting tomorrow morning still works for everyone",
        "We have finished the report and will send it over before the end of the day.",
        "Could you check the budget figures again because something looks wrong?",
        "the train was delayed so I will be about twenty minutes late",
        "Remember to bring your laptop and the charger to the workshop on Monday.",
        "we need to order more paper for the printer in the office",
    ];

    [Fact]
    public void R6_1_D213_EveryForeignSentenceReadsAsForeign()
    {
        // The app must leave each alone (D116): if it doesn't read as foreign, the set would test the generator, not the app.
        var english = Shapes.ForeignSentences.Where(s => !LanguageGuess.IsForeign(s)).ToList();
        Assert.True(english.Count == 0, "read as English: " + string.Join(" | ", english));
    }

    [Fact]
    public void R6_1_D213_TortureKeepsWhatMustStayAndCoversEveryKind()
    {
        var a = Shapes.GenerateTorture(Paragraphs, 213, 300);
        var b = Shapes.GenerateTorture(Paragraphs, 213, 300);
        Assert.Equal(a.Select(i => i.Noisy), b.Select(i => i.Noisy));   // a seed is a set: a failure can be replayed
        Assert.Equal(300, a.Count);
        foreach (string level in new[] { "Lines", "Paragraphs", "Lists", "Case", "Foreign", "Accents", "Markdown", "Table", "Long", "OneWord", "Units", "Mixed" })
            Assert.Contains(a, i => i.Level == level);
        foreach (var item in a)
        {
            foreach (var k in item.Keep)
            {
                Assert.Contains(k, item.Clean);
                Assert.Contains(k, item.Noisy);   // never slipped
            }
            var cl = item.Clean.Split('\n');
            var nl = item.Noisy.Split('\n');
            Assert.Equal(cl.Length, nl.Length);   // line breaks as meant
            for (int i = 0; i < cl.Length; i++)
                Assert.Equal(cl[i].TakeWhile(c => c == '\t').Count(), nl[i].TakeWhile(c => c == '\t').Count());   // indents as meant
        }
        Assert.Contains(a, i => i.Level == "Long" && i.Clean.Length > 500);   // past the 390 characters read back
        Assert.Contains(a, i => i.Clean.Split('\n').Length >= 4);
        Assert.Contains(a, i => i.Clean.Contains("\n\n", StringComparison.Ordinal));
    }
}
