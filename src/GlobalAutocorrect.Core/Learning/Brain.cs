using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Health;

namespace GlobalAutocorrect.Core.Learning;

/// <summary>
/// D102, user request "the brains of the program are adaptable without needing to recompile it ... update this brain
/// online, stored in the code repo ... the binary will frequently look for any updates to the brain". Everything the app
/// learns or is tuned with, as data: <c>brain/brain.json</c> in the GitHub source. A copy ships with each release; the app
/// downloads the latest from the repository's main branch every <see cref="CheckEveryMinutes"/> minutes and applies it
/// while running. Data only: no code, every value checked and held to a safe range, so a bad file can't break the app.
/// Counts and fingerprints only, never typed text (8.6).
/// </summary>
public sealed record BrainFile
{
    /// <summary>The shape of the file. An app only takes a brain whose format it knows (<see cref="Brain.Format"/>).</summary>
    public int Format { get; init; } = Brain.Format;

    /// <summary>When it was last changed, UTC, ISO 8601. Of two brains the later one is used.</summary>
    public string Updated { get; init; } = "";

    /// <summary>D81: per program, how fixes went on every PC that published (counts only).</summary>
    public Dictionary<string, AppStats> Apps { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>D84: fingerprints of changes that were mistakes on enough PCs (never the words).</summary>
    public Dictionary<string, int> Mistakes { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Timing and behaviour values (names of <see cref="EngineOptions"/> properties in <see cref="Brain.Knobs"/>).</summary>
    public Dictionary<string, double> Tuning { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per program, how fixes are written there whatever the counts say: "retype", "arrows" or "same-line" (D201).</summary>
    public Dictionary<string, string> Write { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// D103: each publishing PC's own counts (its random install id → per program), so a PC can leave its own out and
    /// count only what was learnt elsewhere: its own lessons are already in its local counts. <see cref="Apps"/> is their
    /// total, for builds before D103 and for a reader of the file.
    /// </summary>
    public Dictionary<string, Dictionary<string, AppStats>> Pcs { get; init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// D111: the AI's instructions and examples (5.4), replacing the built-in prompt while set. A change goes out only after
    /// scripts/brain-eval.ps1 shows it scores at least as well on the tuning set (6.1). A prompt file the user chose in
    /// Settings still wins.
    /// </summary>
    public BrainPrompt? Prompt { get; init; }

    /// <summary>
    /// D220: the AI's instructions and examples for a sentence that reads as Spanish, replacing the built-in Spanish prompt
    /// while set (same checks as <see cref="Prompt"/>).
    /// </summary>
    public BrainPrompt? PromptSpanish { get; init; }

    /// <summary>
    /// D236: where "Report a bug" sends a report the user chose to send (the relay that files it privately for the
    /// developers). Null: reports wait in this PC's outbox and go once it is set. Only an https address is used.
    /// </summary>
    public string? ReportUrl { get; init; }

    /// <summary>
    /// D175: changes to the word lists the correction layers use (<see cref="WordLists"/>), by list name: entries added and
    /// taken out. A change goes out only after scripts/brain-eval.ps1 shows it scores at least as well (like the prompt).
    /// </summary>
    public Dictionary<string, BrainWords> Words { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public DateTimeOffset UpdatedAt =>
        DateTimeOffset.TryParse(Updated, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : DateTimeOffset.MinValue;
}

/// <summary>D111: a prompt as the brain holds it.</summary>
public sealed record BrainPrompt(string System, List<GlobalAutocorrect.Core.Ai.ChatTurn> Examples)
{
    public GlobalAutocorrect.Core.Ai.PromptTemplate ToTemplate() => new(System, Examples);
}

public static class Brain
{
    public const int Format = 1;

    /// <summary>Where the latest brain is read from: this repository's main branch, nowhere else.</summary>
    public static readonly Uri Url = new("https://raw.githubusercontent.com/granterogers/global_autocorrect/main/brain/brain.json");

    public const int CheckEveryMinutes = 15;

    /// <summary>A brain bigger than this is refused (the real one is a few KB).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>
    /// The values a brain may change, each held to its range. User settings (pause, boldness, what's on) are never here:
    /// they are the user's, and are applied after the brain's.
    /// </summary>
    public static IReadOnlyDictionary<string, (int Min, int Max, Func<EngineOptions, int, EngineOptions> Set)> Knobs { get; } =
        new Dictionary<string, (int, int, Func<EngineOptions, int, EngineOptions>)>(StringComparer.OrdinalIgnoreCase)
        {
            ["ActiveTypingMs"] = (500, 5000, (o, v) => o with { ActiveTypingMs = v }),
            ["WriteGapMs"] = (50, 1000, (o, v) => o with { WriteGapMs = v }),
            ["WriteDeadlineMs"] = (5000, 120_000, (o, v) => o with { WriteDeadlineMs = v }),
            ["InstantQuietMs"] = (20, 500, (o, v) => o with { InstantQuietMs = v }),
            ["RevisitAfterMs"] = (0, 10_000, (o, v) => o with { RevisitAfterMs = v }),
            ["MaxLineBreaksCrossed"] = (0, 50, (o, v) => o with { MaxLineBreaksCrossed = v }),
            ["ContextSentences"] = (1, 6, (o, v) => o with { ContextSentences = v }),
            ["ShakyAppGapMs"] = (0, 3000, (o, v) => o with { ShakyAppGapMs = v }),
            ["ParagraphsLookedBack"] = (0, 10, (o, v) => o with { ParagraphsLookedBack = v }),
            ["RetypeMaxDistance"] = (0, 1000, (o, v) => o with { RetypeMaxDistance = v }),
            ["LongFixDistance"] = (10, 1000, (o, v) => o with { LongFixDistance = v }),     // D117
            ["LongFixQuietMs"] = (0, 5000, (o, v) => o with { LongFixQuietMs = v }),       // D117
            ["WriteSettleMs"] = (0, 3000, (o, v) => o with { WriteSettleMs = v }),         // D119
        };

    /// <summary>
    /// D111: the correction rules' thresholds (4.5, 4.5.e), as "Rules.Name" in <see cref="BrainFile.Tuning"/>, each held to
    /// its range; 0 or 1 for a yes/no rule. Boldness (a user setting) still moves the distance afterwards.
    /// </summary>
    public static IReadOnlyDictionary<string, (double Min, double Max, Func<Text.EditRuleSettings, double, Text.EditRuleSettings> Set)> RuleKnobs { get; } =
        new Dictionary<string, (double, double, Func<Text.EditRuleSettings, double, Text.EditRuleSettings>)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Rules.MaxNormalisedDistance"] = (0.2, 0.8, (r, v) => r with { MaxNormalisedDistance = v }),
            ["Rules.MaxChangedWordRatio"] = (0.2, 0.9, (r, v) => r with { MaxChangedWordRatio = v }),
            ["Rules.MaxNonWordDistance"] = (0.3, 0.9, (r, v) => r with { MaxNonWordDistance = v }),
            ["Rules.AcceptLikelyKeyboardSlips"] = (0, 1, (r, v) => r with { AcceptLikelyKeyboardSlips = v >= 0.5 }),
            ["Rules.LenientWithNonWords"] = (0, 1, (r, v) => r with { LenientWithNonWords = v >= 0.5 }),
            ["Rules.AddQuestionMarks"] = (0, 1, (r, v) => r with { AddQuestionMarks = v >= 0.5 }),   // D129
        };

    /// <summary>A tuning name the app knows, and its range.</summary>
    public static bool TryRange(string name, out double min, out double max)
    {
        if (Knobs.TryGetValue(name, out var k)) { (min, max) = (k.Min, k.Max); return true; }
        if (RuleKnobs.TryGetValue(name, out var r)) { (min, max) = (r.Min, r.Max); return true; }
        if (Tunables.TryGet(name, out var t)) { (min, max) = (t.Min, t.Max); return true; }   // D155
        (min, max) = (0, 0);
        return false;
    }

    /// <summary>D111: a prompt the app can use: real instructions, at most 40 examples taking turns user/assistant.</summary>
    public static bool PromptOk(BrainPrompt? p) =>
        p is { System.Length: >= 40 and <= 8000, Examples: not null }
        && p.Examples.Count <= 40 && p.Examples.Count % 2 == 0
        && p.Examples.Select((t, i) => t is not null && t.Role == (i % 2 == 0 ? "user" : "assistant") && t.Content is { Length: <= 2000 }).All(ok => ok);

    public static readonly IReadOnlySet<string> WriteModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "retype", "arrows", "same-line" };   // D201: "same-line": arrows, on the caret's own line only

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// A brain this app can use, or null: not JSON, a format it doesn't know (a newer app is needed), or too big. Entries
    /// that don't belong (unknown knobs, malformed fingerprints, unknown write modes, negative counts) are left out.
    /// </summary>
    public static BrainFile? Parse(string json)
    {
        if (json.Length > MaxBytes) return null;
        BrainFile? b;
        try { b = JsonSerializer.Deserialize<BrainFile>(json, Json); }
        catch (JsonException) { return null; }
        if (b is null || b.Format != Format) return null;
        return b with
        {
            Apps = Collect(b.Apps, a => a.Key.Length is > 0 and <= 64 && Sane(a.Value), StringComparer.OrdinalIgnoreCase),
            Mistakes = Collect(b.Mistakes, m => m.Key.Length == 16 && m.Key.All(char.IsAsciiHexDigitLower), StringComparer.Ordinal),
            Tuning = Collect(b.Tuning, t => TryRange(t.Key, out _, out _) && double.IsFinite(t.Value), StringComparer.OrdinalIgnoreCase),
            Prompt = PromptOk(b.Prompt) ? b.Prompt : null,
            PromptSpanish = PromptOk(b.PromptSpanish) ? b.PromptSpanish : null,   // D220
            ReportUrl = Uri.TryCreate(b.ReportUrl, UriKind.Absolute, out var report) && report.Scheme == Uri.UriSchemeHttps && report.IsDefaultPort && string.IsNullOrEmpty(report.UserInfo) ? b.ReportUrl : null,   // D236
            Words = Collect(b.Words, w => WordLists.ChangeOk(w.Key, w.Value), StringComparer.OrdinalIgnoreCase),   // D175   // D111: an unusable prompt is left out, the rest kept
            Write = Collect(b.Write, w => w.Key.Length is > 0 and <= 64 && w.Value is not null && WriteModes.Contains(w.Value), StringComparer.OrdinalIgnoreCase),
            Pcs = Collect(b.Pcs, p => IsPcId(p.Key) && p.Value is not null, StringComparer.Ordinal)
                .ToDictionary(p => p.Key, p => Collect(p.Value, a => a.Key.Length is > 0 and <= 64 && Sane(a.Value), StringComparer.OrdinalIgnoreCase), StringComparer.Ordinal),
        };
    }

    /// <summary>A PC's random install id: 4–64 letters, digits and dashes (it says nothing about the PC or the user).</summary>
    public static bool IsPcId(string? id) =>
        id is { Length: >= 4 and <= 64 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    /// D103: the per-program counts learnt on PCs other than <paramref name="myPcId"/>, combined as the published total is
    /// (<see cref="AppHealth.Combine"/>). A brain without per-PC counts gives its total.
    /// </summary>
    public static IReadOnlyDictionary<string, AppStats> LearntElsewhere(BrainFile b, string? myPcId, DateOnly today)
    {
        if (b.Pcs.Count == 0) return b.Apps;
        var others = b.Pcs.Where(p => p.Key != myPcId).Select(p => (IReadOnlyDictionary<string, AppStats>)p.Value);
        return AppHealth.Combine(others, today).Apps;
    }

    /// <summary>The entries that pass <paramref name="keep"/>; of two keys that differ only in case, the later wins.</summary>
    private static Dictionary<string, T> Collect<T>(Dictionary<string, T>? from, Func<KeyValuePair<string, T>, bool> keep, StringComparer comparer)
    {
        var d = new Dictionary<string, T>(comparer);
        foreach (var e in from ?? []) if (keep(e)) d[e.Key] = e.Value;
        return d;
    }

    private static bool Sane(AppStats? s) =>
        s is not null && new[] { s.Writes, s.VerifyFailures, s.Stuck, s.Undos, s.ArrowFailures, s.RetypeFailures }.All(v => double.IsFinite(v) && v >= 0);

    public static string ToJson(BrainFile b) => JsonSerializer.Serialize(b, Json);

    /// <summary>Reads a brain file; null if missing, unreadable or unusable.</summary>
    public static BrainFile? Read(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The later of two brains (by <see cref="BrainFile.Updated"/>); <paramref name="a"/> on a tie.</summary>
    public static BrainFile? Later(BrainFile? a, BrainFile? b) =>
        a is null ? b : b is null ? a : b.UpdatedAt > a.UpdatedAt ? b : a;

    /// <summary><paramref name="o"/> with the brain's tuning applied, each value held to its range.</summary>
    public static EngineOptions Tune(EngineOptions o, IReadOnlyDictionary<string, double>? tuning)
    {
        if (tuning is null) return o;
        foreach (var (name, value) in tuning)
        {
            if (!double.IsFinite(value)) continue;
            if (Knobs.TryGetValue(name, out var k)) o = k.Set(o, (int)Math.Clamp(Math.Round(value), k.Min, k.Max));
            else if (RuleKnobs.TryGetValue(name, out var r)) o = o with { Rules = r.Set(o.Rules, Math.Clamp(value, r.Min, r.Max)) };   // D111
        }
        return o;
    }
}
