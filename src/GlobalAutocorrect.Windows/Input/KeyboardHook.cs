using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using GlobalAutocorrect.Core.Engine;
using GlobalAutocorrect.Windows.Native;
using static GlobalAutocorrect.Windows.Native.NativeMethods;

namespace GlobalAutocorrect.Windows.Input;

public enum RawKind { Key, MouseDown, AcceptSuggestion }

/// <summary>One event from the hook: timestamp and sequence only, no translation yet (10.3.a).</summary>
/// <param name="HookDelayMs">D94: from Windows timestamping the key to this hook seeing it: how late keys reach every app.</param>
public readonly record struct RawInput(RawKind Kind, uint Vk, uint Scan, uint Flags, bool IsDown, bool Injected, long Seq, long AtMs, int HookDelayMs = 0);

/// <summary>
/// Low-level keyboard and mouse hooks on a dedicated thread (10.3.a). The callback only timestamps, numbers and enqueues,
/// then returns, because Windows silently removes a slow low-level hook (12.6). Events we injected (tagged) are ignored
/// (10.7.b). Tab is swallowed only when its arm says so (7.4). Ctrl+Z always goes to the app (D34).
/// </summary>
public sealed class KeyboardHook : IKeyMonitor, IDisposable
{
    private const int WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207, WM_XBUTTONDOWN = 0x020B;
    private const uint WM_APP_REINSTALL = 0x8001;

    private readonly Channel<RawInput> _channel = Channel.CreateUnbounded<RawInput>(new() { SingleReader = true });
    private readonly bool _untaggedInjectedIsPhysical;
    private readonly LowLevelHookProc _kbProc, _mouseProc;   // fields keep the delegates alive while hooked
    private Thread? _thread;
    private uint _threadId;
    private nint _kb, _mouse;
    private long _seq;
    private long _lastKeyAtMs = -100_000;
    // D182: on Windows' input clock (GetTickCount), as GetLastInputInfo and each key's timestamp are; .NET's skips sleep.
    private int _lastCallbackTick = InputClock;
    private static int InputClock => unchecked((int)GetTickCount());
    private volatile bool _swallowTabUp;
    private volatile bool _swallowEscapeUp;   // D221

    public InputArm SuggestionArm { get; } = new();
    public ChannelReader<RawInput> Events => _channel.Reader;
    public int Reinstalls { get; private set; }

