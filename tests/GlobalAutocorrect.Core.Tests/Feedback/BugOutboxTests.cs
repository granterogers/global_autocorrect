using System.Net;
using GlobalAutocorrect.Core.Feedback;
using GlobalAutocorrect.Core.Learning;
using Xunit;

namespace GlobalAutocorrect.Core.Tests.Feedback;

/// <summary>D236: reports wait on this PC until the relay takes them. All text here is made up (8.6).</summary>
public sealed class BugOutboxTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gac-outbox-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class Relay(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        public int Calls;
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(answers[Math.Min(Calls++, answers.Length - 1)]);
        }
    }

    private static BugReport Report(string text) => new() { AppVersion = "2.16.0", Description = text };

    private static readonly Uri Url = new("https://relay.example/report");

    [Fact]
    public async Task R8_5_D236_TakenReportsLeaveTheOutboxAndRefusedOnesAreDropped()
    {
        var box = new BugOutbox(_dir);
        box.Add(Report("first"));
        box.Add(Report("second") with { CreatedUtc = DateTimeOffset.UtcNow.AddSeconds(1) });
        var relay = new Relay(HttpStatusCode.Accepted, HttpStatusCode.UnprocessableEntity);
        Assert.Equal(1, await box.SendAsync(Url, new HttpClient(relay), CancellationToken.None));
        Assert.Equal(2, relay.Calls);
        Assert.Equal(0, box.Waiting);
        Assert.Contains("first", relay.Bodies[0]);
    }

    [Fact]
    public async Task R8_5_D236_ARelayThatCantTakeItNowKeepsItForLater()
    {
        var box = new BugOutbox(_dir);
        box.Add(Report("waiting"));
        Assert.Equal(0, await box.SendAsync(Url, new HttpClient(new Relay(HttpStatusCode.ServiceUnavailable)), CancellationToken.None));
        Assert.Equal(1, box.Waiting);
        Assert.Equal(1, await box.SendAsync(Url, new HttpClient(new Relay(HttpStatusCode.Accepted)), CancellationToken.None));
        Assert.Equal(0, box.Waiting);
    }

    [Fact]
    public void R8_5_D236_AtMostTwentyWaitAndHugeTextIsCut()
    {
        var box = new BugOutbox(_dir);
        for (int i = 0; i < 25; i++) box.Add(Report("r" + i) with { CreatedUtc = DateTimeOffset.UtcNow.AddSeconds(i) });
        Assert.Equal(20, box.Waiting);
        var b = Report(new string('x', 9000)).Bounded();
        Assert.Equal(BugReport.MaxTextChars, b.Description.Length);
        Assert.Contains("(no typed text)", b.Preview());
    }

    [Theory]
    [InlineData("https://relay.example/report", true)]
    [InlineData("http://relay.example/report", false)]
    [InlineData("https://user:pw@relay.example/report", false)]
    [InlineData("https://relay.example:8443/report", false)]
    public void R8_5_D236_TheBrainNamesTheRelayOnlyOverHttps(string url, bool kept)
    {
        var brain = Brain.Parse($$"""{ "format": 1, "updated": "2026-12-08T00:00:00Z", "reportUrl": "{{url}}" }""");
        Assert.NotNull(brain);
        Assert.Equal(kept ? url : null, brain!.ReportUrl);
    }
}
