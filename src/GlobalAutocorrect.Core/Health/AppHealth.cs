using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlobalAutocorrect.Core.Health;

/// <summary>
/// D81: what happened when the app wrote in one program, as counts only (8.6: never text, never which words). Counts fade
/// by <see cref="AppHealth.DailyFade"/> each day, so old trouble is forgotten as a program behaves again.
/// </summary>
public sealed class AppStats
{
    /// <summary>Fixes that landed and were verified.</summary>
    public double Writes { get; set; }

    /// <summary>Fixes whose check afterwards found the field not as expected (4.6.d).</summary>
    public double VerifyFailures { get; set; }

    /// <summary>Times the field kept disagreeing with the typed record and could not be resynced (the retry loop D81 stops).</summary>
    public double Stuck { get; set; }

    /// <summary>Fixes the user undid (4.8).</summary>
    public double Undos { get; set; }

    /// <summary>D89: fixes made by stepping back with the arrow keys whose check afterwards failed.</summary>
    public double ArrowFailures { get; set; }

    /// <summary>D95: fixes retyped because of <see cref="ArrowFailures"/> whose check afterwards failed too.</summary>
    public double RetypeFailures { get; set; }

    /// <summary>D121: fixes on an earlier line (across a line break) whose check afterwards failed.</summary>
    public double LineFailures { get; set; }

    /// <summary>D122: fixes on an earlier line written by putting the caret on them through UI Automation whose check failed.</summary>
    public double PlaceFailures { get; set; }

    /// <summary>D154: times the field was empty just after Enter (a chat box that sends the message). Keyed per field.</summary>
    public double EnterSends { get; set; }

    /// <summary>D162: placed fixes dropped because the field never showed the fix selected (nothing typed).</summary>
    public double PlaceRefusals { get; set; }

    /// <summary>D165: word completions shown, and taken with Tab: how often a suggestion is worth showing.</summary>
    public double SuggestShown { get; set; }
    public double SuggestTaken { get; set; }

    /// <summary>D165: next-word suggestions (nothing typed yet) shown, and taken with Tab.</summary>
    public double NextShown { get; set; }
    public double NextTaken { get; set; }

    public AppStats Plus(AppStats o) => new()
    {
        Writes = Writes + o.Writes, VerifyFailures = VerifyFailures + o.VerifyFailures, Stuck = Stuck + o.Stuck, Undos = Undos + o.Undos,
        ArrowFailures = ArrowFailures + o.ArrowFailures, RetypeFailures = RetypeFailures + o.RetypeFailures, LineFailures = LineFailures + o.LineFailures,
        PlaceFailures = PlaceFailures + o.PlaceFailures, EnterSends = EnterSends + o.EnterSends, PlaceRefusals = PlaceRefusals + o.PlaceRefusals,
        SuggestShown = SuggestShown + o.SuggestShown, SuggestTaken = SuggestTaken + o.SuggestTaken, NextShown = NextShown + o.NextShown, NextTaken = NextTaken + o.NextTaken,
    };

    internal void Fade(double by)
    {
        Writes *= by; VerifyFailures *= by; Stuck *= by; Undos *= by; ArrowFailures *= by; RetypeFailures *= by; LineFailures *= by; PlaceFailures *= by; EnterSends *= by; PlaceRefusals *= by; SuggestShown *= by; SuggestTaken *= by; NextShown *= by; NextTaken *= by;
    }

    internal double Events => Writes + VerifyFailures + Stuck + Undos + ArrowFailures + RetypeFailures + LineFailures + PlaceFailures;
}

/// <summary>
/// D81, user request "keep a record of what's being changed, notice when something strange happens and correct for it,
/// so it improves over time, for all users". Each install keeps, per program (process name), how its fixes went
/// (<see cref="AppStats"/>, counts only) and decides from that how to write there (<see cref="RetypeIn"/>). D104: no
/// "careful mode": every fix the spec allows is written everywhere. The brain's profiles (D102) are the same counts learned on other PCs and published to the
/// source (scripts/publish-learning.ps1), so a new install starts from what earlier ones learned; its own experience is
/// added on top and can outweigh them either way.
/// </summary>
public sealed class AppHealth
{
    /// <summary>Each new day every count is multiplied by this (a week halves it), so a program that behaves again recovers.</summary>
    public const double DailyFade = 0.9;

