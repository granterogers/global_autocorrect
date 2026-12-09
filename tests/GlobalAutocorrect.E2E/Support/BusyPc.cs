using System.Diagnostics;

namespace GlobalAutocorrect.E2E.Support;

/// <summary>
/// D242 (user: "find a way to test performance, lag, etc in the testing environment too"): a PC that is busy with other
/// work, as the user's is (the model on the same machine, a build, a browser full of tabs): a thread on every core kept
/// about <paramref name="share"/> busy at normal priority. The app must stay invisible to typing on such a PC too. Pure
/// arithmetic, no allocation, so it adds no collections of its own to the process it runs in.
/// </summary>
internal sealed class BusyPc : IDisposable
{
    private volatile bool _stop;
    private readonly List<Thread> _threads = [];

    public BusyPc(double share = 0.9, int? threads = null)
    {
        int n = threads ?? Environment.ProcessorCount;
        for (int i = 0; i < n; i++)
        {
            var t = new Thread(() => Spin(share)) { IsBackground = true, Name = "busy-pc" };
            _threads.Add(t);
            t.Start();
        }
    }

    public static bool Requested => Environment.GetEnvironmentVariable("GA_RT_BUSY") == "1";

    private void Spin(double share)
    {
        long busy = (long)(Stopwatch.Frequency * 0.010 * share), x = 1;
        int rest = (int)Math.Round(10 * (1 - share));
        while (!_stop)
        {
            long until = Stopwatch.GetTimestamp() + busy;
            while (Stopwatch.GetTimestamp() < until) x = x * 6364136223846793005L + 1442695040888963407L;
            if (rest > 0) Thread.Sleep(rest);
        }
        GC.KeepAlive(x);
    }

    public void Dispose()
    {
        _stop = true;
        foreach (var t in _threads) t.Join(1000);
    }
}
