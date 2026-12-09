using System.Diagnostics;
using GlobalAutocorrect.Core.Tests.Simulated;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Engine;

/// <summary>
/// D242 (user: "find a way to test performance, lag, etc in the testing environment too and bake this into your stress
/// testing .. the software should practically invisible"). The keyboard hook runs in the app's own process, so every
/// collection of the garbage the engine makes holds the user's keys (D238). This types a long stretch as a person does
/// (English and Spanish, typos, fixes, the app's 25 ms tick between keys) through everything the engine does at each key,
/// and holds it to a budget of garbage per key and of time per key. It runs with every change (check fast), so a change
/// that makes typing heavier fails here, long before a user feels it.
/// </summary>
[Collection("Tunables")]
public sealed class InvisibleTypingTests
{
    private static readonly Lazy<Core.Instant.SymSpellSuggester> Suggester = new(() => Core.Instant.SymSpellSuggester.FromAssets(Instant.HunspellTests.Assets()));

    private const string Text =
        "Hi Sarah, thanks for getting back to me so quickly about the quartely planning session next week. " +
        "I have had a look at the draft agenda and I think we shoud move the budget review to the morning, because the finance team " +
        "will only be available until lunchtime. Could you let me know if that works for everyone before Friday? " +
        "Hola Marta, gracias por la informacion sobre la reunion del martes, nos vemos en la oficina a las diez. " +
        "Also, the client sent over thier comments on the proposal and most of them are small changes to the wording, " +
        "but they want the timeline moved by two weeks which we need to discuss with the engineering team. ";

    [Fact]
    public void R10_2_D242_TypingALongStretchStaysUnderItsBudgetPerKey()
    {
        var h = new Harness(model: s => s, latencyMs: 300, suggester: Suggester.Value, spanish: true);
        h.Type(Text);   // warm up: the dictionaries' first use, the code compiled
        h.Wait(2000);

        var perKeyMs = new List<double>();
        long bytes = 0, firstHalf = 0;
        int keys = 0;
        var sw = new Stopwatch();
        foreach (char c in Text + Text)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            // What the app does for a key: the ticks between keys (every 25 ms, D47), the key, the Enter check (D156).
            for (int left = 90; left > 25; left -= 25) { h.Clock.Advance(25); h.Engine.Tick(); }
            h.Clock.Advance(15);
            h.Engine.OnInput(h.Ed.TypeChar(c));
            h.Engine.WordAtEndWouldBeFixed();
            h.Engine.Tick();
            sw.Stop();
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            perKeyMs.Add(sw.Elapsed.TotalMilliseconds);
            if (++keys == Text.Length) firstHalf = bytes;
        }
        perKeyMs.Sort();
        double median = perKeyMs[perKeyMs.Count / 2], p99 = perKeyMs[(int)(perKeyMs.Count * 0.99)];
        long kbPerKey = bytes / keys / 1024;
        long firstKb = firstHalf / Text.Length / 1024, secondKb = (bytes - firstHalf) / (keys - Text.Length) / 1024;
        string seen = $"{kbPerKey} KB of garbage a key ({firstKb} KB in the paragraph's first half, {secondKb} KB in its second), {median:F2} ms a key typically, {p99:F2} ms at the slowest 1% ({keys} keys)";
        TestContext.Current.SendDiagnosticMessage(seen);
        Assert.True(kbPerKey <= BudgetKbPerKey, $"{seen}: budget {BudgetKbPerKey} KB a key (D242: garbage becomes collections that hold the user's keys)");
        // D242: what a key costs must not grow with the paragraph (it did: the whole paragraph was weighed at every word).
        Assert.True(secondKb <= firstKb * 3 / 2 + 2, $"{seen}: a key costs more the longer the paragraph (D242)");
        Assert.True(median <= 1.0, $"{seen}: budget 1 ms a key typically (D242)");
    }

    /// <summary>D242: measured when set, with room; lower it as the engine gets lighter.</summary>
    private const long BudgetKbPerKey = 48;   // 39 KB when set (92 KB before D242)
}
