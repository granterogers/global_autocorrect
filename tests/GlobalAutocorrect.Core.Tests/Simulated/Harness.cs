using GlobalAutocorrect.Core.Ai;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Simulation;
using GlobalAutocorrect.Core.Telemetry;
using GlobalAutocorrect.Core.Tests.Instant;

namespace GlobalAutocorrect.Core.Tests.Simulated;

/// <summary>Scripted model: maps the context it receives to a cleaned text, with a fixed latency.</summary>
public sealed class FakeLlm(Func<string, string> clean, double latencyMs = 300) : ILlmClient
{
    public List<string> Requests { get; } = [];
    public List<string> Languages { get; } = [];   // D220: each request's language, in order
    public bool Hang { get; set; }

    public Task<LlmResult> CleanAsync(string text, CancellationToken cancellationToken) => CleanAsync(text, "en", cancellationToken);

    public Task<LlmResult> CleanAsync(string text, string language, CancellationToken cancellationToken)
    {
        Requests.Add(text);
        Languages.Add(language);
        return Hang ? new TaskCompletionSource<LlmResult>().Task : Task.FromResult(new LlmResult(clean(text), latencyMs));
    }
}

public sealed class FakeSuggester(Dictionary<string, SpellSuggestion[]> table) : ISuggester
{
    public IReadOnlyList<SpellSuggestion> Lookup(string word, int max = 3) =>
        table.TryGetValue(word, out var s) ? s.Take(max).ToArray() : [];

    public static FakeSuggester Default() => new(new()
    {
        ["teh"] = [new("the", 1, 5_000_000), new("tea", 1, 20_000)],
        ["bookk"] = [new("book", 1, 90_000)],
        ["smiht"] = [new("smith", 2, 40_000)],
        ["wnet"] = [new("went", 1, 300_000), new("wet", 1, 300_000)],   // a swap beats a dropped letter: obvious
        ["bst"] = [new("bat", 1, 1_000), new("bet", 1, 1_000)],        // a/e are both next to s: a genuine tie (4.3.d)
        ["andwich"] = [new("sandwich", 1, 900)],                         // only reachable by adding a letter
        ["ofr"] = [new("of", 1, 505_000), new("for", 1, 239_000)],     // close once slip likelihood is counted: needs context
        ["ifyou"] = [new("you", 2, 900_000), new("ifs", 2, 900)],       // a missing space, not two typos
    });
}

/// <summary>Engine + simulated field on a virtual clock. Typing advances time per key and ticks the engine.</summary>
public sealed class Harness
{
    public ManualClock Clock { get; } = new(10_000);
    public SimulatedEditor Ed { get; }
    public CorrectionEngine Engine { get; }
    public FakeLlm? Llm { get; }
    public HashSet<string> Personal { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Counters Counters { get; } = new();
    public List<string> Observed { get; } = [];   // prediction history (7.3)
    public List<string> Noted { get; } = [];      // auto-learn counts (8.5)
    public List<string> Phrases { get; } = [];    // D40: "w1 w2 word"

    /// <param name="suggester">The English suggester (default: a small scripted table).</param>
    /// <param name="spanish">D220: with the shipped Spanish dictionary and frequencies (Spanish corrected as Spanish).</param>
    public Harness(Func<string, string>? model = null, double latencyMs = 300, EngineOptions? options = null, ISuggester? suggester = null, bool spanish = false, ISuggester? spanishSuggester = null,
        IReadOnlyList<GlobalAutocorrect.Core.Text.LanguagePack>? languages = null)
    {
        Ed = new SimulatedEditor(Clock);
        if (model is not null) Llm = new FakeLlm(model, latencyMs);
        var deps = new EngineDeps(Clock, Ed, HunspellTests.Shared, suggester ?? FakeSuggester.Default(), Llm,
            Personal.Contains, Personal.Add, Counters, Observed.Add, w => { Noted.Add(w); return false; },
            ObservePhrase: (a, b, w) => Phrases.Add($"{a ?? "-"} {b ?? "-"} {w}"),
            SpanishSpeller: spanish ? Language.SpanishAssets.Speller : null, SpanishSuggester: spanish ? spanishSuggester ?? Language.SpanishAssets.Suggester : null,
            Languages: languages);   // D235
        // D55's spacing rules are off unless a test asks for them: many tests type "i went their" for a scripted model
        // that matches that exact text, and "i" → "I" would change it under them. The D55 tests turn them on.
        Engine = new CorrectionEngine(options ?? new EngineOptions { TidySpacing = false }, deps);
        Engine.SetTarget(Ed);
    }

    public void Type(string s, int msPerKey = 80)
    {
        foreach (char c in s)
        {
            // The app ticks every 25 ms whether or not keys arrive (D47): between keys too.
            int left = msPerKey;
            for (; left > 25; left -= 25) { Clock.Advance(25); Engine.Tick(); }
            Clock.Advance(left);
            Engine.OnInput(Ed.TypeChar(c));
            Engine.Tick();
        }
        Wait(100);   // the user stops for a moment: an instant fix of the last word lands (D47)
    }

    public void Wait(int ms, int step = 25)
    {
        for (int t = 0; t < ms; t += step)
        {
            Clock.Advance(step);
            Engine.Tick();
        }
    }

    public string Text => Ed.Text;
}