    private readonly Lock _lock = new();
    private readonly string? _path;
    private readonly Func<DateOnly> _today;
    private Dictionary<string, AppStats> _local = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AppStats> _shipped = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _write = new(StringComparer.OrdinalIgnoreCase);   // D102
    private DateOnly _day;
    private bool _dirty;

    public AppHealth(string? path = null, Func<DateOnly>? today = null)
    {
        _path = path;
        _today = today ?? (() => DateOnly.FromDateTime(DateTime.Now));
        _day = _today();
    }

    /// <summary>The shipped and local counts together.</summary>
    public AppStats StatsFor(string app)
    {
        lock (_lock)
        {
            FadeIfNewDay();
            var local = _local.GetValueOrDefault(app) ?? new AppStats();
            return _shipped.TryGetValue(app, out var s) ? s.Plus(local) : local.Plus(new AppStats());
        }
    }

    /// <summary>
    /// D89, user request "if it happens once, it never happens again": a fix stepped to with the arrow keys that went wrong
    /// once in a program means its fixes are retyped from then on (delete back to the fix and type it and what followed
    /// again, D46's way), which needs no arrow keys. The count fades like the others, so it lasts about two weeks
    /// (0.9 a day down to 0.25) and is renewed whenever it happens again; shared through the shipped profiles.
    /// </summary>
    /// <remarks>
    /// D95: only while arrow keys have failed there more than retyping has. A browser is every site the user opens: one
    /// site's editor going wrong once (Intercom's @mention, D90) made Edge retype every fix, and retyping then failed in
    /// Intercom's emails, where arrow keys had mostly worked (user report "why not picking it up?"). Retyping that fails
    /// too is counted, so a program goes back to the way that works. No program is named (4.1.a).
    /// </remarks>
    public bool RetypeIn(string app)
    {
        if (string.IsNullOrEmpty(app)) return false;
        if (WriteRule(app) is { } rule) return rule == "retype";   // D102: the brain says how to write here
        var s = StatsFor(app);
        return s.ArrowFailures >= RetypeAfter && s.ArrowFailures > s.RetypeFailures;
    }
    /// <summary>D98: a fix stepped to with the arrow keys has gone wrong here recently (either way of writing may follow).</summary>
    public bool ArrowsShaky(string app) =>
        !string.IsNullOrEmpty(app) && (WriteRule(app) == "retype" || StatsFor(app).ArrowFailures >= RetypeAfter);

    /// <summary>D102: "retype" or "arrows" when the brain says how to write in <paramref name="app"/>, else null.</summary>
    private string? WriteRule(string app)
    {
        lock (_lock) return _write.TryGetValue(app, out var r) ? r.ToLowerInvariant() : null;
    }

