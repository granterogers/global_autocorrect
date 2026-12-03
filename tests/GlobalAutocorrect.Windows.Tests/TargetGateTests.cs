using GlobalAutocorrect.Core.Targets;
using GlobalAutocorrect.Windows.Targets;
using GlobalAutocorrect.Windows.Uia;
using Xunit;

namespace GlobalAutocorrect.Windows.Tests;

public class TargetGateTests
{
    private static UiaSnapshot Snap(string process, string controlType = "edit", int pid = 1234) =>
        new(ReadStatus.Ok, "", "", "TextPattern2", pid, process, controlType, "", null);

    [Fact]
    public void R8_4_DefaultsExcludeTerminalsEditorsPasswordManagersRemoteDesktop()
    {
        var ex = new AppExclusions(AppExclusions.Defaults);
        foreach (var name in new[] { "WindowsTerminal", "cmd", "pwsh", "Code", "devenv", "KeePassXC", "1Password", "mstsc", "AnyDesk", "steam" })
        {
            Assert.True(ex.IsExcludedProcess(name), name);
        }
        Assert.True(ex.IsExcludedProcess("windowsterminal"));
        Assert.True(ex.IsExcludedProcess("BITWARDEN"));
        Assert.False(ex.IsExcludedProcess("WINWORD"));
        Assert.False(ex.IsExcludedProcess("notepad"));
    }

    [Fact]
    public void R8_4_ListIsEditable()
    {
        var ex = new AppExclusions(["Foo"]);
        Assert.True(ex.IsExcludedProcess("Foo"));
        Assert.True(ex.IsExcludedProcess("foo"));
        Assert.False(ex.IsExcludedProcess("WindowsTerminal"));
    }

    [Fact]
    public void R8_4_ExcelCellsExcluded()
    {
        Assert.True(AppExclusions.IsExcelCell(Snap("EXCEL", "data item")));
        Assert.True(AppExclusions.IsExcelCell(Snap("excel", "Cell")));
        Assert.False(AppExclusions.IsExcelCell(Snap("WINWORD", "document")));
        Assert.False(AppExclusions.IsExcelCell(Snap("EXCEL", "edit")));
    }

    [Fact]
    public void R10_8_OwnProcessIsNotElevatedAboveItself()
    {
        Assert.False(IntegrityLevel.IsElevatedAboveUs(Environment.ProcessId));
        Assert.True(IntegrityLevel.Current >= 0x2000);
    }

    [Fact]
    public void R10_8_InaccessibleProcessCountsAsElevated()
    {
        // pid 4 is the System process: not openable from a normal process.
        Assert.True(IntegrityLevel.IsElevatedAboveUs(4));
    }

    [Fact]
    public void R10_8_GateReportsElevated()
    {
        var gate = TargetGate.Create(new AppExclusions([]), isElevated: pid => pid == 99, foregroundIsFullScreen: () => false);
        Assert.Equal(TargetStatus.Elevated, gate(Snap("notepad", pid: 99)));
        Assert.Null(gate(Snap("notepad", pid: 100)));
    }

    [Fact]
    public void R8_3_R8_4_R10_8_D67_OnlyFieldsTheAppCorrectsCanStartTheModelLoading()
    {
        var gate = TargetGate.Create(new AppExclusions(AppExclusions.Defaults), isElevated: pid => pid == 99, foregroundIsFullScreen: () => false);
        const int own = 4242;
        Assert.True(UiaTextTarget.Correctable(Snap("notepad"), gate, own));
        Assert.True(UiaTextTarget.Correctable(Snap("notepad"), null, own));
        Assert.False(UiaTextTarget.Correctable(UiaSnapshot.Fail(ReadStatus.Password, 1234, "msedge"), gate, own));   // 8.3
        Assert.False(UiaTextTarget.Correctable(UiaSnapshot.Fail(ReadStatus.NoTextPattern, 1234, "explorer"), gate, own));
        Assert.False(UiaTextTarget.Correctable(UiaSnapshot.Fail(ReadStatus.CaretUnknown, 1234, "notepad"), gate, own));
        Assert.False(UiaTextTarget.Correctable(null, gate, own));
        Assert.False(UiaTextTarget.Correctable(Snap("WindowsTerminal"), gate, own));   // 8.4
        Assert.False(UiaTextTarget.Correctable(Snap("EXCEL", "data item"), gate, own));
        Assert.False(UiaTextTarget.Correctable(Snap("notepad", pid: 99), gate, own));   // 10.8
        Assert.False(UiaTextTarget.Correctable(Snap("GlobalAutocorrect", pid: own), gate, own));   // the app's own windows
    }

