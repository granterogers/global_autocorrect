using System.Collections.Concurrent;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Core.Session;

namespace GlobalAutocorrect.Windows.Input;

/// <summary>
/// The engine thread: drains hook events, runs work posted from elsewhere (focus changes, hotkeys, settings), and ticks
/// the engine every 25 ms. All engine calls happen here, so the engine needs no locking. The hook never waits on it.
/// </summary>
public sealed class EngineLoop : IDisposable
{
    private CorrectionEngine _engine;
    private readonly KeyboardHook _hook;
    private readonly KeyTranslator _translator = new();
    private readonly ConcurrentQueue<Action<CorrectionEngine>> _posted = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly DeferredUndo _undo;

    /// <summary>Each physical key, after the engine has seen it (prediction 7.x, model reload 5.6.b).</summary>
    public event Action<KeyInput>? KeyProcessed;
    public event Action? SuggestionAccepted;

    /// <summary>D94: where to record how late keys reach the hook and this loop (durations only).</summary>
    public GlobalAutocorrect.Core.Telemetry.Timings? Timings { get; init; }

    /// <summary>D225: a key the system delivered this late (stage, ms): numbers only.</summary>
    public Action<string, double>? Lagged { get; init; }

    public EngineLoop(CorrectionEngine engine, KeyboardHook hook)
    {
        _engine = engine;
        _engine.OnlyInstantNow = InstantHeld;   // D222
        _hook = hook;
        _undo = new DeferredUndo(() => hook.ModifiersDown, () => Environment.TickCount64);
        _thread = new Thread(Run) { IsBackground = true, Name = "GA engine" };
    }

    public void Start() => _thread.Start();

    /// <summary>Swaps in an engine built from new settings; runs on the engine thread, so no call is ever split.</summary>
    public void Replace(CorrectionEngine engine) => Post(_ =>
    {
        engine.SetTarget(_engine.Target);   // the new engine's paused state comes from the settings it was built with
        engine.OnlyInstantNow = InstantHeld;   // D222
        _engine = engine;
    });

    /// <summary>
    /// D158: the last character of the typed record, for the suggestion after a Backspace (what the field should end
    /// with now). Read on the engine thread only: from a <see cref="KeyProcessed"/> handler.
    /// </summary>
    public char? TypedTail => _engine.Session.Length > 0 ? _engine.Session.Typed[^1] : null;

    public void Post(Action<CorrectionEngine> work)
    {
        _posted.Enqueue(work);
        _wake.Set();
    }

    /// <summary>Undo (4.8.b shortcut) once the shortcut's modifiers are released; <paramref name="done"/> gets the result.</summary>
    public void Undo(bool global, Action<Core.Undo.UndoResult>? done = null) => Post(_ => _undo.Request(global, done));

    /// <summary>Steps that threw and were skipped. Counts only; the loop itself never dies (10.3.b).</summary>
    public int Errors { get; private set; }

    /// <summary>A focus change or other non-key input, fed in from another thread.</summary>
    public void Feed(KeyInput k) => Post(e =>
    {
        e.OnInput(k);
        KeyProcessed?.Invoke(k);
    });

    private void Run()
    {
        var reader = _hook.Events;
        Task<bool>? waitInput = null;
        while (!_stop)
        {
            while (reader.TryRead(out var e)) Guard(() => Handle(e));
            while (_posted.TryDequeue(out var work)) Guard(() => work(_engine));
            if (_undo.Pending) Guard(() => _undo.Run(_engine.Undo));
            Guard(_engine.Tick);
            Guard(StepEnterGate);
            // Wake as soon as input arrives, or at the next tick. One pending wait is reused until it completes.
            if (waitInput is null || waitInput.IsCompleted) waitInput = reader.WaitToReadAsync().AsTask();
            WaitHandle.WaitAny([((IAsyncResult)waitInput).AsyncWaitHandle, _wake], _undo.Pending ? 5 : 25);
        }
    }

    /// <summary>
    /// D154: Enter is held only in a field that has sent on Enter before; once held, the line is checked straight away,
    /// and Enter goes as soon as nothing is left on its way (EnterGate's own timer lets it go after 1.5 s regardless).
    /// </summary>
    private bool _chatHold;

