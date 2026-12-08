using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GlobalAutocorrect.App.Services;
using GlobalAutocorrect.Core.Feedback;

namespace GlobalAutocorrect.App.ViewModels;

/// <summary>
/// D236, user: "a person can 'send an error' and they can simply paste a screenshot, or paste text that was wrong, or
/// describe the issue", and "If it's a bug, then it should be something that's uploaded to a server ... their local
/// software should try to fix it as well ... if they're training it to do a particular thing, then it should stay on
/// their own local PC". Two buttons: "Teach it" (rules kept on this PC only) and "Report a bug" (shown in full, then
/// sent only when the user presses Send; whatever can be fixed on this PC is fixed at once too).
/// </summary>
public sealed partial class ReportViewModel : ObservableObject
{
    private readonly IFeedbackService _feedback;
    private readonly string? _program;
    private IReadOnlyList<string> _events = [];

    [ObservableProperty] private string _wrote = "";
    [ObservableProperty] private string _wanted = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private byte[]? _screenshotPng;
    [ObservableProperty] private bool _confirmingBug;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _preview = "";

    /// <param name="program">The program the user was typing in before opening the window (sent with a bug report).</param>
    public ReportViewModel(IFeedbackService feedback, string? program)
    {
        _feedback = feedback;
        _program = program;
        UpdateRules();
    }

    /// <summary>The rules "Teach it" would add, worked out from "what it wrote" and "what you wanted".</summary>
    public ObservableCollection<PersonalRule> Rules { get; } = [];

    public bool CanTeach => Rules.Count > 0;

    public bool HasScreenshot => ScreenshotPng is not null;

    /// <summary>Under the Teach button: what it will do, or why there's nothing to teach.</summary>
    public string TeachHint =>
        Wrote.Trim().Length == 0 || Wanted.Trim().Length == 0 ? "Fill in what it wrote and what you wanted, and the rule appears here."
        : Rules.Count > 0 ? "Teaching will: " + string.Join("; ", Rules.Select(r => r.Describe)) + "."
        : string.Equals(Wrote.Trim(), Wanted.Trim(), StringComparison.Ordinal) ? "Those are the same."
        : "Nothing to teach: the words are all real words, so getting it right depends on the sentence. Please report it as a bug instead.";

    public bool CanReport => Description.Trim().Length > 0 || Wrote.Trim().Length > 0 || ScreenshotPng is not null;

    partial void OnWroteChanged(string value) => UpdateRules();
    partial void OnWantedChanged(string value) => UpdateRules();
    partial void OnDescriptionChanged(string value) => OnPropertyChanged(nameof(CanReport));

    partial void OnScreenshotPngChanged(byte[]? value)
    {
        OnPropertyChanged(nameof(HasScreenshot));
        OnPropertyChanged(nameof(CanReport));
    }

    private void UpdateRules()
    {
        Rules.Clear();
        if (Wrote.Trim().Length > 0 && Wanted.Trim().Length > 0)
            foreach (var r in PersonalRules.Suggest(Wrote, Wanted, _feedback.IsKnownWord)) Rules.Add(r);
        OnPropertyChanged(nameof(CanTeach));
        OnPropertyChanged(nameof(TeachHint));
        OnPropertyChanged(nameof(CanReport));
    }

    [RelayCommand]
    private void Teach()
    {
        if (!CanTeach) return;
        _feedback.AddRules(Rules.ToList());
        Status = $"Taught: {string.Join("; ", Rules.Select(r => r.Describe))}. It works now, on this PC only. You can remove it on the Dictionary page in Settings.";
    }

    [RelayCommand]
    private void RemoveScreenshot() => ScreenshotPng = null;

    /// <summary>Shows exactly what would be sent; nothing goes until <see cref="SendBug"/>.</summary>
    [RelayCommand]
    private void ReviewBug()
    {
        if (!CanReport) return;
        _events = _feedback.RecentEvents();
        Preview = Build().Bounded().Preview();
        ConfirmingBug = true;
    }

    [RelayCommand]
    private void CancelBug() => ConfirmingBug = false;

    [RelayCommand]
    private void SendBug()
    {
        if (!ConfirmingBug) return;
        _feedback.SendReport(Build());
        ConfirmingBug = false;
        string local = "";
        if (Rules.Count > 0)
        {
            _feedback.AddRules(Rules.ToList());   // fixed on this PC now; the report fixes it for everyone
            local = $" Fixed on this PC in the meantime: {string.Join("; ", Rules.Select(r => r.Describe))}.";
        }
        Status = "Thank you. Your report is on its way to the developers, who'll use it to fix this for everyone." + local;
    }

    private BugReport Build() => new()
    {
        AppVersion = _feedback.AppVersion,
        Program = _program,
        Description = Description.Trim(),
        Wrote = Wrote.Trim().Length > 0 ? Wrote.Trim() : null,
        Wanted = Wanted.Trim().Length > 0 ? Wanted.Trim() : null,
        ScreenshotPng = ScreenshotPng is { } png ? Convert.ToBase64String(png) : null,
        RecentEvents = [.. _events],
    };
}
