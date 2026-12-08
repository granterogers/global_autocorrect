using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GlobalAutocorrect.Windows.Native;
using GlobalAutocorrect.Windows.Write;
using Xunit;
using static GlobalAutocorrect.Windows.Native.NativeMethods;
using Path = System.IO.Path;

namespace GlobalAutocorrect.E2E.Support;

public static class Desk
{
    public static string Repo { get; } = FindRepo();

    /// <summary>From the test binaries, or (when they run from a copy outside the repo) from the working directory.</summary>
    private static string FindRepo()
    {
        // GA_REPO: set when the tests run from a copy (the test runner changes the working directory to its own).
        if (Environment.GetEnvironmentVariable("GA_REPO") is { } repo && File.Exists(Path.Combine(repo, "GlobalAutocorrect.slnx"))) return repo;
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var d = new DirectoryInfo(start);
            while (d is not null && !File.Exists(Path.Combine(d.FullName, "GlobalAutocorrect.slnx"))) d = d.Parent;
            if (d is not null) return d.FullName;
        }
        throw new InvalidOperationException("Run the E2E tests from inside the repository.");
    }

    private static volatile bool _userBusy;

    /// <summary>Running on a CI runner (GitHub Actions sets CI=true), not the user's PC.</summary>
    public static bool IsCi { get; } = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>2.8: only take over the keyboard once the user has been away for a while; otherwise skip.</summary>
    public static void RequireIdle(TimeSpan? idle = null, TimeSpan? wait = null)
    {
        // On a CI runner (GitHub sets CI=true) there is no user to wait for: the desktop is the test's alone.
        if (IsCi) return;
        // One wait per run: once the user has been seen at the keyboard for a whole wait, the rest skip straight away
        // (otherwise a run of 12 tests could sit for two hours while they work).
        if (_userBusy) Assert.Skip("The user was at the keyboard earlier in this run (2.8).");
        var need = idle ?? TimeSpan.FromMinutes(2);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < (wait ?? TimeSpan.FromMinutes(10)))
        {
            if (IdleFor() >= need) return;   // D153, D182
            Thread.Sleep(2000);
        }
        _userBusy = true;
        Assert.Skip("The user is at the keyboard; E2E tests wait until they've been away for 2 minutes (2.8).");
    }

    /// <summary>Real OS-level typing without our tag, so the app's hook sees it as the user (11.3.c).</summary>
    public static void Type(string text, int msPerKey = 45)
    {
        var typer = new SendInputWriter(0);
        foreach (char c in text)
        {
            typer.Type(c.ToString());
            Thread.Sleep(msPerKey);
        }
    }

    public static void Keys(params ushort[] vks)
    {
        var inputs = new List<INPUT>();
        foreach (var vk in vks) inputs.Add(Key(vk, false));
        foreach (var vk in vks.Reverse()) inputs.Add(Key(vk, true));
        SendInputWriter.Send([.. inputs]);
        Thread.Sleep(150);
    }

    /// <summary>D104: one key going down or up on its own, untagged, as a physical keyboard sends it.</summary>
    public static void Key1(ushort vk, bool up) => SendInputWriter.Send([Key(vk, up)]);

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = (ushort)MapVirtualKeyW(vk, MAPVK_VK_TO_VSC), dwFlags = up ? KEYEVENTF_KEYUP : 0 } },
    };

    /// <summary>Windows only lets the foreground app hand over focus; borrow its input queue for the call.</summary>
    public static void BringToFront(nint hwnd)
    {
        for (int i = 0; i < 5 && GetForegroundWindow() != hwnd; i++)
        {
            uint fg = GetWindowThreadProcessId(GetForegroundWindow(), out _), me = GetCurrentThreadId();
            AttachThreadInput(me, fg, true);
            SetForegroundWindow(hwnd);
            AttachThreadInput(me, fg, false);
            Thread.Sleep(200);
        }
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>
    /// A real left click in the middle of a window: the one way a background test process can reliably give a window
    /// keyboard focus (SetForegroundWindow is refused unless the caller already owns the foreground).
    /// </summary>
    public static void ClickCentre(nint hwnd)
    {
        GetWindowRect(hwnd, out var r);   // same DPI view as SetCursorPos for this process
        SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        Thread.Sleep(50);
        SendInputWriter.Send([Mouse(0x0002), Mouse(0x0004)]);   // MOUSEEVENTF_LEFTDOWN, LEFTUP
        Thread.Sleep(300);
    }

    /// <summary>D226: a real left click at a screen point (the typist clicking into their own text).</summary>
    public static void ClickAt(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(40);
        SendInputWriter.Send([Mouse(0x0002), Mouse(0x0004)]);   // MOUSEEVENTF_LEFTDOWN, LEFTUP
    }

    /// <summary>D230: a double click (selects the word under it), the two clicks well inside the double-click time.</summary>
    public static void DoubleClickAt(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(40);
        SendInputWriter.Send([Mouse(0x0002), Mouse(0x0004)]);
        Thread.Sleep(90);
        SendInputWriter.Send([Mouse(0x0002), Mouse(0x0004)]);
    }

    private static INPUT Mouse(uint flags) => new() { type = 0, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags } } };

    /// <summary>D198: the first non-null result of <paramref name="find"/> within <paramref name="ms"/>, or null.</summary>
    public static T? WaitFor<T>(Func<T?> find, int ms) where T : class
    {
        var sw = Stopwatch.StartNew();
        do
        {
            try { if (find() is { } found) return found; } catch (Exception) { }   // the app still starting
            Thread.Sleep(300);
        } while (sw.ElapsedMilliseconds < ms);
        return null;
    }

    public static bool WaitUntil(Func<bool> condition, int ms = 4000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            if (condition()) return true;
            Thread.Sleep(100);
        }
        return condition();
    }
}

