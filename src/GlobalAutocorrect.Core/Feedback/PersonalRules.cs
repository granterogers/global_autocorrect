using System.Collections.Frozen;
using System.Text.Json;

namespace GlobalAutocorrect.Core.Feedback;

/// <summary>
/// D236: one rule the user taught this PC: "keep" (never change <see cref="Word"/>) or "fix" (always change
/// <see cref="Word"/> to <see cref="Meant"/>).
/// </summary>
public sealed record PersonalRule(string Kind, string Word, string? Meant = null)
{
    public const string Keep = "keep", Fix = "fix";

    public string Describe => Kind == Keep ? $"Never change “{Word}”" : $"Always change “{Word}” to “{Meant}”";
}

/// <summary>
/// D236, user: "if it's like they're training it to do a particular thing, then it should stay on their own local PC".
/// The rules taught in "Report a problem": stored only in this PC's settings folder (my-rules.json), never sent, and
/// on top of the shared brain (a rule here wins over the brain's lists). The user sees and removes them in Settings.
/// The words are the ones the user typed into the form to teach, as with the personal dictionary (8.5); nothing else.
/// </summary>
public sealed class PersonalRules
{
    private static PersonalRules _active = new(null);

    /// <summary>The rules the correction layers use now (none until the app loads them).</summary>
    public static PersonalRules Active { get => Volatile.Read(ref _active); set => Volatile.Write(ref _active, value); }

    private readonly string? _path;
    private List<PersonalRule> _rules = [];
    private FrozenDictionary<string, string> _fixes = FrozenDictionary<string, string>.Empty;
    private FrozenSet<string> _keeps = FrozenSet<string>.Empty;
    private readonly Lock _lock = new();

    /// <param name="path">The JSON file; null keeps them in memory only (tests).</param>
    public PersonalRules(string? path)
    {
        _path = path;
        if (path is not null && File.Exists(path))
        {
            try { Set(JsonSerializer.Deserialize<List<PersonalRule>>(File.ReadAllText(path)) ?? []); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
    }

    public static string DefaultPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlobalAutocorrect", "my-rules.json");

    public IReadOnlyList<PersonalRule> Items { get { lock (_lock) return [.. _rules]; } }

    /// <summary>Raised after a rule is added or removed.</summary>
    public event Action? Changed;

    /// <summary>The word to write for <paramref name="typed"/> (any case as typed), or false.</summary>
    public bool TryFix(string typed, out string meant) => Volatile.Read(ref _fixes).TryGetValue(typed, out meant!);

    /// <summary>A word no layer may change.</summary>
    public bool Keeps(string word) => Volatile.Read(ref _keeps).Contains(word);

    public void Add(IEnumerable<PersonalRule> rules)
    {
        lock (_lock)
        {
            var list = _rules.ToList();
            foreach (var r in rules.Where(Ok))
            {
                list.RemoveAll(x => string.Equals(x.Word, r.Word, StringComparison.OrdinalIgnoreCase));   // the newest rule for a word wins
                list.Add(r);
            }
            Set(list);
            Save();
        }
        Changed?.Invoke();
    }

    public void Remove(PersonalRule rule)
    {
        lock (_lock)
        {
            Set(_rules.Where(r => r != rule).ToList());
            Save();
        }
        Changed?.Invoke();
    }

    private static bool Ok(PersonalRule r) =>
        r.Word is { Length: > 0 and <= 64 } && !r.Word.Any(char.IsControl)
        && (r.Kind == PersonalRule.Keep || (r.Kind == PersonalRule.Fix && r.Meant is { Length: > 0 and <= 64 } m && !m.Any(char.IsControl)));

    private void Set(List<PersonalRule> rules)
    {
        rules = rules.Where(Ok).ToList();
        _rules = rules;
        Volatile.Write(ref _fixes, rules.Where(r => r.Kind == PersonalRule.Fix)
            .GroupBy(r => r.Word, StringComparer.OrdinalIgnoreCase).ToFrozenDictionary(g => g.Key, g => g.Last().Meant!, StringComparer.OrdinalIgnoreCase));
        Volatile.Write(ref _keeps, rules.Where(r => r.Kind == PersonalRule.Keep).Select(r => r.Word).ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_rules, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The rules that would teach the app to write <paramref name="wanted"/> where it wrote <paramref name="wrote"/>,
    /// word by word (<paramref name="isWord"/>: the dictionary, the personal dictionary). A typo it left ("teh" →
    /// "the") becomes a fix; a word of the user's it changed ("gonna" made "going to") becomes a keep. Where both are real
    /// words ("form" / "from") nothing is suggested: whether it's right depends on the sentence, so it's a bug to report,
    /// not a rule. A changed capital ("iphone" → "iPhone") is a fix.
    /// </summary>
    public static IReadOnlyList<PersonalRule> Suggest(string wrote, string wanted, Func<string, bool> isWord)
    {
        var a = Words(wrote);
        var b = Words(wanted);
        var rules = new List<PersonalRule>();
        foreach (var (w, u) in Changes(a, b))
        {
            if (w.Length == 0 && u.Length == 0) continue;
            if (string.Equals(w, u, StringComparison.Ordinal)) continue;
            bool wordW = w.Length > 0 && !w.Contains(' ') && isWord(w), wordU = u.Length > 0 && !u.Contains(' ') && isWord(u);
            if (w.Length > 0 && string.Equals(w, u, StringComparison.OrdinalIgnoreCase)) rules.Add(new(PersonalRule.Fix, w, u));   // capitals
            else if (w.Length > 0 && !w.Contains(' ') && !wordW && u.Length > 0) rules.Add(new(PersonalRule.Fix, w, u));   // a typo left as typed
            else if (u.Length > 0 && !u.Contains(' ') && (!wordU || w.Contains(' '))) rules.Add(new(PersonalRule.Keep, u));   // the user's own word, changed
        }
        return rules.DistinctBy(r => r.Word.ToLowerInvariant()).ToList();
    }

    private static string[] Words(string s) =>
        s.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', ';', ':', '!', '?', '"', '“', '”', '(', ')', '[', ']'))
            .Where(w => w.Length > 0).ToArray();

    /// <summary>
    /// The places the two word lists differ (by the longest common run of words), as (wrote, wanted) with several words
    /// joined by a space; a word only on one side pairs with "".
    /// </summary>
    private static IEnumerable<(string Wrote, string Wanted)> Changes(string[] a, string[] b)
    {
        var l = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
            for (int j = b.Length - 1; j >= 0; j--)
                l[i, j] = string.Equals(a[i], b[j], StringComparison.Ordinal) ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
        int x = 0, y = 0;
        var da = new List<string>();
        var db = new List<string>();
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && string.Equals(a[x], b[y], StringComparison.Ordinal))
            {
                foreach (var c in Flush()) yield return c;
                x++; y++;
            }
            else if (y >= b.Length || (x < a.Length && l[x + 1, y] >= l[x, y + 1])) da.Add(a[x++]);
            else db.Add(b[y++]);
        }
        foreach (var c in Flush()) yield return c;

        IEnumerable<(string, string)> Flush()
        {
            if (da.Count == 0 && db.Count == 0) yield break;
            if (da.Count == db.Count) for (int k = 0; k < da.Count; k++) yield return (da[k], db[k]);
            else yield return (string.Join(' ', da), string.Join(' ', db));
            da.Clear(); db.Clear();
        }
    }
}
