namespace GlobalAutocorrect.Core.Instant;

/// <summary>
/// D231 (GitHub's E2E: the app's peak memory rose from about 210 MB to 360 MB with D220): a suggester loaded only when it
/// is first asked. The Spanish one (57 MB of managed memory, about 150 MB of the process) is needed only once the user
/// types Spanish; most never do. The first ask starts the load in the background and answers nothing, so no key ever waits
/// for it; the instant layer gives no suggestion for that word (the AI still looks at it), and later asks are answered.
/// </summary>
public sealed class LazySuggester(Func<ISuggester?> load, Action<string>? diagnose = null) : ISuggester
{
    private ISuggester? _loaded;
    private int _state;   // 0 not started, 1 loading, 2 done (or failed)

    public bool Loaded => Volatile.Read(ref _state) == 2 && _loaded is not null;

    public IReadOnlyList<SpellSuggestion> Lookup(string word, int max = 3)
    {
        if (Volatile.Read(ref _state) == 2) return _loaded?.Lookup(word, max) ?? [];
        if (Interlocked.CompareExchange(ref _state, 1, 0) == 0)
        {
            Task.Run(() =>
            {
                try { _loaded = load(); diagnose?.Invoke($"suggester: loaded on first use (D231) ok={_loaded is not null}"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException) { diagnose?.Invoke("suggester: not loaded (D231)"); }
                finally { Volatile.Write(ref _state, 2); }
            });
        }
        return [];
    }

    /// <summary>For tests: waits for a load that has started.</summary>
    public bool WaitLoaded(int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Volatile.Read(ref _state) == 1 && Environment.TickCount64 < until) Thread.Sleep(10);
        return Loaded;
    }
}
