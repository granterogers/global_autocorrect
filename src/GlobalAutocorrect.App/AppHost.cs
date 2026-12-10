using System.IO;
using System.Text.Json;
using GlobalAutocorrect.Core.Ai;
using GlobalAutocorrect.Core.Dictionary;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Health;
using GlobalAutocorrect.Core.Instant;
using GlobalAutocorrect.Core.Learning;
using System.Net.Http;
using GlobalAutocorrect.Core.Prediction;
using GlobalAutocorrect.Core.Session;
using GlobalAutocorrect.Core.Settings;
using GlobalAutocorrect.Core.Telemetry;
using GlobalAutocorrect.Core.Text;
using GlobalAutocorrect.Llm;
using GlobalAutocorrect.Windows.Hotkeys;
using GlobalAutocorrect.Windows.Input;
using GlobalAutocorrect.Windows.Targets;
using GlobalAutocorrect.Windows.Uia;
using Path = System.IO.Path;

namespace GlobalAutocorrect.App;

/// <summary>
/// Builds and owns Feature A at runtime (10.4): hook → engine loop → UIA target, the model runtime, shortcuts and
/// housekeeping. The UI (tray, settings) talks to the app only through this class.
/// </summary>
public sealed class AppHost : IAsyncDisposable
{
    /// <summary>All user data (8.6). GA_DATA_DIR overrides it so E2E runs never touch the user's own settings or dictionary.</summary>
    public static string DataDir { get; } = Environment.GetEnvironmentVariable("GA_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlobalAutocorrect");
    public static string CacheDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlobalAutocorrect", "cache");
    public static string AssetsDir { get; } = Path.Combine(AppContext.BaseDirectory, "assets");

    /// <summary>
    /// One line per problem worth explaining later (a failed verify): app name, kind, character codes. Never typed text
    /// (8.6). Kept small: the file is cut in half past 256 KB.
    /// </summary>
    /// <summary>
    /// D225 (user: "sometimes my key strokes are delayed, like there is a lag... this sw should be as invisible as
    /// possible"): any wait of the user's keys past <c>Perf.LagMs</c> goes in the diagnostics log with the program and the
    /// app's own state (GC pause, CPU), so felt lag can be traced to its cause. Numbers and the program's name only (8.6).
    /// </summary>
    private void NoteLag(string stage, double ms)
    {
        if (ms < GlobalAutocorrect.Core.Learning.Tunables.PerfLagMs.Int) return;
        string app = Target?.LastSnapshot?.ProcessName ?? "?";
        double gcMs = GC.GetTotalPauseDuration().TotalMilliseconds;
        string line = $"lag: {stage} {ms:F0} ms app={app} gcPauseTotalMs={gcMs:F0} gen2={GC.CollectionCount(2)} (D225, numbers only)";
        ThreadPool.QueueUserWorkItem(_ => Diagnose(line));   // never the file write on the hook's or the engine's thread
    }