    /// <summary>D222: Enter is held for an instant fix only (not a chat line check): no AI write may go meanwhile.</summary>
    private bool InstantHeld() => EnterGate.Holding && !_chatHold;

    private void StepEnterGate()
    {
        var e = _engine;
        bool chat = e.Target is { } t && e.Health?.EnterSends(t.FieldKey) == true;
        // D156 (stress: "provided.Dear": the instant fix for the line's last word was placed after Enter, across the new
        // paragraph, and the line break was lost): in any field, Enter waits briefly for the word just finished.
        bool instant = Core.Learning.Tunables.EnterInstantHoldMs.Int > 0 && (e.InstantFixPendingAtEnd || e.WordAtEndWouldBeFixed());
        // D254 (user: "when I start a new line quickly ... that somehow trips you up"): in any field, Enter on a line with a
        // likely typo waits for the line's AI fixes, as a chat box's does, so they land before the line break.
        bool line = !chat && Core.Learning.Tunables.EnterLineHoldMs.Int > 0 && e.LineHasLikelyTypo();
        EnterGate.Armed = Core.Learning.Tunables.EnterHold.On && !e.Paused && e.Target is not null && (chat || instant || line);   // D155: a switch in the brain
        EnterGate.HoldMs = chat ? EnterGate.MaxHoldMs
            : line ? Math.Max(Core.Learning.Tunables.EnterLineHoldMs.Int, Core.Learning.Tunables.EnterInstantHoldMs.Int)
            : Core.Learning.Tunables.EnterInstantHoldMs.Int;
        if (EnterGate.TakeStarted()) { _chatHold = chat || line; e.FinishWordForEnter(); if (_chatHold) e.CheckLineNow(); }
        if (EnterGate.Holding && e.InstantFixPendingAtEnd) EnterGate.KeepHolding();   // D157: never let go mid-fix; D224: of the last word
        if (EnterGate.Holding && !(_chatHold ? e.LineFixesPending : e.InstantFixPendingAtEnd)) EnterGate.Release(_chatHold ? "fixes in" : "instant fix in");
    }

    /// <summary>One bad event (a hung or odd app, a race) must never take the whole app and its keyboard hook down.</summary>
    private void Guard(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Errors++;
        }
    }

    private void Handle(RawInput e)
    {
        switch (e.Kind)
        {
            case RawKind.Key:
                if (e.IsDown && !e.Injected && !KeyboardHook.IsModifier(e.Vk) && Timings is { } t)   // D94
                {
                    t.Record("key.hookDelay", e.HookDelayMs);
                    if (e.HookDelayMs >= Core.Learning.Tunables.PerfLagMs.Int) Lagged?.Invoke("key.hookDelay", e.HookDelayMs);   // D225
                    t.Record("key.toEngine", GlobalAutocorrect.Core.Engine.SystemClock.Instance.NowMs - e.AtMs);
                }
                foreach (var k in _translator.Translate(e))
                {
                    _engine.OnInput(k);
                    KeyProcessed?.Invoke(k);
                }
                break;
            case RawKind.MouseDown:
                var click = new KeyInput(KeyKind.Click, '\0', e.Seq, e.AtMs);
                _engine.OnInput(click);
                KeyProcessed?.Invoke(click);   // e.g. the suggestion overlay hides on a click (7.5)
                break;

            case RawKind.AcceptSuggestion:
                // D250 (chat stress run: "viernes ." after a completion, "." and Enter): the completion is typed, and the field
                // waited on, before the next StepEnterGate; a mark and Enter typed meanwhile found Enter not armed, Enter went
                // first, and the space's takeback was dropped across the line. Enter is armed from the Tab on.
                if (Core.Learning.Tunables.EnterHold.On && Core.Learning.Tunables.EnterInstantHoldMs.Int > 0 && Core.Learning.Tunables.SuggestMarkTakesSpace.On && !_engine.Paused)
                {
                    if (!EnterGate.Armed) EnterGate.HoldMs = Core.Learning.Tunables.EnterInstantHoldMs.Int;
                    EnterGate.Armed = true;
                }
                SuggestionAccepted?.Invoke();
                break;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(1000);
        _wake.Dispose();
    }
}