/// <summary>A scripted stand-in for llama-server on loopback (11.1.d): maps the text it receives to a cleaned text.</summary>
public sealed class MockLlm : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Func<string, string> _clean;
    public string Url { get; }
    public int Requests;

    public MockLlm(Func<string, string> clean)
    {
        _clean = clean;
        int port = Random.Shared.Next(41000, 49000);
        Url = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(Url);
        _listener.Start();
        _ = Task.Run(Loop);
    }

    private async Task Loop()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch (Exception) { return; }
            string reply = "{}";
            if (ctx.Request.Url!.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Requests);
                using var r = new StreamReader(ctx.Request.InputStream);
                var body = JsonNode.Parse(await r.ReadToEndAsync())!;
                string user = body["messages"]!.AsArray()[^1]!["content"]!.GetValue<string>();
                reply = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = _clean(user) } }) }.ToJsonString();
            }
            byte[] bytes = Encoding.UTF8.GetBytes(reply);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
    }

    public void Dispose() => _listener.Close();
}

/// <summary>The real app, started with an isolated data folder and the mock model (GA_E2E=1).</summary>
public sealed class AppUnderTest : IDisposable
{
    private readonly Process _proc;
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "ga-e2e-" + Guid.NewGuid().ToString("N")[..8]);

    /// <summary>The app's process, whose windows include the overlays (7.6).</summary>
    public int ProcessId => _proc.Id;

    /// <summary>The app's log while the app may be writing to it (a plain read failed a test with "being used by").</summary>
    private static IEnumerable<string> SharedLines(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        }
        catch (IOException) { return ["(the log couldn't be read just now)"]; }
    }

    private readonly string _label;

    /// <param name="label">D64: names this test's timings file (defaults to the calling test).</param>
    /// <param name="seed">D142: puts files in the app's data folder before it starts (a learned phrase, say).</param>
    public AppUnderTest(MockLlm llm, bool prediction = false, string? label = null, [System.Runtime.CompilerServices.CallerMemberName] string caller = "", Action<string>? seed = null)
    {
        _label = label ?? caller;
        Directory.CreateDirectory(DataDir);
        seed?.Invoke(DataDir);
        // D234 made Spanish a language the user adds; the stress messages hold Spanish lines (D220), so this user has.
        File.WriteAllText(Path.Combine(DataDir, "settings.json"),
            $$"""{ "FirstRunDone": true, "StartWithWindows": false, "PredictionEnabled": {{(prediction ? "true" : "false")}}, "Languages": ["en", "es"] }""");
        // GA_E2E_APP: a copy of the build outside the repo, so a rebuild during the run can't hit a locked exe.
        string exe = Environment.GetEnvironmentVariable("GA_E2E_APP") is { } dir
            ? Path.Combine(dir, "GlobalAutocorrect.exe")
            : Path.Combine(Desk.Repo, "src", "GlobalAutocorrect.App", "bin", "Debug", "net10.0-windows", "GlobalAutocorrect.exe");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        psi.Environment["GA_E2E"] = "1";
        psi.Environment["GA_E2E_LLM_URL"] = llm.Url;
        psi.Environment["GA_DATA_DIR"] = DataDir;
        _proc = Process.Start(psi)!;
        try
        {
            Assert.True(Desk.WaitUntil(() => File.Exists(Path.Combine(DataDir, "counters.json")), 20_000), "the app did not start");
            // counters.json is also written on shutdown, so also check the app is still running.
            Thread.Sleep(2000);
            Assert.False(_proc.HasExited, $"the app exited at start; {Diagnostics()}");
        }
        catch
        {
            // A failed constructor never reaches Dispose: don't leave the app running (it holds the single-instance
            // mutex, so every later test's copy would quit at once, and a prompt it shows would stay on screen).
            Dispose();
            throw;
        }
    }

    /// <summary>What to print when a test fails: is the app alive, its counts, and any crash record.</summary>
    public string Diagnostics()
    {
        string counters = File.Exists(Path.Combine(DataDir, "counters.json")) ? File.ReadAllText(Path.Combine(DataDir, "counters.json")) : "(no counters)";
        string crash = File.Exists(Path.Combine(DataDir, "crash.txt")) ? File.ReadAllText(Path.Combine(DataDir, "crash.txt")) : "(no crash)";
        string exit = _proc.HasExited ? $" (exit 0x{_proc.ExitCode:X8})" : "";
        // The app's own reason codes (verify failures; under E2E also why a suggestion was or wasn't shown).
        string diag = File.Exists(Path.Combine(DataDir, "diagnostics.log"))
            ? string.Join(" | ", SharedLines(Path.Combine(DataDir, "diagnostics.log")).TakeLast(12))
            : "(no diagnostics)";
        return $"app alive: {!_proc.HasExited}{exit}; counters: {counters}; crash: {crash}; diagnostics: {diag}";
    }

    /// <summary>11.3.d: checked before any text assertion.</summary>
    public long Desyncs => Counter("desyncs");
    public long Corrections => Counter("instantCorrections") + Counter("aiCorrections");

    private long Counter(string name)
    {
        Thread.Sleep(1200);   // the app saves counts every second under E2E
        // D216 (GitHub gate: "lexical: fixed 9/9, damaged 0, desyncs -1"): the read met the app saving the file. Again
        // shortly, as the save takes a moment; -1 only if it never comes free.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(DataDir, "counters.json")));
                return doc.RootElement.GetProperty("Counts").TryGetProperty(name, out var v) ? v.GetInt64() : 0;
            }
            catch (Exception e) when ((e is IOException || e is JsonException) && attempt < 10) { Thread.Sleep(100); }
            catch (IOException) { return -1; }
        }
    }

    public void Dispose()
    {
        try { _proc.Kill(entireProcessTree: true); _proc.WaitForExit(5000); } catch (InvalidOperationException) { }
        // D64: how long each stage took in this test (durations only), for the run summary.
        try
        {
            string timings = Path.Combine(DataDir, "timings.json");
            if (File.Exists(timings))
            {
                string dir = Path.Combine(Desk.Repo, "artifacts", "timings");
                Directory.CreateDirectory(dir);
                File.Copy(timings, Path.Combine(dir, $"{_label}.json"), overwrite: true);
            }
            // D69: every test's own reason codes (writes, drops, restarts; code points only, synthetic text), kept even when
            // it passes, so rare events can be searched across many runs.
            string diagnostics = Path.Combine(DataDir, "diagnostics.log");
            if (File.Exists(diagnostics))
            {
                string dir = Path.Combine(Desk.Repo, "artifacts", "diagnostics");
                Directory.CreateDirectory(dir);
                File.Copy(diagnostics, Path.Combine(dir, $"{_label}.log"), overwrite: true);
            }
        }
        catch (IOException) { }
        try { Directory.Delete(DataDir, true); } catch (IOException) { }
    }
}
