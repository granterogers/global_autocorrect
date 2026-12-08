using GlobalAutocorrect.Core.Dictionary;
using GlobalAutocorrect.Core.Settings;
using GlobalAutocorrect.Llm;

namespace GlobalAutocorrect.App.Services;

/// <summary>Adapts the running <see cref="AppHost"/> to the small interfaces the settings and first-run windows use.</summary>
public sealed class AppHostServices(AppHost host) : ISettingsService, IStatusSource, IFeedbackService
{
    public GlobalAutocorrect.Core.Prediction.PhraseMemory? Phrases => host.Phrases;   // D142
    public void SavePhrases() => host.SavePhrases(force: true);

    public AppSettings Settings => host.Settings;
    public PersonalDictionary Dictionary => host.Dictionary;
    public void Update(AppSettings settings) => host.UpdateSettings(settings);
    public bool LanguageInstalled(string code) => host.LanguageInstalled(code);   // D235
    public GlobalAutocorrect.Core.Feedback.PersonalRules Rules => host.Rules;   // D236

    // D236: "Report a problem".
    public bool IsKnownWord(string word) => host.IsKnownWord(word);
    public void AddRules(IEnumerable<GlobalAutocorrect.Core.Feedback.PersonalRule> rules) => host.Rules.Add(rules);
    public void SendReport(GlobalAutocorrect.Core.Feedback.BugReport report) => host.SendReport(report);
    public IReadOnlyList<string> RecentEvents() => host.RecentEvents();
    public string AppVersion => GlobalAutocorrect.App.ViewModels.AboutViewModel.InstalledVersion;
    public Task InstallLanguageAsync(string code, CancellationToken ct) => host.InstallLanguageAsync(code, ct);

    public bool Paused => host.Paused;
    public ServerState ModelState => host.ModelState;
    public ServerInfo? ModelInfo => host.ModelInfo;
    public double TypicalLatencyMs => host.TypicalLatencyMs;
    public long CorrectionsToday => host.CorrectionsToday;
    public IReadOnlyList<string> LightApps => host.ReadCost.LightApps;   // D97

    // UpdateSettings, SetPaused and model changes all raise StateChanged, so one event serves both interfaces.
    public event Action? StateChanged
    {
        add => host.StateChanged += value;
        remove => host.StateChanged -= value;
    }

    event Action? ISettingsService.Changed
    {
        add => host.StateChanged += value;
        remove => host.StateChanged -= value;
    }
}
