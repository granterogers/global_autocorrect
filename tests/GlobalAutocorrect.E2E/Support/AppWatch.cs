using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GlobalAutocorrect.E2E.Support;

/// <summary>
/// D206 (user, 2026-12-02: "completely silently and unobtrusively"; "reduce the impact on PC performance"): watches the
/// app under test while a test types. Silence: every 50 ms, whether the window in front is one of the app's, and whether
/// the app shows a visible window that could take the focus (anything but its no-activate overlays). Performance: the
/// app's CPU time while idle and while typing, and its memory.
/// </summary>
internal sealed class AppWatch : IDisposable
{
    private readonly Process _app;
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly Stopwatch _wall = Stopwatch.StartNew();
    private readonly TimeSpan _cpuAtStart;
    public int FocusTaken;                       // samples with one of the app's windows in front
    public readonly HashSet<string> Windows = [];  // the app's visible windows that could take focus (class names)
    public long PeakPrivateMb;

    public AppWatch(int pid)
    {
        _app = Process.GetProcessById(pid);
        _app.Refresh();
        _cpuAtStart = _app.TotalProcessorTime;
        _thread = new Thread(Sample) { IsBackground = true, Name = "GA app watch" };
        _thread.Start();
    }

    /// <summary>The app's CPU use since the watch began, as a share of one core.</summary>
    public double CpuShare()
    {
        _app.Refresh();
        return (_app.TotalProcessorTime - _cpuAtStart).TotalMilliseconds / Math.Max(1, _wall.Elapsed.TotalMilliseconds);
    }

    /// <summary>The app's CPU over <paramref name="ms"/> of nobody typing (it should be all but asleep).</summary>
    public static double IdleCpuShare(int pid, int ms)
    {
        var p = Process.GetProcessById(pid);
        p.Refresh();
        var before = p.TotalProcessorTime;
        Thread.Sleep(ms);
        p.Refresh();
        return (p.TotalProcessorTime - before).TotalMilliseconds / ms;
    }

    private void Sample()
    {
        uint me = (uint)_app.Id;
        while (!_stop)
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint fg);
                if (fg == me) Interlocked.Increment(ref FocusTaken);
                EnumWindows((h, _) =>
                {
                    GetWindowThreadProcessId(h, out uint pid);
                    if (pid != me || !IsWindowVisible(h)) return true;
                    long ex = GetWindowLongPtr(h, -20);   // GWL_EXSTYLE
                    bool harmless = (ex & 0x08000000) != 0 || (ex & 0x20) != 0;   // WS_EX_NOACTIVATE or WS_EX_TRANSPARENT (overlays)
                    if (!harmless && GetWindowRect(h, out var r) && r.Right - r.Left > 1 && r.Bottom - r.Top > 1)
                    {
                        var cls = new StringBuilder(128);
                        GetClassName(h, cls, cls.Capacity);
                        lock (Windows) Windows.Add(cls.ToString());
                    }
                    return true;
                }, 0);
                _app.Refresh();
                PeakPrivateMb = Math.Max(PeakPrivateMb, _app.PrivateMemorySize64 / (1024 * 1024));
            }
            catch (Exception) { }   // the app closing at the end of a test
            Thread.Sleep(50);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
    }

    private delegate bool EnumProc(nint h, nint p);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, nint p);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long GetWindowLongPtr(nint h, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint h, StringBuilder s, int n);
}
