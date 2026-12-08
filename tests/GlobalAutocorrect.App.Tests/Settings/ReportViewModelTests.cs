using GlobalAutocorrect.App.Services;
using GlobalAutocorrect.App.ViewModels;
using GlobalAutocorrect.Core.Feedback;
using Xunit;

namespace GlobalAutocorrect.App.Tests.Settings;

/// <summary>D236 "Report a problem": teaching stays on this PC; a bug report is shown in full and sent only on Send.</summary>
public class ReportViewModelTests
{
    private sealed class FakeFeedback : IFeedbackService
    {
        public PersonalRules Rules { get; } = new(null);
        public List<BugReport> Sent { get; } = [];
        public int EventReads { get; private set; }
        public bool IsKnownWord(string word) => word.ToLowerInvariant() is "the" or "cat" or "sat" or "form" or "from" or "going" or "to";
        public void AddRules(IEnumerable<PersonalRule> rules) => Rules.Add(rules);
        public void SendReport(BugReport report) => Sent.Add(report);
        public IReadOnlyList<string> RecentEvents() { EventReads++; return ["layer=instant result=fixed"]; }
        public string AppVersion => "2.16.0";
    }

    [Fact]
    public void R8_5_D236_TeachAddsTheSuggestedRuleOnThisPcAndSendsNothing()
    {
        var f = new FakeFeedback();
        var vm = new ReportViewModel(f, "WhatsApp");
        Assert.False(vm.CanTeach);
        vm.Wrote = "teh cat sat";
        vm.Wanted = "the cat sat";
        Assert.True(vm.CanTeach);
        Assert.Contains("teh", vm.TeachHint);
        vm.TeachCommand.Execute(null);
        Assert.True(f.Rules.TryFix("teh", out var meant));
        Assert.Equal("the", meant);
        Assert.Empty(f.Sent);
        Assert.Equal(0, f.EventReads);
    }

    [Fact]
    public void R8_5_D236_RealWordMixUpsAreABugNotARule()
    {
        var vm = new ReportViewModel(new FakeFeedback(), null);
        vm.Wrote = "the form";
        vm.Wanted = "the from";
        Assert.False(vm.CanTeach);
        Assert.Contains("report it as a bug", vm.TeachHint);
        Assert.True(vm.CanReport);
    }

    [Fact]
    public void R8_5_D236_ABugIsShownFirstAndSentOnlyOnSend()
    {
        var f = new FakeFeedback();
        var vm = new ReportViewModel(f, "WhatsApp");
        Assert.False(vm.CanReport);
        vm.Description = "It changed my word";
        vm.Wrote = "teh cat";
        vm.Wanted = "the cat";
        vm.ScreenshotPng = [1, 2, 3];

        vm.SendBugCommand.Execute(null);   // not reviewed yet: nothing goes
        Assert.Empty(f.Sent);

        vm.ReviewBugCommand.Execute(null);
        Assert.True(vm.ConfirmingBug);
        Assert.Contains("It changed my word", vm.Preview);
        Assert.Empty(f.Sent);

        vm.CancelBugCommand.Execute(null);
        vm.SendBugCommand.Execute(null);
        Assert.Empty(f.Sent);

        vm.ReviewBugCommand.Execute(null);
        vm.SendBugCommand.Execute(null);
        var r = Assert.Single(f.Sent);
        Assert.Equal("WhatsApp", r.Program);
        Assert.Equal("2.16.0", r.AppVersion);
        Assert.Equal("teh cat", r.Wrote);
        Assert.NotNull(r.ScreenshotPng);
        Assert.Equal(["layer=instant result=fixed"], r.RecentEvents);
        Assert.True(f.Rules.TryFix("teh", out _));   // fixed on this PC in the meantime
        Assert.False(vm.ConfirmingBug);
    }

    [Fact]
    public void R8_5_D236_TaughtRulesAreListedOnTheDictionaryPageAndCanBeRemoved()
    {
        using var s = new FakeServices();
        using var vm = new DictionaryViewModel(s);
        Assert.False(vm.HasRules);
        s.Rules.Add([new PersonalRule(PersonalRule.Fix, "teh", "the"), new PersonalRule(PersonalRule.Keep, "gonna")]);
        vm.Refresh();
        Assert.True(vm.HasRules);
        Assert.Equal(["Never change “gonna”", "Always change “teh” to “the”"], vm.Rules.Select(r => r.Describe));
        vm.RemoveRuleCommand.Execute(vm.Rules[0]);
        Assert.False(s.Rules.Keeps("gonna"));
        Assert.Single(vm.Rules);
    }
}
