using GlobalAutocorrect.Core.Feedback;

namespace GlobalAutocorrect.App.Services;

/// <summary>D236: what the "Report a problem" window needs from the app.</summary>
public interface IFeedbackService
{
    /// <summary>The dictionary or the personal dictionary knows the word.</summary>
    bool IsKnownWord(string word);

    /// <summary>Rules taught on this PC, used at once, never sent.</summary>
    void AddRules(IEnumerable<PersonalRule> rules);

    /// <summary>Queues a report the user chose to send (sent when the relay can take it).</summary>
    void SendReport(BugReport report);

    /// <summary>What the app did in the last 90 seconds (D126; never text).</summary>
    IReadOnlyList<string> RecentEvents();

    string AppVersion { get; }
}