    public static void Diagnose(string line)
    {
        Recent.Add(line);   // D126
        // One writer at a time: lines come from background tasks, and a collision used to drop a line silently.
        lock (DiagnoseLock)
        try
        {
            string path = Path.Combine(DataDir, "diagnostics.log");
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
            {
                var keep = File.ReadAllLines(path);
                File.WriteAllLines(path, keep[(keep.Length / 2)..]);
            }
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static readonly Lock DiagnoseLock = new();

    /// <summary>D126: the last 90 s of what the app did (no text), saved when the user presses the report shortcut.</summary>
    public static Core.Telemetry.RecentEvents Recent { get; } = new(() => Environment.TickCount64);

    /// <summary>
    /// D126, user request "catch potential bugs … so much weird stuff happens during the day": the report shortcut saves
    /// the last 90 s of events to reports/report-&lt;time&gt;.txt (reasons, counts, positions; never text, 8.6), so a
    /// screenshot of something that went wrong can be matched to exactly what the app did just before.
    /// </summary>
    public string? SaveReport()
    {
        try
        {
            string dir = Path.Combine(DataDir, "reports");
            Directory.CreateDirectory(dir);
            foreach (var old in new DirectoryInfo(dir).GetFiles("report-*.txt").OrderByDescending(f => f.Name).Skip(49)) old.Delete();
            var lines = Recent.Snapshot();
            string name = $"report-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
            var header = new[]
            {
                $"Global Autocorrect {typeof(AppHost).Assembly.GetName().Version} report, {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"app in front: {Target?.LastSnapshot?.ProcessName ?? "?"} (framework {Target?.LastSnapshot?.FrameworkId ?? "?"}); events in the last 90 s: {lines.Count}",
                "No typed text is in this file (8.6): reasons, counts and positions only.",
                "",
            };
            File.WriteAllLines(Path.Combine(dir, name), header.Concat(lines));
            Diagnose($"report: the user marked a problem; {lines.Count} events saved to reports/{name} (D126)");
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    // ---- D236: "Report a problem" ----

    /// <summary>D236: the report shortcut was pressed: the app opens "Report a problem".</summary>
    public event Action? ReportRequested;

    /// <summary>D236: the rules the user taught this PC (my-rules.json), used by every layer at once.</summary>
    public Core.Feedback.PersonalRules Rules { get; private set; } = Core.Feedback.PersonalRules.Active;

    /// <summary>D236: bug reports the user chose to send, waiting for the relay.</summary>
    public Core.Feedback.BugOutbox Outbox => _outbox ??= new Core.Feedback.BugOutbox(Path.Combine(DataDir, "outbox"));
    private Core.Feedback.BugOutbox? _outbox;
    private string? _reportUrl;
    private readonly HttpClient _reportHttp = new() { Timeout = TimeSpan.FromSeconds(60) };
    private int _sendingReports;

    /// <summary>D236: the program the user was last typing in (before the report window took the focus).</summary>
    public string? LastProgram => Target?.LastSnapshot?.ProcessName;

    /// <summary>D236: the dictionaries' view of a word, for turning "wrote / wanted" into rules.</summary>
    public bool IsKnownWord(string w) => (_speller?.IsValid(w) ?? false) || Dictionary.Contains(w);

    /// <summary>D236: what the app did in the last 90 seconds (D126; never text).</summary>
    public IReadOnlyList<string> RecentEvents() => Recent.Snapshot();

    /// <summary>D236: queues a report the user chose to send, and sends what waits if the relay is set.</summary>
    public void SendReport(Core.Feedback.BugReport report)
    {
        Outbox.Add(report);
        Diagnose($"report: a bug report was queued to send, {report.RecentEvents.Count} events, screenshot={(report.ScreenshotPng is not null ? "yes" : "no")} (D236)");
        _ = SendReportsAsync();
    }

    /// <summary>D236: sends the outbox to the brain's relay address, one run at a time; quietly retried later if it fails.</summary>
    public async Task SendReportsAsync()
    {
        if (_reportUrl is null || !Uri.TryCreate(_reportUrl, UriKind.Absolute, out var relay)) return;
        if (Interlocked.Exchange(ref _sendingReports, 1) == 1) return;
        try
        {
            int sent = await Outbox.SendAsync(relay, _reportHttp, CancellationToken.None).ConfigureAwait(false);
            if (sent > 0) Diagnose($"report: {sent} bug reports sent (D236)");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { Diagnose($"report: sending waits ({e.GetType().Name}, D236)"); }
        finally { Volatile.Write(ref _sendingReports, 0); }
    }

    /// <summary>
    /// D244: the suggesters of the languages the user added, loaded at the first quiet moment (not at their first word,
    /// which is always mid-typing). A language not added keeps loading only if it is ever corrected (D231).
    /// </summary>
    private void WarmAddedLanguages()
    {
        if (!Core.Learning.Tunables.LoadWarmLanguages.On) return;
        if (Settings.Corrects("es") && _suggesterEs is LazySuggester es) es.Warm();
        foreach (var p in _packs)
            if (p.Suggester is LazySuggester lazy) lazy.Warm();
    }

    private int _mismatchLines;
    private int _dropLines;   // D91
    private int _writeLines;   // D151
    private Diagnostics.PerfSampler? _perf;   // D94

    /// <summary>D64: timings.json, typical and slowest-5% duration of each stage since the app started. Durations only.</summary>
    private void SaveTimings()
    {
        var snapshot = _counters.Timings.Snapshot();
        if (snapshot.Count == 0) return;
        try { File.WriteAllText(Path.Combine(DataDir, "timings.json"), _counters.Timings.ToJson()); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Codes(string s) => string.Join(' ', s.Take(24).Select(c => $"{(int)c:X4}"));
    private NgramModel? _ngram;
    private readonly SettingsStore _store = new(Path.Combine(DataDir, "settings.json"));
    private readonly Counters _counters = new();
    private readonly DailyCounts _daily = new(Path.Combine(DataDir, "counters.json"));
    private KeyboardHook? _hook;
    private EngineLoop? _loop;
    private UiaWorker? _uia;
    private FocusTracker? _focus;
    private HotkeyManager? _hotkeys;
    private LlmRuntime? _llm;
    private EarlyReload? _reload;
    private Timer? _maintenance;
    private ISpellChecker? _speller;
    private ISuggester? _suggester;
    private ISpellChecker? _spellerEs;   // D220
    private ISuggester? _suggesterEs;
    private List<LanguagePack> _packs = [];   // D235: the language packs the user added, loaded
    private readonly Dictionary<string, LanguagePack> _loadedPacks = new(StringComparer.Ordinal);
    private readonly HttpClient _packHttp = new() { Timeout = TimeSpan.FromMinutes(2) };

    /// <summary>D235: language packs, downloaded when a language is added in Settings (11.4: kept in the cache).</summary>
    public LanguagePacks Packs => _packStore ??= new LanguagePacks(Path.Combine(CacheDir, "languages"), FetchPackAsync);
    private LanguagePacks? _packStore;

    public bool LanguageInstalled(string code) => code == "es" ? _spellerEs is not null : Packs.IsInstalled(code);

    public Task InstallLanguageAsync(string code, CancellationToken ct) => code == "es" ? Task.CompletedTask : Packs.InstallAsync(code, ct);

    private async Task<byte[]> FetchPackAsync(Uri url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new System.Net.Http.Headers.ProductInfoHeaderValue("GlobalAutocorrect", "1"));
        using var response = await _packHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > LanguagePacks.MaxPackBytes) throw new InvalidDataException("Pack too large.");
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    /// <summary>D235: the packs for the languages in settings, loaded off the UI thread (each once).</summary>
    private async Task<List<LanguagePack>> LoadPacksAsync()
    {
        var codes = (Settings.Languages ?? []).Where(c => c is not ("en" or "es")).Distinct().ToArray();
        var english = _speller!;
        var missing = codes.Where(c => !_loadedPacks.ContainsKey(c)).ToArray();
        var loaded = await Task.Run(() => missing.Select(c => Packs.Load(c, english, Diagnose)).OfType<LanguagePack>().ToList());
        foreach (var p in loaded) _loadedPacks[p.Code] = p;
        return codes.Where(_loadedPacks.ContainsKey).Select(c => _loadedPacks[c]).ToList();
    }

    public AppSettings Settings { get; private set; } = new();
    public PersonalDictionary Dictionary { get; } = new(Path.Combine(DataDir, "dictionary.txt"));
    public UiaTextTarget? Target { get; private set; }
    public bool Paused => Settings.Paused;
    public ServerState ModelState => _llm?.Host.State ?? ServerState.Stopped;
    public ServerInfo? ModelInfo => _llm?.Host.Info;
    public double TypicalLatencyMs { get; private set; }
    public long CorrectionsToday => _daily.CorrectionsToday(_counters);
    public Counters Counters => _counters;

    // Feature B (7.x) and the overlays (4.7, 7.6).
    public UserHistory History { get; } = new(Path.Combine(DataDir, "history.txt"));

    /// <summary>D142: the phrases the user repeats, kept encrypted for this Windows user only (phrases.dat).</summary>
    public PhraseMemory Phrases { get; } = new(() => DateOnly.FromDateTime(DateTime.Now));

    private static string PhrasesPath => Path.Combine(DataDir, "phrases.dat");

    private void LoadPhrases()
    {
        try
        {
            if (!File.Exists(PhrasesPath)) return;
            if (Windows.Security.UserOnlyCrypto.Unprotect(File.ReadAllBytes(PhrasesPath)) is { } plain) Phrases.Load(plain);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }   // start afresh
    }

    /// <summary>D142: saved only when the kept list changed; written whole and then swapped in, never half a file.</summary>
    public void SavePhrases(bool force = false)
    {
        if (!force && !Phrases.Dirty) return;
        try
        {
            string tmp = PhrasesPath + ".tmp";
            File.WriteAllBytes(tmp, Windows.Security.UserOnlyCrypto.Protect(Phrases.Save()));
            File.Move(tmp, PhrasesPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>D81: per program, how fixes went (counts only), and so how carefully to write there.</summary>
    public AppHealth Health { get; } = new(Path.Combine(DataDir, "apphealth.json"));

    /// <summary>D84: changes that were mistakes (fingerprints only), never made again.</summary>
    public MistakeMemory Mistakes { get; } = new(Path.Combine(DataDir, "mistakes.json"));
    public Predictor? Predictor { get; private set; }
    public UiaWorker? Uia => _uia;
    public KeyboardHook? Hook => _hook;

    /// <summary>D97: how long reads take per program; where they are slow the app does less.</summary>
    public Core.Telemetry.ReadCost ReadCost { get; } = new();
    public event Action? SuggestionAcceptedByTab;


    /// <summary>Types the accepted suggestion as our own input, on the engine thread (7.4).</summary>
    /// <param name="typed">D80: called once the text is in the field, so the next word can be guessed straight away.</param>
    public void AcceptSuggestion(string completion, Action? typed = null) =>
        _loop?.Post(e =>
        {
            bool done = e.InsertAtCaret(completion);
            Windows.Input.EnterGate.CompletionIn();   // D255: the keys typed after Tab go now, behind the completion
            if (done) typed?.Invoke();
        });

    /// <summary>Paused/resumed, model loaded or unloaded: the tray and Home page refresh.</summary>
    public event Action? StateChanged;
    /// <summary>A shortcut was pressed but couldn't act (e.g. undo in another field, D9). Plain-language message.</summary>
    public event Action<string>? Notice;
    /// <summary>D227, D239: correction was paused or resumed, by any means; true when it is now paused. Any thread.</summary>
    public event Action<bool>? PauseChanged;

    /// <summary>Shows a tray notification (D58: an update is available).</summary>
    public void ShowNotice(string message) => Notice?.Invoke(message);

    /// <summary>D201: every notice the tray shows is also in the diagnostics log (the app's own words, never typed text):
    /// in screen tests, something took focus from the field moments after the app started.</summary>
    private void Say(string message) { Diagnose($"notice: {message}"); Notice?.Invoke(message); }
    public event Action<GlobalAutocorrect.Core.Write.CorrectionNotice>? Corrected;
    public event Action<KeyInput>? KeyProcessed;

    /// <summary>
    /// D159: the model's next pieces of text for a suggestion, waiting at most <see cref="Tunables.PredictModelTimeoutMs"/>
    /// (called off the UI thread). Null if the model is off, busy or slow: the word list decides then.
    /// </summary>
    private IReadOnlyList<GlobalAutocorrect.Core.Ai.TokenChance>? ModelNext(string prompt)
    {
        if (_llm is not { } llm || Settings.Paused) return null;
        try
        {
            using var cts = new CancellationTokenSource(Tunables.PredictModelTimeoutMs.Int);
            return llm.NextAsync(prompt, 100, cts.Token).WaitAsync(cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutException or GlobalAutocorrect.Llm.LlmUnavailableException)
        {
            return null;
        }
    }

    /// <summary>D158: see <see cref="EngineLoop.TypedTail"/>; only from a <see cref="KeyProcessed"/> handler.</summary>
    public char? TypedTail => _loop?.TypedTail;

    public async Task StartAsync()
    {
        _ui = SynchronizationContext.Current;
        Directory.CreateDirectory(DataDir);
        Settings = _store.Load();
        Dictionary.AutoLearnEnabled = Settings.AutoLearnWords;

        // D220, alongside. D231: the Spanish suggester (most of Spanish's memory) loads when Spanish is first corrected.
        var spanish = Task.Run(() => (HunspellSpellChecker.SpanishFromAssets(AssetsDir),
            Core.Learning.Tunables.LangSpanishOnDemand.On
                ? (File.Exists(Path.Combine(AssetsDir, "freq_es.txt")) ? new LazySuggester(() => SymSpellSuggester.SpanishFromAssets(AssetsDir), Diagnose) : null)
                : (ISuggester?)SymSpellSuggester.SpanishFromAssets(AssetsDir)));
        _speller = HunspellSpellChecker.FromAssets(AssetsDir);
        _suggester = SymSpellSuggester.FromAssets(AssetsDir);
        try { (_spellerEs, _suggesterEs) = await spanish; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException) { Diagnose("Spanish: dictionary not loaded (D220)"); }
        _packs = await LoadPacksAsync();   // D235
        _ngram = NgramModel.FromAssets(AssetsDir);
        LoadPhrases();   // D142
        Rules = new Core.Feedback.PersonalRules(Path.Combine(DataDir, "my-rules.json"));   // D236
        Core.Feedback.PersonalRules.Active = Rules;
        Phrases.Enabled = Settings.LearnPhrases;
        Predictor = new Predictor(_ngram, History) { Enabled = Settings.PredictionEnabled, MinNextShare = Settings.NextWordShare, Phrases = Phrases };   // D80, D142
        Predictor.ModelNext = ModelNext;   // D159: the model's reading of the sentence, within its time limit
        Health.Load();     // D81: this PC's counts; what was learned elsewhere comes from the brain (D102)
        Mistakes.Load();   // D84: this PC's mistakes; those shared by other PCs come from the brain (D102)
        _brain = new BrainMonitor(Path.Combine(DataDir, "brain.json"), Path.Combine(AssetsDir, "brain.json"), FetchBrainAsync,
            () => Settings.CheckForUpdates && Environment.GetEnvironmentVariable("GA_E2E") != "1", Diagnose);
        UseBrain(_brain.LoadLocal());
        _brain.Changed += b =>
        {
            UseBrain(b);
            if (_ui is not null) _ui.Post(_ => RetuneEngine(), null);
            else RetuneEngine();
        };

        string build = JsonDocument.Parse(File.ReadAllText(Path.Combine(AssetsDir, "manifest.json"))).RootElement.GetProperty("llama").GetProperty("build").GetString()!;
        var host = new LlamaServerHost(new ServerOptions(
            // D106: run as GlobalAutocorrect-AI.exe, so Windows shows the model server as part of this app.
            Models.ModelDownloader.Labelled(Path.Combine(CacheDir, "llama", build, "cuda", "llama-server.exe"), gpu: true),
            Path.Combine(CacheDir, "models", Settings.Model),
            Models.ModelDownloader.Labelled(Path.Combine(CacheDir, "llama", build, "cpu", "llama-server.exe"), gpu: false),
            CpuModelPath: Path.Combine(CacheDir, "models", Settings.FallbackModel),
            ExtraArgs: ServerFlags.LookupDecoding));   // D56
        _llm = new LlmRuntime(host, SystemClock.Instance, CurrentPrompt, () => _brainPromptEs ?? PromptTemplate.Spanish) { IdleUnloadMinutes = Settings.IdleUnloadMinutes };   // D111, D220

        _uia = new UiaWorker();
        Target = new UiaTextTarget(_uia, TargetGate.Create(new AppExclusions(Settings.ExcludedApps ?? AppExclusions.Defaults)), Diagnose, _counters.Timings) { Cost = ReadCost, KeySeq = () => _hook?.LatestKeySeq ?? -1, ModifiersDown = () => _hook?.ModifiersDown ?? false };   // D97, D122
        ReadCost.Changed += (app, light, p90) =>
        {
            Diagnose($"adapt: app={app} {(light ? "light" : "normal")} readP90={p90:0} (D97, no text)");
            StateChanged?.Invoke();
        };
        // D97: the hook thread is managed; avoid blocking full collections while the user types (keys wait on the hook).
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        _hook = new KeyboardHook(untaggedInjectedIsPhysical: Environment.GetEnvironmentVariable("GA_E2E") == "1");
        _hook.Start();
        // D244: a language's suggester is built only while the user isn't typing (its collections would hold their keys).
        LazySuggester.Quiet = () => Core.Learning.Tunables.LoadQuietMs.Int <= 0 || _hook is not { } h
            || SystemClock.Instance.NowMs - h.LastKeyAtMs >= Core.Learning.Tunables.LoadQuietMs.Int;
        WarmAddedLanguages();

        _loop = new EngineLoop(BuildEngine(), _hook) { Timings = _counters.Timings, Lagged = NoteLag };   // D94, D225
        _loop.SuggestionAccepted += () => SuggestionAcceptedByTab?.Invoke();
        // D67: after an idle unload, start reloading as soon as focus lands in a field the app corrects, or on the first key.
        _reload = new EarlyReload(_llm, SystemClock.Instance, () => Settings.Paused, UiaTextTarget.OwnWindowInForeground,
            () => Target?.FocusIsCorrectable() == true, _counters.Timings);
        _llm.Loaded += _ => StateChanged?.Invoke();   // a reload between maintenance passes: the tray and Home page refresh
        _loop.KeyProcessed += k =>
        {
            // 5.6.b: reload on the next keystroke, in the background. Never under a mock model (E2E): that started real
            // servers the tests then orphaned.
            if (k.Kind == KeyKind.Char && !MockedModel) _reload.OnKey();
            KeyProcessed?.Invoke(k);
        };
        Corrected += n => { if (n.Layer == GlobalAutocorrect.Core.Write.Layer.Ai) _reload.OnAiFix(); };   // D67 timing
        _loop.Post(e => e.SetTarget(Target));
        _loop.Start();

        _focus = new FocusTracker(_uia);
        if (Environment.GetEnvironmentVariable("GA_E2E") == "1") _focus.Trace += Diagnose;   // D71: screen tests only
        if (Environment.GetEnvironmentVariable("GA_E2E") == "1") GlobalAutocorrect.Windows.Input.WriteFence.Trace = Diagnose;   // D115: screen tests only
        GlobalAutocorrect.Windows.Input.EnterGate.Diagnose = Diagnose;   // D154: numbers only
        // D216: how long the user's keys ever wait behind the app (a hold for a fix, Enter for a fix): numbers only.
        GlobalAutocorrect.Windows.Input.EnterGate.Measured = (n, ms) => { _counters.Timings.Record(n, ms); NoteLag(n, ms); };
        GlobalAutocorrect.Windows.Input.KeyHold.Measured = (n, ms) => { _counters.Timings.Record(n, ms); NoteLag(n, ms); };
        // D166: suggestions wait on the model (up to Predict.ModelTimeoutMs) and UI Automation calls block too; with the
        // pool's default of one thread per core, a burst of them left timers and other work waiting seconds for a thread
        // (the pool adds about one a second). A floor of 32 threads keeps them answered at once.
        ThreadPool.GetMinThreads(out int workers, out int io);
        ThreadPool.SetMinThreads(Math.Max(workers, 32), io);
        _focus.FocusChanged += _ =>
        {
            _loop.Feed(new KeyInput(KeyKind.FocusChange, '\0', _hook.LatestKeySeq, SystemClock.Instance.NowMs));
            if (!MockedModel) _reload.OnFocusChanged();   // D67
        };

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += OnHotkey;
        RegisterShortcuts();

        _daily.Load();
        // E2E reads desyncs from counters.json before checking text (11.3.d), so save it every second there.
        var every = Environment.GetEnvironmentVariable("GA_E2E") == "1" ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(5);
        _maintenance = new Timer(_ => _ = MaintainAsync(), null, every, every);
        if (!Settings.Paused && !MockedModel) _ = _llm.StartAsync().ContinueWith(_ => StateChanged?.Invoke(), TaskScheduler.Default);
        _brain.Start(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(Brain.CheckEveryMinutes));   // D102
        await Task.CompletedTask;
    }

    // ---- D102: the brain, downloaded and applied while running -------------------------------------------------------

    private BrainMonitor? _brain;
    private IReadOnlyDictionary<string, double>? _tuning;
    private PromptTemplate? _brainPrompt;
    private PromptTemplate? _brainPromptEs;   // D220

    /// <summary>D111: a prompt file the user chose in Settings, else the brain's, else the built-in one. Read before every request.</summary>
    private PromptTemplate CurrentPrompt() =>
        !string.IsNullOrWhiteSpace(Settings.PromptFile) && File.Exists(Settings.PromptFile)
            ? PromptTemplate.LoadOrDefault(Settings.PromptFile)
            : _brainPrompt ?? PromptTemplate.Default;
    private readonly HttpClient _brainHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>When the brain in use was last changed (shown on the About page).</summary>
    public DateTimeOffset? BrainUpdated => _brain?.Current.UpdatedAt is { } d && d != DateTimeOffset.MinValue ? d : null;

    /// <summary>D103: this PC's random id in the brain (written by scripts/publish-learning.ps1), or null if it never published.</summary>
    private static string? InstallId()
    {
        try
        {
            string path = Path.Combine(DataDir, "install-id");
            string? id = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            return Brain.IsPcId(id) ? id : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// D249 (the lag test on a busy PC: one key 207 ms late, a 206 ms collection in the app's log): a collection holds the
    /// hook thread, and the thread doing it ran at normal priority, sharing the CPU with whatever kept the PC busy. The
    /// app's threads go ahead of normal-priority work; it uses about 2% of a core, so nothing else waits on it.
    /// </summary>
    private static void UsePriority()
    {
        try
        {
            System.Diagnostics.Process.GetCurrentProcess().PriorityClass = Tunables.PerfAboveNormalPriority.On
                ? System.Diagnostics.ProcessPriorityClass.AboveNormal : System.Diagnostics.ProcessPriorityClass.Normal;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private void UseBrain(BrainFile b)
    {
        // D103: only what other PCs learnt: this PC's own lessons are already in its local counts.
        Health.UseShipped(Brain.LearntElsewhere(b, InstallId(), DateOnly.FromDateTime(DateTime.Now)), b.Write);
        Mistakes.UseShipped(b.Mistakes.Keys);
        _tuning = b.Tuning;
        Tunables.Apply(b.Tuning);   // D155: read where they're used, so they take effect at once
        WordLists.Apply(b.Words);   // D175: the word lists, the same way
        UsePriority();   // D249
        _brainPrompt = b.Prompt?.ToTemplate();   // D111
        _brainPromptEs = b.PromptSpanish?.ToTemplate();   // D220
        _reportUrl = b.ReportUrl;   // D236
        if (_reportUrl is not null && Outbox.Waiting > 0) _ = SendReportsAsync();
    }

    /// <summary>The engine is rebuilt only when the brain changed a value it runs with; on the UI thread, like a settings change.</summary>
    private void RetuneEngine()
    {
        if (_loop is null) return;
        if (Settings.ToEngineOptions(Brain.Tune(new EngineOptions(), _tuning)) != _engineOptions) _loop.Replace(BuildEngine());
        StateChanged?.Invoke();
    }

    private async Task<BrainDownload?> FetchBrainAsync(string? etag, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Brain.Url);
            request.Headers.UserAgent.Add(new System.Net.Http.Headers.ProductInfoHeaderValue("GlobalAutocorrect", "1"));
            if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            using var response = await _brainHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified) return new BrainDownload(true, null, etag);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > Brain.MaxBytes) return null;
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new BrainDownload(false, body, response.Headers.ETag?.Tag);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { return null; }
    }

    /// <summary>
    /// E2E only (11.1.d): with GA_E2E=1, GA_E2E_LLM_URL points the app at a mock model server on loopback instead of
    /// starting llama-server. The client still refuses anything that isn't loopback (3.3).
    /// </summary>
    private ILlmClient? ModelClient()
    {
        string? mock = Environment.GetEnvironmentVariable("GA_E2E") == "1" ? Environment.GetEnvironmentVariable("GA_E2E_LLM_URL") : null;
        return mock is null ? _llm : (_mockClient ??= new LlamaServerClient(new Uri(mock), PromptTemplate.Default) { SpanishPrompt = PromptTemplate.Spanish });   // D220
    }

    private LlamaServerClient? _mockClient;

    private static bool MockedModel =>
        Environment.GetEnvironmentVariable("GA_E2E") == "1" && Environment.GetEnvironmentVariable("GA_E2E_LLM_URL") is not null;

    /// <summary>D57: the app the field being learnt from belongs to (the engine has just read it), or null.</summary>
    private string? CurrentApp => Target?.LastSnapshot?.ProcessName;

    private CorrectionEngine BuildEngine()
    {
        _engineOptions = Settings.ToEngineOptions(Brain.Tune(new EngineOptions(), _tuning));   // D102
        var engine = new CorrectionEngine(_engineOptions, new EngineDeps(
            SystemClock.Instance, _hook!, _speller!, _suggester!, ModelClient(),
            Dictionary.Contains, Dictionary.Add, _counters,
            ObserveWord: w => History.Observe(w, CurrentApp),  // 7.3, gated in the engine (8.3); per app, D57
            NoteUnrecognised: Dictionary.NoteUnrecognised,     // 8.5
            ObservePhrase: (a, b, w) => History.ObservePhrase(a, b, w, CurrentApp),   // D40, D57
            PairCount: _ngram is null ? null : _ngram.PairCount,    // D37, D38
            WordCount: _ngram is null ? null : _ngram.CountOf,      // D37
            PhraseWord: w => { if (w is null) Phrases.Break(); else Phrases.Word(w); },   // D142
            SpanishSpeller: _spellerEs, SpanishSuggester: _suggesterEs,   // D220
            Languages: _packs))   // D235
        { Paused = Settings.Paused, Health = Health, Mistakes = Mistakes };   // D81, D84
        engine.Corrected += n => Corrected?.Invoke(n);
        // D126: every fix written, for the report shortcut: how and how far, never what (8.6).
        engine.Corrected += n => Recent.Add($"wrote: app={Target?.LastSnapshot?.ProcessName ?? "?"} {n.Layer} dist={n.CaretDistance} replacedLen={n.Original.Length} newLen={n.Replacement.Length} retype={n.Retyped}");
        engine.Session.Restarted += reason => Recent.Add($"session: restart {reason}");
        engine.Stuck += app => Diagnose($"stuck: app={app} (gave up on the field for this session, D81)");
        engine.LearntFromMistake += kind => Diagnose($"mistake: {kind} app={Target?.LastSnapshot?.ProcessName ?? "?"} (D84, no text)");
        // D76: in normal use too, how the field differed from what was typed: kinds of character and lengths, never text
        // (8.6), at most 500 lines a run. Intercom disagreed 83 times in an afternoon; this says how.
        engine.Mismatch += d =>
        {
            if (Interlocked.Increment(ref _mismatchLines) <= 500) Diagnose($"mismatch: app={Target?.LastSnapshot?.ProcessName ?? "?"} {d}");
        };
        // D91: why a fix was not written, as a reason code (never text, 8.6), at most 500 lines a run: "Intercom still
        // misses some" can then be answered from the log.
        engine.WriteDropped += (layer, reason) =>
        {
            if (Interlocked.Increment(ref _dropLines) <= 500) Diagnose($"dropped: app={Target?.LastSnapshot?.ProcessName ?? "?"} {layer} {reason}");
        };
        // D246: the model's edits refused, and why (reason codes and counts, never text), in the same 500 lines.
        engine.AiRefused += d =>
        {
            if (Interlocked.Increment(ref _dropLines) <= 500) Diagnose($"refused: app={Target?.LastSnapshot?.ProcessName ?? "?"} {d}");
        };
        // Screen tests only (GA_E2E=1, synthetic text): each write as code points, so a CI failure shows what was written.
        // Never in normal use (8.6).
        if (Environment.GetEnvironmentVariable("GA_E2E") == "1")
        {
            engine.Corrected += n => Diagnose($"write: {n.Layer} dist={n.CaretDistance} retype={n.Retyped} [{Codes(n.Original)}] -> [{Codes(n.Replacement)}] typed={engine.Session.Length}");
            engine.Session.Restarted += reason => Diagnose(
                $"session: restart {reason} after [{(engine.Session.LastCharBeforeRestart is { } c ? ((int)c).ToString("X4") : "empty")}]");
        }
        else
        {
            // D151 (user report: "diOh.d" in the Claude app, and the log couldn't say whether the app had written there):
            // each write as numbers only, never text (8.6): which program, which layer, how far back, how long.
            engine.Corrected += n => { if (Interlocked.Increment(ref _writeLines) <= 2000) Diagnose($"write: app={Target?.LastSnapshot?.ProcessName ?? "?"} {n.Layer} dist={n.CaretDistance} retype={n.Retyped} chars={n.Original.Length}->{n.Replacement.Length} (no text)"); };
        }
        return engine;
    }

    public void SetPaused(bool paused)
    {
        UpdateSettings(Settings with { Paused = paused });
    }

    /// <summary>
    /// Saves new settings and applies only what changed. Pausing just flips the running engine (8.2); the engine is
    /// rebuilt only when correction options change, so undo and the desync list survive ordinary changes (4.6.d, 4.8).
    /// </summary>
    public void UpdateSettings(AppSettings s)
    {
        var old = Settings;
        Settings = s;
        try { _store.Save(s); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("Your settings couldn't be saved, so they'll only last until Global Autocorrect closes.");
        }
        // D239 (user: "there is still no pop up window when i pause the program"): the pop-up shows however correction is
        // paused or resumed (the tray menu, the Home page switch, the shortcut), not only by the shortcut (D227).
        if (old.Paused != s.Paused) PauseChanged?.Invoke(s.Paused);
        Dictionary.AutoLearnEnabled = s.AutoLearnWords;
        if (Predictor is not null) { Predictor.Enabled = s.PredictionEnabled; Predictor.MinNextShare = s.NextWordShare; }   // 7.7, D80
        Phrases.Enabled = s.LearnPhrases;   // D142
        if (_llm is not null) _llm.IdleUnloadMinutes = s.IdleUnloadMinutes;
        if (_loop is not null)
        {
            bool exclusionsChanged = !(old.ExcludedApps ?? AppExclusions.Defaults).SequenceEqual(s.ExcludedApps ?? AppExclusions.Defaults);
            if (exclusionsChanged && _uia is not null)
                Target = new UiaTextTarget(_uia, TargetGate.Create(new AppExclusions(s.ExcludedApps ?? AppExclusions.Defaults)), Diagnose, _counters.Timings) { Cost = ReadCost, KeySeq = () => _hook?.LatestKeySeq ?? -1, ModifiersDown = () => _hook?.ModifiersDown ?? false };
            var options = s.ToEngineOptions(Brain.Tune(new EngineOptions(), _tuning));   // D102
            if (options != _engineOptions) _loop.Replace(BuildEngine());   // BuildEngine records the new options
            if (!(old.Languages ?? []).SequenceEqual(s.Languages ?? [])) _ = ReloadLanguagesAsync();   // D235
            if (exclusionsChanged)
            {
                var target = Target;
                _loop.Post(e => e.SetTarget(target));
            }
            bool paused = s.Paused;
            _loop.Post(e => e.Paused = paused);
        }
        if (s.PauseShortcut != old.PauseShortcut || s.UndoShortcut != old.UndoShortcut) RegisterShortcuts();
        StateChanged?.Invoke();
    }

    private EngineOptions? _engineOptions;

    /// <summary>D235: a language added or taken off: its pack is loaded (or dropped) and the engine rebuilt with it.</summary>
    private async Task ReloadLanguagesAsync()
    {
        try
        {
            var packs = await LoadPacksAsync();
            if (packs.Select(p => p.Code).SequenceEqual(_packs.Select(p => p.Code))) return;
            _packs = packs;
            _loop?.Replace(BuildEngine());
            WarmAddedLanguages();   // D244
            Diagnose($"language: {packs.Count} packs in use (D235)");
            StateChanged?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Diagnose($"language: packs not loaded ({e.GetType().Name}, D235)"); }
    }
    private SynchronizationContext? _ui;

    private void RegisterShortcuts()
    {
        if (_hotkeys is null) return;
        if (Hotkey.TryParse(Settings.PauseShortcut, out var pause) && !_hotkeys.Register("pause", pause))
            Say($"{Settings.PauseShortcut} is already used by another app. Choose a different pause shortcut in Settings.");
        if (Hotkey.TryParse(Settings.UndoShortcut, out var undo) && !_hotkeys.Register("undo", undo))
            Say($"{Settings.UndoShortcut} is already used by another app. Choose a different undo shortcut in Settings.");
        if (Hotkey.TryParse(Settings.ReportShortcut, out var report)) _hotkeys.Register("report", report);   // D126: quietly, if free
    }

    private void OnHotkey(string name)
    {
        // Hotkeys arrive on the hotkey thread; settings (and re-registering shortcuts) belong on the UI thread, or the
        // hotkey thread would wait on itself (found by the audit).
        if (name == "pause")
        {
            void Toggle() => SetPaused(!Settings.Paused);   // D227, D239: UpdateSettings shows the pop-up
            if (_ui is not null) _ui.Post(_ => Toggle(), null);   // 8.2
            else Toggle();
        }
        else if (name == "report")
        {
            SaveReport();   // D126: kept on this PC as before
            ReportRequested?.Invoke();   // D236: and the "Report a problem" window opens
        }
        else if (name == "undo")
        {
            _loop?.Undo(global: true, r =>   // 4.8.b, once the shortcut's keys are released
            {
                if (r == Core.Undo.UndoResult.OtherField) Say("Switch back to the field with the correction to undo it.");
                else if (r == Core.Undo.UndoResult.TextChanged) Say("That text has changed since the correction, so there's nothing to undo.");
            });
        }
    }

    private async Task MaintainAsync()
    {
        try
        {
            var before = ModelState;
            if (_llm is not null) await _llm.MaintainAsync(CancellationToken.None);
            _hook?.CheckAlive();   // 12.6
            _perf ??= new Diagnostics.PerfSampler(_counters.Timings, Diagnose);
            _perf.Tick();   // D94
            _daily.Save(_counters);
            SaveTimings();
            History.Save();
            SavePhrases();   // D142
            Health.Save();   // D81
            Mistakes.Save();   // D84
            if (_llm is not null && _llm.Host.State == ServerState.Ready && _loop is not null)
                _loop.Post(e => { if (e.TypicalAiLatencyMs > 0) TypicalLatencyMs = e.TypicalAiLatencyMs; });   // median of recent (9.3.a)
            if (ModelState != before) StateChanged?.Invoke();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }   // a timer must never crash the app
    }

    public async ValueTask DisposeAsync()
    {
        _maintenance?.Dispose();
        _brain?.Dispose();
        _brainHttp.Dispose();
        _daily.Save(_counters);
        Health.Save();   // D81
            Mistakes.Save();   // D84
        try { History.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // keep the last few seconds of counts
        SavePhrases();   // D142
        _hotkeys?.Dispose();
        _focus?.Dispose();
        _loop?.Dispose();
        _hook?.Dispose();
        _uia?.Dispose();
        if (_llm is not null) await _llm.DisposeAsync();
    }
}

/// <summary>
/// "Corrections today" (9.3.a) and a running record of daily counts (6.5), across restarts and across midnight.
/// Counts only, never text (8.6). File shape: { "Date", "Counts" (today), "Days": { date: counts } }.
/// </summary>
public sealed class DailyCounts(string path, Func<DateTime>? now = null)
{
    private sealed record Saved(string Date, Dictionary<string, long> Counts, Dictionary<string, Dictionary<string, long>>? Days);

    private readonly Func<DateTime> _now = now ?? (() => DateTime.Now);
    private Dictionary<string, Dictionary<string, long>> _days = [];
    private Dictionary<string, long> _baseline = [];   // today's counts from earlier sessions
    private Dictionary<string, long> _offset = [];     // this session's counters at the start of today
    private string? _date;

    private string Today => _now().ToString("yyyy-MM-dd");

    public IReadOnlyDictionary<string, Dictionary<string, long>> Days => _days;

    public void Load()
    {
        _date = Today;
        try
        {
            if (!File.Exists(path)) return;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path));
            if (s is null) return;
            _days = s.Days ?? [];
            if (s.Date is not null && !_days.ContainsKey(s.Date)) _days[s.Date] = s.Counts;   // older file shape
            _baseline = _days.TryGetValue(_date, out var today) ? new(today) : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Today's counts: earlier sessions today plus this session since midnight (or since start).</summary>
    public Dictionary<string, long> TodayCounts(Counters c)
    {
        Roll(c);
        return c.Snapshot().ToDictionary(k => k.Key, k => _baseline.GetValueOrDefault(k.Key) + k.Value - _offset.GetValueOrDefault(k.Key));
    }

    public long CorrectionsToday(Counters c)
    {
        var t = TodayCounts(c);
        return t.GetValueOrDefault("instantCorrections") + t.GetValueOrDefault("aiCorrections");
    }

    public void Save(Counters c)
    {
        var today = TodayCounts(c);
        _days[_date!] = today;
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new Saved(_date!, today, _days)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>At midnight, close yesterday and start today from the counters' current values.</summary>
    private void Roll(Counters c)
    {
        _date ??= Today;
        if (_date == Today) return;
        var snap = c.Snapshot();
        _days[_date] = snap.ToDictionary(k => k.Key, k => _baseline.GetValueOrDefault(k.Key) + k.Value - _offset.GetValueOrDefault(k.Key));
        _offset = snap;
        _baseline = [];
        _date = Today;
    }
}