    /// <summary>
    /// D102: takes a new brain's profiles (what other PCs learned) and per-program write rules, while running. This PC's
    /// own counts are kept.
    /// </summary>
    public void UseShipped(IReadOnlyDictionary<string, AppStats> apps, IReadOnlyDictionary<string, string>? write = null)
    {
        lock (_lock)
        {
            _shipped = new Dictionary<string, AppStats>(apps, StringComparer.OrdinalIgnoreCase);
            _write = write is null ? new(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(write, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>D89: what is left of one arrow-key failure after about two weeks of fading.</summary>
    public static double RetypeAfter => Learning.Tunables.HealthRetypeAfter.Value;   // D155

    public void Written(string app) => Note(app, s => s.Writes++);
    public void VerifyFailed(string app) => Note(app, s => s.VerifyFailures++);
    public void ArrowsFailed(string app) => Note(app, s => s.ArrowFailures++);
    public void RetypeFailed(string app) => Note(app, s => s.RetypeFailures++);   // D95
    public void LineFixFailed(string app) => Note(app, s => s.LineFailures++);   // D121

    /// <summary>
    /// D121, user report (Intercom email: "slimmed-down -downversion", after "Best Wishes,w" and "update. y"): a program
    /// where a fix on an earlier line has gone wrong gets fixes on the caret's own line only, for about two weeks (the
    /// same fading as D89), renewed whenever it happens again; shared through the brain. A miss, never damage.
    /// </summary>
    // D201 (sandbox: Firefox's rich editors and Obsidian step over a line break differently; a fix on the line above lost
    // the break, "Welcoke aboard!" + break became "Welcoke aboard!mKnid"): the brain can say so before the first failure.
    public bool SameLineOnly(string app) => !string.IsNullOrEmpty(app) && (WriteRule(app) == "same-line" || StatsFor(app).LineFailures >= RetypeAfter);

    public void PlaceFailed(string app) => Note(app, s => s.PlaceFailures++);   // D122
    public void PlaceRefused(string app) => Note(app, s => s.PlaceRefusals++);   // D162

    /// <summary>D165: a suggestion was drawn in this program (a next word or a completion).</summary>
    public void SuggestionShown(string app, bool nextWord) => Note(app, s => { if (nextWord) s.NextShown++; else s.SuggestShown++; });

    /// <summary>D165: the user took the suggestion with Tab.</summary>
    public void SuggestionTaken(string app, bool nextWord) => Note(app, s => { if (nextWord) s.NextTaken++; else s.SuggestTaken++; });

    /// <summary>
    /// D122: putting the caret on a fix through UI Automation has gone wrong in this program: fixes on an earlier line are
    /// left there (D121's miss), for about two weeks, renewed if it happens again.
    /// </summary>
    /// <remarks>
    /// D137: not after one failure. Placing is the safest way to write in a browser, and its fall-back (arrow keys) is
    /// what went wrong in Intercom: after one placed fix failed on the user's PC (a check confused by keys typed
    /// meanwhile), Edge, Teams and WhatsApp went back to arrows for two weeks, and the brain shipped that to every PC
    /// (screen tests then damaged words with late arrows: "decidso"). It takes failures that keep happening: at least
    /// <see cref="PlaceFailuresBeforeUnsafe"/>, and more than one fix in <see cref="PlaceFailureShare"/> written there.
    /// </remarks>
    public bool PlaceUnsafe(string app)
    {
        if (string.IsNullOrEmpty(app)) return false;
        // D200 (sandbox, VS Code: placed fixes landed in the wrong place, "Welcome aboard!" became "WKnid regards,"): a
        // program the brain says how to write in ("arrows" or "retype") is written that way, never placed. VS Code and
        // Obsidian show other apps only part of their text, so a selection made through it can be somewhere else.
        if (WriteRule(app) is not null) return true;
        var s = StatsFor(app);
        if (s.PlaceFailures >= PlaceFailuresBeforeUnsafe && s.PlaceFailures * PlaceFailureShare > s.Writes) return true;
        // D162 (the user's WhatsApp: 6 placed fixes refused in a morning, each one lost): a program that keeps refusing to
        // show the fix selected gets the way of writing it had before placing (D28 retype, D89 learnt retype, arrows).
        return s.PlaceRefusals >= Learning.Tunables.HealthPlaceRefusalsBeforeAvoid.Value
               && s.PlaceRefusals * Learning.Tunables.HealthPlaceRefusalShare.Value > s.Writes;
    }

    /// <summary>D137: how many (faded) placed failures it takes, at the least.</summary>
    public static double PlaceFailuresBeforeUnsafe => Learning.Tunables.HealthPlaceFailuresBeforeUnsafe.Value;   // D155

    /// <summary>D137: and they must be more than one in this many fixes written in that program.</summary>
    public static double PlaceFailureShare => Learning.Tunables.HealthPlaceFailureShare.Value;   // D155
    public void Stuck(string app) => Note(app, s => s.Stuck++);

    /// <summary>D154: the field (<see cref="Targets.ITextTarget.FieldKey"/>) was empty just after Enter: it sends on Enter.</summary>
    public void EnterSent(string field) => Note(field, s => s.EnterSends++);

    /// <summary>D154: a field that has sent on Enter twice (fading, like every count) gets its Enter held for a pending fix.</summary>
    public bool EnterSends(string field) => !string.IsNullOrEmpty(field) && StatsFor(field).EnterSends >= EnterSendsAfter;

    public static double EnterSendsAfter => Learning.Tunables.EnterSendsAfter.Value;   // D155
    public void Undone(string app) => Note(app, s => s.Undos++);

    private void Note(string app, Action<AppStats> change)
    {
        if (string.IsNullOrEmpty(app)) return;
        lock (_lock)
        {
            FadeIfNewDay();
            if (!_local.TryGetValue(app, out var s)) _local[app] = s = new AppStats();
            change(s);
            _dirty = true;
        }
    }

    private void FadeIfNewDay()
    {
        var today = _today();
        int days = today.DayNumber - _day.DayNumber;
        if (days <= 0) return;
        double by = Math.Pow(DailyFade, days);
        foreach (var s in _local.Values) s.Fade(by);
        _day = today;
        _dirty = true;
    }

    // ---- files ------------------------------------------------------------------------------------------------------

    private sealed record LocalFile(string Day, Dictionary<string, AppStats> Apps);

    /// <summary>The shipped profile: per program, the counts learned elsewhere (D81).</summary>
    public sealed record ProfileFile(string Updated, Dictionary<string, AppStats> Apps);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    /// <summary>Loads this PC's counts and the shipped profiles. A missing or damaged file starts empty.</summary>
    public void Load(string? shippedPath = null)
    {
        lock (_lock)
        {
            if (_path is not null && Read<LocalFile>(_path) is { } f)
            {
                _local = new Dictionary<string, AppStats>(f.Apps, StringComparer.OrdinalIgnoreCase);
                if (DateOnly.TryParse(f.Day, System.Globalization.CultureInfo.InvariantCulture, out var d)) _day = d;
                FadeIfNewDay();
            }
            if (shippedPath is not null && Read<ProfileFile>(shippedPath) is { } p)
                _shipped = new Dictionary<string, AppStats>(p.Apps, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void Save()
    {
        if (_path is null) return;
        string json;
        lock (_lock)
        {
            if (!_dirty) return;
            json = JsonSerializer.Serialize(new LocalFile(_day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), _local), Json);
            _dirty = false;
        }
        try { File.WriteAllText(_path, json); }
        catch (IOException) { _dirty = true; }
        catch (UnauthorizedAccessException) { _dirty = true; }
    }

    /// <summary>
    /// D81: the shipped profile, built from every PC's published counts (<c>data/learning/*.json</c>, one file per PC,
    /// replaced each time that PC publishes, so nothing is counted twice). Programs with fewer than
    /// <paramref name="minEvents"/> events are left out (too little to learn from, and fewer program names shared).
    /// </summary>
    public static ProfileFile Combine(IEnumerable<IReadOnlyDictionary<string, AppStats>> sources, DateOnly today, double minEvents = 5)
    {
        var apps = new Dictionary<string, AppStats>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
            foreach (var (k, v) in source) apps[k] = apps.TryGetValue(k, out var s) ? s.Plus(v) : v.Plus(new AppStats());
        // D89: one arrow-key failure is worth sharing on its own (it is what makes another PC retype from the start).
        var kept = apps.Where(a => a.Value.Events >= minEvents || a.Value.ArrowFailures >= RetypeAfter || a.Value.LineFailures >= RetypeAfter || a.Value.PlaceFailures >= RetypeAfter)   // D121: shared on its own too
            .OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(a => a.Key.ToLowerInvariant(), a => Round(a.Value));
        return new ProfileFile(today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), kept);
    }

    private static AppStats Round(AppStats s) => new()
    {
        Writes = Math.Round(s.Writes, 1), VerifyFailures = Math.Round(s.VerifyFailures, 1), Stuck = Math.Round(s.Stuck, 1), Undos = Math.Round(s.Undos, 1),
        ArrowFailures = Math.Round(s.ArrowFailures, 2), RetypeFailures = Math.Round(s.RetypeFailures, 2), LineFailures = Math.Round(s.LineFailures, 2),
        PlaceFailures = Math.Round(s.PlaceFailures, 2),
    };

    /// <summary>This PC's counts (for publishing). A copy.</summary>
    public IReadOnlyDictionary<string, AppStats> Local
    {
        get { lock (_lock) { FadeIfNewDay(); return _local.ToDictionary(k => k.Key, k => k.Value.Plus(new AppStats()), StringComparer.OrdinalIgnoreCase); } }
    }

    public static string ToJson(ProfileFile p) => JsonSerializer.Serialize(p, Json);

    /// <summary>D81: a PC's saved counts (apphealth.json), faded to today, for publishing. Empty if missing or damaged.</summary>
    public static IReadOnlyDictionary<string, AppStats> ReadLocal(string path, DateOnly today)
    {
        var h = new AppHealth(path, () => today);
        h.Load();
        return h.Local;
    }

    public static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
