namespace GlobalAutocorrect.Core.Instant;

/// <summary>
/// D231 (GitHub's E2E: the app's peak memory rose from about 210 MB to 360 MB with D220): a suggester loaded only when it
/// is first asked. The Spanish one (57 MB of managed memory, about 150 MB of the process) is needed only once the user
/// types Spanish; most never do. The first ask starts the load in the background and answers nothing, so no key ever waits
/// for it; the instant layer gives no suggestion for that word (the AI still looks at it), and later asks are answered.
/// </summary>
/// <remarks>
/// D244 (GitHub's lag test: one key 107-119 ms late, a 243 ms collection pause in the same minute as the load): building
/// it makes tens of megabytes of objects at once, and the collections that follow hold every key (the keyboard hook runs
/// in this process). The first ask comes from a Spanish word, so the load always ran while the user typed. It now waits
/// until no key has come for <see cref="Learning.Tunables.LoadQuietMs"/> (<see cref="Quiet"/>, at most a minute), and the
/// app starts it at the first quiet moment after start for a language the user added (<see cref="Warm"/>).
/// </remarks>
public sealed class LazySuggester(Func<ISuggester?> load, Action<string>? diagnose = null) : ISuggester
{
    private ISuggester? _loaded;
    private int _state;   // 0 not started, 1 loading, 2 done (or failed)

    /// <summary>D244: true while the user isn't typing (set by the app: no key for a while). Null: load at once.</summary>
    public static Func<bool>? Quiet { get; set; }

    /// <summary>D244: this suggester's own test of quiet (tests); null: <see cref="Quiet"/>.</summary>
    public Func<bool>? QuietHere { get; init; }

    /// <summary>D244: the longest a load waits for a pause in the typing.</summary>
    public const int MaxQuietWaitMs = 60_000;

    public bool Loaded => Volatile.Read(ref _state) == 2 && _loaded is not null;

    /// <summary>D244: starts the load (once the user pauses), before anything asks.</summary>
    public void Warm() => Start("ahead of use");

    public IReadOnlyList<SpellSuggestion> Lookup(string word, int max = 3)
    {
        if (Volatile.Read(ref _state) == 2) return _loaded?.Lookup(word, max) ?? [];
        Start("on first use");
        return [];
    }

    private void Start(string why)
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) == 0)
        {
            Task.Run(() =>
            {
                long until = Environment.TickCount64 + MaxQuietWaitMs;
                while ((QuietHere ?? Quiet) is { } quiet && !quiet() && Environment.TickCount64 < until) Thread.Sleep(100);
                try { _loaded = load(); diagnose?.Invoke($"suggester: loaded {why} (D231, D244) ok={_loaded is not null}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException) { diagnose?.Invoke("suggester: not loaded (D231)"); }
                finally { Volatile.Write(ref _state, 2); }
            });
        }
    }

    /// <summary>For tests: waits for a load that has started.</summary>
    public bool WaitLoaded(int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Volatile.Read(ref _state) == 1 && Environment.TickCount64 < until) Thread.Sleep(10);
        return Loaded;
    }
}
