using GlobalAutocorrect.Windows.Native;
using static GlobalAutocorrect.Windows.Native.NativeMethods;

namespace GlobalAutocorrect.Windows.Input;

/// <summary>
/// D122: while a fix on an earlier line is written by moving the caret there (UI Automation), the user's keys are held
/// by the hook and replayed, in order, the moment the caret is back. A key that reached the field while the caret was on
/// the fix would land in the middle of the earlier line ("Best Wishes,w"). The hold lasts as long as the write (tens of
/// milliseconds, after the user's 1.5 s pause, D117) and never more than <see cref="MaxHoldMs"/>: a timer lets go even if
/// the write never finishes, so the keyboard can't be left dead. Keys are still counted and tracked as typed when they
/// arrive; only their delivery to the app waits.
/// </summary>
public static class KeyHold
{
    /// <summary>"GAC3": replayed keys. The hook passes them straight on (they were counted when they were held).</summary>
    public const nuint ReplayTag = 0x47414333;

    public static int MaxHoldMs => Core.Learning.Tunables.KeyHoldMaxMs.Int;   // D155

    /// <summary>Sends the replayed keys; tests replace it so nothing is typed.</summary>
    public static Func<INPUT[], bool> Sender { get; set; } = Write.SendInputWriter.Send;

    private static readonly Lock Gate = new();
    private static readonly List<INPUT> Held = [];
    private static bool _on;
    private static int _generation;
    // D170: the safety release on a clock thread of its own, never waiting for a pool thread.
    private static int _safetyGeneration;
    private static readonly ClockThread Safety = new("KeyHold safety", () => { lock (Gate) if (!_on || _generation != _safetyGeneration) return; Release(); });

    public static bool Active { get { lock (Gate) return _on; } }

    /// <summary>D216: how long the user's first held key waited, in ms, at each release (a number only). Set by the app.</summary>
    public static Action<string, double>? Measured { get; set; }
    private static long _firstHeldAt;

    private static long _heldCounted;

    /// <summary>D128: keys held since <see cref="Begin"/> that the hook counted in its key sequence. They never reached the
    /// app, so a fenced batch sent while holding must not count them as "a key got in first".</summary>
    public static long HeldCounted => Interlocked.Read(ref _heldCounted);

    /// <summary>Starts holding the user's keys. From the hook's next event on, nothing the user types reaches the app.</summary>
    public static void Begin()
    {
        lock (Gate)
        {
            _on = true;
            Interlocked.Exchange(ref _heldCounted, 0);
            int gen = ++_generation;
            _safetyGeneration = gen;
            Safety.Schedule(MaxHoldMs);
        }
    }

    /// <summary>The hook's call for one of the user's events: true if it is held (the hook swallows it).</summary>
    public static bool TryHold(uint vk, uint scan, uint llFlags, bool down, bool counted = false)
    {
        lock (Gate)
        {
            if (!_on) return false;
            if (counted) Interlocked.Increment(ref _heldCounted);
            if (Held.Count == 0) _firstHeldAt = Environment.TickCount64;
            Held.Add(ToInput(vk, scan, llFlags, down));
            return true;
        }
    }

    /// <summary>Replays every held key, in order, and stops holding. Keys arriving while it replays are held and replayed after them.</summary>
    public static int Release()
    {
        int replayed = 0;
        while (true)
        {
            INPUT[] batch;
            lock (Gate)
            {
                if (!_on) return replayed;
                if (Held.Count == 0)
                {
                    _on = false;
                    _generation++;
                    Safety.Cancel();
                    return replayed;
                }
                batch = [.. Held];
                Held.Clear();
            }
            if (replayed == 0) Measured?.Invoke("keys.heldMs", Environment.TickCount64 - _firstHeldAt);   // D216
            Sender(batch);
            replayed += batch.Length;
        }
    }

    internal static INPUT ToInput(uint vk, uint scan, uint llFlags, bool down, nuint tag = 0)
    {
        uint flags = down ? 0 : KEYEVENTF_KEYUP;
        if ((llFlags & LLKHF_EXTENDED) != 0) flags |= KEYEVENTF_EXTENDEDKEY;
        ushort wVk = (ushort)vk;
        if (vk == VK_PACKET) { flags |= KEYEVENTF_UNICODE; wVk = 0; }   // a typed character with no key (IME, emoji panel)
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion { ki = new KEYBDINPUT { wVk = wVk, wScan = (ushort)scan, dwFlags = flags, dwExtraInfo = tag == 0 ? ReplayTag : tag } },
        };
    }

    /// <summary>Keys held now (D225: a placed write yields to them).</summary>
    public static int HeldCount { get { lock (Gate) return Held.Count; } }
}