    [Fact]
    public void R8_3_GateAllowsNormalApps()
    {
        var gate = TargetGate.Create(new AppExclusions(AppExclusions.Defaults), isElevated: _ => false, foregroundIsFullScreen: () => false);
        Assert.Null(gate(Snap("WINWORD", "document")));
        Assert.Null(gate(Snap("notepad")));
        Assert.Equal(TargetStatus.Excluded, gate(Snap("WindowsTerminal")));
        Assert.Equal(TargetStatus.Excluded, gate(Snap("EXCEL", "data item")));

        var fullScreen = TargetGate.Create(new AppExclusions([]), isElevated: _ => false, foregroundIsFullScreen: () => true);
        Assert.Equal(TargetStatus.Excluded, fullScreen(Snap("notepad")));
    }

    [Theory]
    [InlineData("Code", "● notes.md - project - Visual Studio Code", true)]
    [InlineData("Code", "README.markdown - docs - Visual Studio Code", true)]
    [InlineData("Code", "Untitled-1 - Visual Studio Code", true)]
    [InlineData("Code", "Program.cs - GlobalAutocorrect - Visual Studio Code", false)]
    [InlineData("Code", "settings.json - Visual Studio Code", false)]
    [InlineData("Code", "Welcome - Visual Studio Code", false)]
    [InlineData("notepad++", "*new 1 - Notepad++", true)]
    [InlineData("notepad++", @"C:\Users\me\todo.txt - Notepad++", true)]
    [InlineData("notepad++", @"*C:\src\app.py - Notepad++", false)]
    [InlineData("WindowsTerminal", "notes.md", false)]   // only code editors have the exception: a terminal stays excluded
    public void R8_4_D198_ACodeEditorIsCorrectedOnlyOnAProseFile(string process, string title, bool corrected)
    {
        var gate = TargetGate.Create(new AppExclusions(AppExclusions.Defaults), isElevated: _ => false, foregroundIsFullScreen: () => false, foregroundTitle: () => title);
        Assert.Equal(corrected ? null : TargetStatus.Excluded, gate(Snap(process)));
    }
    private static UiaSnapshot Control(string process, int controlTypeId, ReadStatus status = ReadStatus.Ok) =>
        new(status, "", "", "TextPattern2", 1234, process, "", "", null, ControlTypeId: controlTypeId);

    [Theory]
    [InlineData("AnyDesk", 50004, true)]        // its chat box
    [InlineData("AnyDesk", 50033, false)]       // a pane: the remote screen
    [InlineData("AnyDesk", 50030, false)]       // a document
    [InlineData("TeamViewer", 50004, true)]
    [InlineData("mstsc", 50033, false)]
    [InlineData("KeePass", 50004, false)]       // only remote-desktop apps: a password manager's boxes stay excluded
    public void R8_4_D214_ARemoteDesktopAppIsCorrectedOnlyInItsOwnTextBox(string process, int controlTypeId, bool corrected)
    {
        var gate = TargetGate.Create(new AppExclusions(AppExclusions.Defaults), isElevated: _ => false, foregroundIsFullScreen: () => false, foregroundTitle: () => "AnyDesk");
        Assert.Equal(corrected ? null : TargetStatus.Excluded, gate(Control(process, controlTypeId)));
    }

    [Fact]
    public void R8_4_D214_TheBrainCanSwitchItOff()
    {
        var gate = TargetGate.Create(new AppExclusions(AppExclusions.Defaults), isElevated: _ => false, foregroundIsFullScreen: () => false, foregroundTitle: () => "AnyDesk");
        try
        {
            GlobalAutocorrect.Core.Learning.Tunables.Apply(new Dictionary<string, double> { ["Apps.RemoteDesktopTextBoxes"] = 0 });
            Assert.Equal(TargetStatus.Excluded, gate(Control("AnyDesk", 50004)));
        }
        finally { GlobalAutocorrect.Core.Learning.Tunables.Apply(null); }
    }
}
