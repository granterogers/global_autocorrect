using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlobalAutocorrect.Core.Feedback;

/// <summary>
/// D236, user: "If it's a bug, then it should be something that's uploaded to a server for us to run for analysis and
/// for fixing the bug". Exactly what the user put in the form and saw before pressing Send, plus the app's version,
/// the program it happened in and the last 90 seconds of what the app did (D126: reasons, counts, positions; never
/// typed text). Nothing is added without the user seeing it.
/// </summary>
public sealed record BugReport
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; init; } = "";
    public string? Program { get; init; }
    public string Description { get; init; } = "";
    public string? Wrote { get; init; }
    public string? Wanted { get; init; }

    /// <summary>The pasted screenshot, PNG, as base64 (at most <see cref="MaxScreenshotBytes"/>).</summary>
    public string? ScreenshotPng { get; init; }
    public List<string> RecentEvents { get; init; } = [];

    public const int MaxTextChars = 4000;
    public const int MaxScreenshotBytes = 4 * 1024 * 1024;

    /// <summary>The report trimmed to its limits (a huge paste or picture is cut, not refused).</summary>
    public BugReport Bounded() => this with
    {
        Description = Cut(Description) ?? "",
        Wrote = Cut(Wrote),
        Wanted = Cut(Wanted),
        Program = Program is { Length: > 64 } p ? p[..64] : Program,
        ScreenshotPng = ScreenshotPng is { } s && s.Length <= MaxScreenshotBytes * 4 / 3 + 4 ? s : null,
        RecentEvents = RecentEvents.TakeLast(400).Select(e => e.Length > 300 ? e[..300] : e).ToList(),
    };

    private static string? Cut(string? s) => s is { Length: > MaxTextChars } ? s[..MaxTextChars] : s;

    /// <summary>What the user is shown before sending: every field, in plain words.</summary>
    public string Preview() => string.Join("\n", new[]
    {
        $"What happened: {(Description.Length > 0 ? Description : "(nothing written)")}",
        Wrote is { Length: > 0 } ? $"What it wrote: {Wrote}" : null,
        Wanted is { Length: > 0 } ? $"What you wanted: {Wanted}" : null,
        ScreenshotPng is not null ? "Your screenshot" : null,
        $"Program: {Program ?? "not known"}, Global Autocorrect {AppVersion}",
        $"What the app did in the last 90 seconds: {RecentEvents.Count} events (no typed text)",
    }.Where(l => l is not null));
}

/// <summary>
/// D236: reports the user chose to send, kept in this PC's outbox (%APPDATA%\GlobalAutocorrect\outbox) until the relay
/// takes them. Sent oldest first; one the relay refuses as bad is dropped, one it can't take now waits. At most 20
/// wait; older ones go.
/// </summary>
public sealed class BugOutbox(string dir)
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string DefaultDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlobalAutocorrect", "outbox");

    public int Waiting => Directory.Exists(dir) ? Directory.GetFiles(dir, "report-*.json").Length : 0;

    public void Add(BugReport report)
    {
        Directory.CreateDirectory(dir);
        var b = report.Bounded();
        File.WriteAllText(Path.Combine(dir, $"report-{b.CreatedUtc:yyyyMMddHHmmss}-{b.Id}.json"), JsonSerializer.Serialize(b, Json));
        foreach (var old in new DirectoryInfo(dir).GetFiles("report-*.json").OrderByDescending(f => f.Name).Skip(20)) old.Delete();
    }

    /// <summary>Sends what waits to <paramref name="relay"/>; returns how many were taken.</summary>
    public async Task<int> SendAsync(Uri relay, HttpClient http, CancellationToken ct)
    {
        if (!Directory.Exists(dir)) return 0;
        int sent = 0;
        foreach (var f in new DirectoryInfo(dir).GetFiles("report-*.json").OrderBy(f => f.Name))
        {
            BugReport? r;
            try { r = JsonSerializer.Deserialize<BugReport>(await File.ReadAllTextAsync(f.FullName, ct).ConfigureAwait(false)); }
            catch (JsonException) { f.Delete(); continue; }
            if (r is null) { f.Delete(); continue; }
            using var request = new HttpRequestMessage(HttpMethod.Post, relay) { Content = JsonContent.Create(r.Bounded(), options: Json) };
            request.Headers.UserAgent.Add(new System.Net.Http.Headers.ProductInfoHeaderValue("GlobalAutocorrect", r.AppVersion.Length > 0 ? r.AppVersion : "1"));
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            int code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode) { f.Delete(); sent++; }
            else if (code is 400 or 413 or 415 or 422) f.Delete();   // never acceptable: don't retry forever
            else break;                                                // the relay can't take it now: try later
        }
        return sent;
    }
}