    public long LatestKeySeq => Interlocked.Read(ref _seq);
    public long LastKeyAtMs => Interlocked.Read(ref _lastKeyAtMs);
    public bool ModifierHeld => IsDown(VK_SHIFT) || IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_LWIN) || IsDown(VK_RWIN);

    /// <param name="untaggedInjectedIsPhysical">E2E only (GA_E2E=1): the test typer's untagged SendInput counts as the user.</param>
    public KeyboardHook(bool untaggedInjectedIsPhysical = false)
    {
        _untaggedInjectedIsPhysical = untaggedInjectedIsPhysical;
        _kbProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            Install();
            ready.Set();
            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == WM_APP_REINSTALL) { Uninstall(); Install(); Reinstalls++; }
            }
            Uninstall();
        }) { IsBackground = true, Name = "GA keyboard hook", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();
    }

    /// <summary>
    /// 12.6: if Windows has dropped the hook, keyboard/mouse input keeps happening but our callback stops. Call every few
    /// seconds; re-installs when the last input is clearly newer than our last callback.
    /// </summary>
    public void CheckAlive()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return;
        int lastInput = unchecked((int)info.dwTime);
        if (unchecked(lastInput - Volatile.Read(ref _lastCallbackTick)) > 3000)
        {
            Volatile.Write(ref _lastCallbackTick, InputClock);
            PostThreadMessageW(_threadId, WM_APP_REINSTALL, 0, 0);
        }
    }

    private void Install()
    {
        nint mod = GetModuleHandleW(null);
        _kb = SetWindowsHookExW(WH_KEYBOARD_LL, _kbProc, mod, 0);
        _mouse = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, mod, 0);
    }

    private void Uninstall()
    {
        if (_kb != 0) UnhookWindowsHookEx(_kb);
        if (_mouse != 0) UnhookWindowsHookEx(_mouse);
        _kb = _mouse = 0;
    }

    private static long NowMs(long ts) => (long)Stopwatch.GetElapsedTime(0, ts).TotalMilliseconds;

    private nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        Volatile.Write(ref _lastCallbackTick, InputClock);
        if (nCode < 0) return CallNextHookEx(_kb, nCode, wParam, lParam);
        KBDLLHOOKSTRUCT k;
        unsafe { k = *(KBDLLHOOKSTRUCT*)lParam; }   // direct read: no marshalling on the hot path
        if (k.dwExtraInfo == InjectionTag.Value) return CallNextHookEx(_kb, nCode, wParam, lParam);   // ours (10.7.b)
        if (k.dwExtraInfo == KeyHold.ReplayTag) return CallNextHookEx(_kb, nCode, wParam, lParam);   // D122: held keys, counted when held
        // D105: a fenced edit batch: swallowed whole if a key or a held modifier got to the app after the gate's last look.
        if (WriteFence.IsFenced(k.dwExtraInfo))
            return WriteFence.Swallow(k.dwExtraInfo, Interlocked.Read(ref _seq) - KeyHold.HeldCounted, ModifierForFence(),   // D128: held keys never reached the app
                      
                       WriteFence.Trace is null ? null : $"hookShift={_shift} hookCtrl={_ctrl} asyncShift={IsDown(VK_SHIFT)} sinceModMs={unchecked(Environment.TickCount - Volatile.Read(ref _modifierChangedTick))}")
                ? 1 : CallNextHookEx(_kb, nCode, wParam, lParam);

        // D154: keys held behind Enter come back with this tag and are the user's own, seen now for the first time.
        bool enterReplay = k.dwExtraInfo == EnterGate.ReplayTag;
        if (enterReplay) EnterGate.Replayed();
        bool injected = !enterReplay && (k.flags & LLKHF_INJECTED) != 0 && !_untaggedInjectedIsPhysical;
        bool down = wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
        long at = NowMs(Stopwatch.GetTimestamp());
        // D255: the up of a Tab that took a suggestion is swallowed before any hold (a completion hold starts at that Tab).
        if (!down && !injected && k.vkCode == VK_TAB && _swallowTabUp) { _swallowTabUp = false; TrackModifier(k.vkCode, down); return 1; }
        // D154: Enter in a field that sends on Enter, while a fix for the line is on its way, waits (with any key after it).
        if (!injected && !enterReplay && EnterGate.TryHold(k.vkCode, k.scanCode, k.flags, down, _shift || _ctrl || _alt || _win))
            return 1;

        // Modifier state as this hook has seen it. Windows' own key state can lag behind back-to-back events (a modifier
        // then a key in one burst), so the key looked unmodified (found by E2E).
        TrackModifier(k.vkCode, down);
        if (!down)
        {
            if (k.vkCode == VK_TAB && _swallowTabUp) { _swallowTabUp = false; return 1; }
            if (k.vkCode == VK_ESCAPE && _swallowEscapeUp) { _swallowEscapeUp = false; return 1; }
            // Key-ups don't change text and don't count in the sequence; the translator needs them for modifier state.
            _channel.Writer.TryWrite(new RawInput(RawKind.Key, k.vkCode, k.scanCode, k.flags, false, injected, Interlocked.Read(ref _seq), at));
            return Pass(nCode, wParam, lParam, k, injected, down: false);
        }

        long prev = Interlocked.Read(ref _seq);
        if (!injected)
        {
            bool ctrl = _ctrl || IsDown(VK_CONTROL), alt = _alt || IsDown(VK_MENU), shift = _shift || IsDown(VK_SHIFT), win = _win || IsDown(VK_LWIN) || IsDown(VK_RWIN);
            // 7.4: Tab takes the suggestion only if it is showing and nothing happened since it was shown.
            if (k.vkCode == VK_TAB && !ctrl && !alt && !win && !shift && SuggestionArm.TryConsume(prev))
            {
                _swallowTabUp = true;
                // D255: the keys typed after Tab wait for the completion, so they always come after it.
                if (Core.Learning.Tunables.SuggestHoldKeysForCompletion.Int > 0) EnterGate.HoldForCompletion(Core.Learning.Tunables.SuggestHoldKeysForCompletion.Int);
                Enqueue(RawKind.AcceptSuggestion, k, true, false, at);
                return 1;
            }
            // D221 (GitHub's human typist: in Lexical, an Escape to dismiss the suggestion took the focus out of the editor,
            // and every key after it went nowhere): while the suggestion shows, with nothing since, Escape is for it alone.
            // It still goes to the engine as a key (the suggestion hides), but never to the app.
            if (k.vkCode == VK_ESCAPE && !ctrl && !alt && !win && !shift && Core.Learning.Tunables.SuggestEscapeOnlyHides.On && SuggestionArm.TryConsumeFor(prev))
            {
                _swallowEscapeUp = true;
                Enqueue(RawKind.Key, k, true, false, at);
                return 1;
            }

        }
        // A modifier on its own changes no text and moves no caret, so it doesn't count as "something happened": Shift
        // before a capital must not cancel the Tab arm.
        if (IsModifier(k.vkCode))
        {
            _channel.Writer.TryWrite(new RawInput(RawKind.Key, k.vkCode, k.scanCode, k.flags, true, injected, Interlocked.Read(ref _seq), at));
            return Pass(nCode, wParam, lParam, k, injected, down: true);
        }
        SuggestionArm.Disarm();
        Enqueue(RawKind.Key, k, true, injected, at);
        return Pass(nCode, wParam, lParam, k, injected, down: true, counted: true);
    }

    /// <summary>
    /// D122: the user's event goes on to the app, unless a write has the caret away from the user's place: then it is held
    /// and replayed when the caret is back (<see cref="KeyHold"/>). Called after the key is counted, so a write that
    /// starts holding and then finds the count unchanged knows no key got past it.
    /// </summary>
    private nint Pass(int nCode, nint wParam, nint lParam, in KBDLLHOOKSTRUCT k, bool injected, bool down, bool counted = false) =>
        !injected && KeyHold.TryHold(k.vkCode, k.scanCode, k.flags, down, counted) ? 1 : CallNextHookEx(_kb, nCode, wParam, lParam);

    private volatile bool _ctrl, _alt, _shift, _win;

    /// <summary>Modifiers as this hook has seen them: exact about order, unlike Windows' own key state (4.8.a).</summary>
    public bool ModifiersDown => _ctrl || _alt || _shift || _win;

    private int _modifierChangedTick;

    /// <summary>
    /// D105: a modifier the user holds, for the fence. This hook's record is exact about order, but a key-up it never saw
    /// would leave it stuck and block every fix, so it counts only if Windows agrees or it changed in the last half second.
    /// </summary>
    private bool ModifierForFence() =>
        (_ctrl || _alt || _shift || _win) && (ModifierHeld || unchecked(Environment.TickCount - Volatile.Read(ref _modifierChangedTick)) < 500);

    private void TrackModifier(uint vk, bool down)
    {
        if (IsModifier(vk)) Volatile.Write(ref _modifierChangedTick, Environment.TickCount);
        switch (vk)
        {
            case VK_CONTROL or VK_LCONTROL or VK_RCONTROL: _ctrl = down; break;
            case VK_MENU or VK_LMENU or VK_RMENU: _alt = down; break;
            case VK_SHIFT or VK_LSHIFT or VK_RSHIFT: _shift = down; break;
            case VK_LWIN or VK_RWIN: _win = down; break;
        }
    }

    public static bool IsModifier(uint vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LSHIFT or VK_RSHIFT
        or VK_LCONTROL or VK_RCONTROL or VK_LMENU or VK_RMENU or VK_LWIN or VK_RWIN;

    private nint MouseProc(int nCode, nint wParam, nint lParam)
    {
        Volatile.Write(ref _lastCallbackTick, InputClock);
        if (nCode >= 0 && wParam is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN)
        {
            MSLLHOOKSTRUCT m;
            unsafe { m = *(MSLLHOOKSTRUCT*)lParam; }
            if (m.dwExtraInfo != InjectionTag.Value)
            {
                // A click can move the caret: it is a session break and counts in the sequence (D6).
                SuggestionArm.Disarm();
                long seq = Interlocked.Increment(ref _seq);
                long at = NowMs(Stopwatch.GetTimestamp());
                Interlocked.Exchange(ref _lastKeyAtMs, at);
                _channel.Writer.TryWrite(new RawInput(RawKind.MouseDown, 0, 0, m.flags, true, false, seq, at));
            }
        }
        return CallNextHookEx(_mouse, nCode, wParam, lParam);
    }

    private void Enqueue(RawKind kind, KBDLLHOOKSTRUCT k, bool down, bool injected, long at)
    {
        int delay = unchecked(InputClock - (int)k.time);   // D94, D182: the same clock as the key's timestamp
        // A swallowed Tab never reaches the app, so they don't advance the sequence the write gate compares.
        long seq = kind == RawKind.Key ? Interlocked.Increment(ref _seq) : Interlocked.Read(ref _seq);
        Interlocked.Exchange(ref _lastKeyAtMs, at);
        _channel.Writer.TryWrite(new RawInput(kind, k.vkCode, k.scanCode, k.flags, down, injected, seq, at, delay is >= 0 and < 60_000 ? delay : 0));
    }

    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        _thread.Join(1000);
        _channel.Writer.TryComplete();
        _thread = null;
    }
}
