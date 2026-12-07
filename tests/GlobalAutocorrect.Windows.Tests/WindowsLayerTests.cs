using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GlobalAutocorrect.Windows.Input;
using GlobalAutocorrect.Windows.Native;
using GlobalAutocorrect.Windows.Overlay;
using GlobalAutocorrect.Windows.Uia;
using GlobalAutocorrect.Windows.Write;
using Xunit;
using static GlobalAutocorrect.Windows.Native.NativeMethods;
using Path = System.IO.Path;

namespace GlobalAutocorrect.Windows.Tests;

/// <summary>Windows-layer checks that need no keyboard or screen. Live behaviour is covered by Spike B and E2E.</summary>
public sealed class WindowsLayerTests
{
    private static string Repo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "GlobalAutocorrect.slnx"))) d = d.Parent;
        return d!.FullName;
    }

    private static IEnumerable<string> Sources(string under) =>
        Directory.EnumerateFiles(Path.Combine(Repo(), under), "*.cs", SearchOption.AllDirectories)
                 .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    // ---- SendInput writer (10.3.c, 10.7) ------------------------------------------------------------

    [Fact]
    public void R10_7_a_OneBatchMovesLeftDeletesTypesAndMovesBack_R10_3_c()
    {
        var batch = SendInputWriter.Tagged.BuildEditBatch(caretDistance: 3, deleteCount: 2, replacement: "ab");
        // Shift aside: with Caps Lock on, the writer holds Shift to type lower case (found with this PC's Caps Lock on).
        ushort[] vks = batch.Where(i => (i.U.ki.dwFlags & KEYEVENTF_KEYUP) == 0).Select(i => i.U.ki.wVk)
            .Where(vk => vk is not (0x10 or 0xA0 or 0xA1)).ToArray();
        Assert.Equal([VK_LEFT, VK_LEFT, VK_LEFT, VK_BACK, VK_BACK], vks[..5]);
        Assert.Equal([VK_RIGHT, VK_RIGHT, VK_RIGHT], vks[^3..]);
        Assert.Equal(2, vks.Length - 8);   // two typed characters in between
        Assert.Equal(batch.Length, batch.Count(i => i.type == INPUT_KEYBOARD));
    }

    [Fact]
    public void R4_8_a_HeldModifiersAreReleasedForTheBatchAndRestoredAfter_R4_8_b()
    {
        // The user still holds Ctrl+Alt from the global undo shortcut while our batch goes out.
        var writer = new SendInputWriter(InjectionTag.Value) { IsKeyDown = vk => vk is VK_LCONTROL or VK_LMENU };
        var batch = writer.BuildEditBatch(1, 1, "a");
        bool Up(INPUT i) => (i.U.ki.dwFlags & KEYEVENTF_KEYUP) != 0;
        Assert.Equal((VK_LCONTROL, true), (batch[0].U.ki.wVk, Up(batch[0])));
        Assert.Equal((VK_LMENU, true), (batch[1].U.ki.wVk, Up(batch[1])));
        Assert.Equal((VK_LMENU, false), (batch[^2].U.ki.wVk, Up(batch[^2])));
        Assert.Equal((VK_LCONTROL, false), (batch[^1].U.ki.wVk, Up(batch[^1])));
        // Nothing in between is sent while a modifier is down.
        Assert.DoesNotContain(batch[2..^2], i => i.U.ki.wVk is VK_LCONTROL or VK_LMENU or VK_RCONTROL or VK_RMENU);
        Assert.DoesNotContain(batch, i => i.U.ki.wVk is VK_LWIN or VK_RWIN);
    }

    [Fact]
    public void R10_7_b_EveryInjectedEventCarriesOurTag()
    {
        var tagged = SendInputWriter.Tagged.BuildEditBatch(5, 3, "Hello, World!");
        Assert.All(tagged, i => Assert.Equal(InjectionTag.Value, i.U.ki.dwExtraInfo));
        var untagged = new SendInputWriter(0).BuildTyping("abc");
        Assert.All(untagged, i => Assert.Equal((nuint)0, i.U.ki.dwExtraInfo));
    }

    [Fact]
    public void R10_7_a_ArrowKeysAreSentAsTheNavigationCluster()
    {
        var batch = SendInputWriter.Tagged.BuildEditBatch(1, 0, "");
        Assert.All(batch, i => Assert.True((i.U.ki.dwFlags & KEYEVENTF_EXTENDEDKEY) != 0));
    }

    [Fact]
    public void R10_7_c_NeverUsesValuePatternSetValue_R10_6_c()
    {
        // Any real use of UIA's value pattern needs its interface or its id (10002, UIA_ValuePatternId): neither may
        // appear, whether to write (10.7.c) or to guess the caret (10.6.c). Comments saying "never" are fine.
        foreach (var f in Sources("src"))
        {
            string text = File.ReadAllText(f);
            Assert.DoesNotContain("IUIAutomationValuePattern", text);
            Assert.DoesNotContain("UIA_ValuePatternId", text);
            Assert.DoesNotMatch(new Regex(@"GetCurrentPattern\(\s*10002\s*\)"), text);
        }
    }

    [Fact]
    public void R10_6_b_ReadsAWindowAroundTheCaretNotTheWholeDocument()
    {
        string reader = File.ReadAllText(Path.Combine(Repo(), "src", "GlobalAutocorrect.Windows", "Uia", "UiaReader.cs"));
        // D88 uses the field's range only as an end to move to; its own text is never read.
        Assert.DoesNotMatch(@"DocumentRange\s*\??\.\s*GetText|field\s*\.\s*GetText", reader);
        Assert.Matches(@"toStart\.GetText\(beforeChars \+ 1\)", reader);   // capped, not the field's whole start
        Assert.Matches(@"toEnd\.GetText\(afterChars\)", reader);
        Assert.Contains("MoveEndpointByUnit", reader);
    }

    [Fact]
    public void R8_4_ExcelCellsAreRecognisedInAnyDisplayLanguage()
    {
        // A German Windows names the control type "Datenelement"; the id is the same everywhere.
        var cell = new UiaSnapshot(ReadStatus.Ok, "", "", "Selection", 1, "EXCEL", "Datenelement", "x", null, 50029);
        Assert.True(GlobalAutocorrect.Windows.Targets.AppExclusions.IsExcelCell(cell));
        var formulaBar = cell with { ControlType = "Bearbeiten", ControlTypeId = 50004 };   // Edit
        Assert.False(GlobalAutocorrect.Windows.Targets.AppExclusions.IsExcelCell(formulaBar));
    }

    // ---- No special cases (4.1.a, 2.10, 5.1.d) ---------------------------------------------------------

    [Fact]
    public void R4_1_a_NoAppIsSpecialCasedOutsideTheExclusionList()
    {
        // The correction path (Core and the Windows layer) must never branch on which app it is in; only the
        // exclusion list names apps. Comments are ignored, and so are comparisons with UIA's FrameworkId (D53): "Chrome"
        // there is the Chromium engine that Edge, Chrome, Teams, Slack and every Electron app share, not an app.
        string[] apps = ["notepad", "winword", "outlook", "msedge", "chrome", "firefox", "slack", "teams"];
        var files = Sources(Path.Combine("src", "GlobalAutocorrect.Core")).Concat(Sources(Path.Combine("src", "GlobalAutocorrect.Windows")))
            .Where(f => !f.EndsWith("AppExclusions.cs", StringComparison.Ordinal));
        foreach (var f in files)
        {
            string code = string.Join('\n', File.ReadLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)
                && !Regex.IsMatch(l, "FrameworkId\\s*==\\s*\"Chrome\"")));
            foreach (Match m in Regex.Matches(code, "\"([A-Za-z]+)(\\.exe)?\""))
                Assert.DoesNotContain(m.Groups[1].Value.ToLowerInvariant(), apps);
        }
    }

    [Fact]
    public void R2_10_NoWordSpecificCorrectionTable()
    {
        // A table of typo → fix pairs would be a word-specific rule; corrections must come from the mechanisms.
        var pair = new Regex("\\[\"[a-z]+\"\\]\\s*=\\s*\"[a-z]+\"");
        foreach (var f in Sources(Path.Combine("src", "GlobalAutocorrect.Core")))
            Assert.DoesNotMatch(pair, File.ReadAllText(f));
    }

    [Fact]
    public void R5_1_d_LlamaSharpIsNotUsed()
    {
        foreach (var f in Directory.EnumerateFiles(Repo(), "*.csproj", SearchOption.AllDirectories).Append(Path.Combine(Repo(), "Directory.Packages.props")))
            Assert.DoesNotContain("LLamaSharp", File.ReadAllText(f), StringComparison.OrdinalIgnoreCase);
    }

    // ---- Key translation (4.2) -------------------------------------------------------------------------

    [Fact]
    public void R4_2_TranslatesKeysToTextWithoutCorruptingMemory()
    {
        // Regression: ToUnicodeEx once marshalled its buffer as ANSI and overran the native heap on every key.
        var tr = new KeyTranslator();
        var typed = new System.Text.StringBuilder();
        for (int i = 0; i < 5000; i++)
        {
            uint vk = (uint)('A' + i % 26);
            foreach (var k in tr.Translate(new RawInput(RawKind.Key, vk, MapVirtualKeyW(vk, MAPVK_VK_TO_VSC), 0, true, false, i, i)))
                if (k.Kind == GlobalAutocorrect.Core.Session.KeyKind.Char) typed.Append(k.Char);
            _ = tr.Translate(new RawInput(RawKind.Key, vk, 0, 0, false, false, i, i)).ToList();
        }
        Assert.StartsWith("abcdefghijklmnopqrstuvwxyz", typed.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5000, typed.Length);
        GC.Collect();   // a corrupted heap tends to fail here
        GC.WaitForPendingFinalizers();
    }

    [Fact]
    public void R4_2_D149_ACharacterTypedWithNoKeyIsRecorded()
    {
        // The emoji panel, an IME or a Unicode typing tool sends VK_PACKET with the character in the scan code.
        var tr = new KeyTranslator();
        var k = tr.Translate(new RawInput(RawKind.Key, VK_PACKET, '£', 0, true, false, 1, 1)).Single();
        Assert.Equal(GlobalAutocorrect.Core.Session.KeyKind.Char, k.Kind);
        Assert.Equal('£', k.Char);
    }

    [Fact]
    public void R4_2_PasteAndInjectedInputBreakTheSession_R14_4()
    {
        var tr = new KeyTranslator();
        Assert.Equal(GlobalAutocorrect.Core.Session.KeyKind.Foreign,
            tr.Translate(new RawInput(RawKind.Key, 'A', 0x1E, 0x10, true, true, 1, 1)).Single().Kind);
        _ = tr.Translate(new RawInput(RawKind.Key, VK_LCONTROL, 0x1D, 0, true, false, 2, 2)).ToList();
        Assert.Equal(GlobalAutocorrect.Core.Session.KeyKind.Paste,
            tr.Translate(new RawInput(RawKind.Key, 'V', 0x2F, 0, true, false, 3, 3)).Single().Kind);
    }

    // ---- UIA isolation (10.3.b) ------------------------------------------------------------------------

    [Fact]
    public void R10_3_b_AHungUiaCallIsAbandonedAndTheWorkerReplaced()
    {
        using var worker = new UiaWorker(timeoutMs: 300) { CooldownMs = 0 };
        var sw = Stopwatch.StartNew();
        int r = worker.Invoke(_ => { Thread.Sleep(10_000); return 1; }, onTimeout: -1);
        sw.Stop();
        Assert.Equal(-1, r);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(1, worker.Replacements);
        Assert.Equal(2, worker.Invoke(_ => 2, onTimeout: -1));   // the fresh thread works
    }

    [Fact]
    public void R10_3_b_AReadThatThrowsIsCantReadNotACrash()
    {
        // UIA timeouts arrive as TimeoutException, access denied as UnauthorizedAccessException: neither may escape.
        using var worker = new UiaWorker(timeoutMs: 1000);
        Assert.Equal(-1, worker.Invoke<int>(_ => throw new TimeoutException(), onTimeout: -1));
        Assert.Equal(-1, worker.Invoke<int>(_ => throw new UnauthorizedAccessException(), onTimeout: -1));
        Assert.Equal(5, worker.Invoke(_ => 5, onTimeout: -1));   // and the worker carries on
    }

    [Fact]
    public void R10_3_b_AfterAHangItBacksOffInsteadOfLeakingAThreadPerKey()
    {
        using var worker = new UiaWorker(timeoutMs: 200) { CooldownMs = 2000 };
        worker.Invoke(_ => { Thread.Sleep(5000); return 1; }, onTimeout: -1);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) Assert.Equal(-1, worker.Invoke(_ => 1, onTimeout: -1));
        Assert.True(sw.ElapsedMilliseconds < 500, "calls during the cool-down must return at once");
        Assert.Equal(1, worker.Replacements);
    }

    // ---- Hook and arms (10.3.a, 7.4, 4.8.a) ---------------------------------------------------------------

    [Fact]
    public void R10_3_a_HookInstallsAndRemovesWithoutBlocking()
    {
        var sw = Stopwatch.StartNew();
        using (var hook = new KeyboardHook()) hook.Start();
        Assert.True(sw.ElapsedMilliseconds < 3000);
    }

    [Theory]
    [InlineData(19.0, 1.17, 16.24)]   // Consolas (Notepad): line height is 1.17 × the font size
    [InlineData(20.0, 1.33, 15.04)]   // Segoe UI
    [InlineData(20.0, 0.0, 15.04)]    // font unknown: Segoe UI's spacing
    public void R7_6_TheSuggestionUsesTheFieldsFontSize(double caretDips, double lineSpacing, double expected)
    {
        // User feedback: the suggestion was a fixed 72% of the caret, so it didn't match the text in Notepad.
        Assert.Equal(expected, GlobalAutocorrect.Windows.Overlay.SuggestionOverlay.FontSizeFor(caretDips, lineSpacing), 2);
    }

    [Theory]
    [InlineData(25.0, 16.0, 16.0)]   // Intercom-like: a line-tall caret (line-height 1.55) and 12 pt text: the text's size
    [InlineData(17.0, 16.0, 16.0)]   // a caret one em tall (CKEditor): the same
    [InlineData(40.0, 16.0, 40.0)]   // the page is zoomed and the app reports the unzoomed size: the caret decides
    public void R7_6_D79_TheFieldsOwnFontSizeWinsWhenItFitsTheCaret(double caretDips, double fieldDips, double expected) =>
        Assert.Equal(expected, GlobalAutocorrect.Windows.Overlay.SuggestionOverlay.FontSizeFor(caretDips, 1.15, caretIsFontHeight: true, fieldFontDips: fieldDips), 2);

    /// <summary>D85: measured on the user's PC at 125%: Notepad's UIA caret 42 px tall at y 229, its real caret 22 px at y 249.</summary>
    [Fact]
    public void R7_6_D85_TheSystemCaretWinsWhenUiaReportsATallerBoxForTheSameCaret()
    {
        var picked = SystemCaret.Pick((542, 229, 1, 42), (542, 249, 1, 22));
        Assert.Equal((542.0, 249.0, 1.0, 22.0), picked);
    }

    [Theory]
    [InlineData(300, 249, 22)]   // somewhere else on screen: a different caret (another window's), UIA stays
    [InlineData(542, 229, 40)]   // the same height, near enough: UIA stays
    [InlineData(542, 300, 22)]   // below UIA's box: not the same caret
    public void R7_6_D85_OtherwiseUiaCaretStays(double sx, double sy, double sh) =>
        Assert.Equal((542.0, 229.0, 1.0, 42.0), SystemCaret.Pick((542, 229, 1, 42), (sx, sy, 1, sh)));

    [Theory]
    [InlineData("Chrome_WidgetWin_1", true)]             // the engine's window: WebView2, Chrome, Edge and Electron alike
    [InlineData("Chrome_WidgetWin_0", true)]
    [InlineData("WinUIDesktopWin32WindowClass", false)]  // the WinUI 3 frame that hosts it
    [InlineData("Notepad", false)]
    public void R10_6_D87_TheBrowserEnginesWindowIsKnownByItsClass(string className, bool browser) =>
        Assert.Equal(browser, HostedBrowser.IsBrowserWindow(className));

    [Fact]
    public void R10_6_D87_AProcessHostingNoBrowserEngineHasNoHostedWindows() =>
        Assert.Empty(HostedBrowser.BrowserWindows(Environment.ProcessId));

    /// <summary>
    /// D87, measured on the user's PC: WhatsApp's UIA focus stops at its WinUI frame, while its WebView2 engine's own
    /// window holds the message box with the focus. Where an app on this PC hosts an engine like that, the focused
    /// element is found in it. Skipped where none is running (the CI runners).
    /// </summary>
    [Fact]
    public void R10_6_D87_AHostedBrowsersFocusedElementIsFound()
    {
        var hosts = Process.GetProcesses().Where(p => p.Id != Environment.ProcessId && p.MainWindowHandle != 0)
            .Where(p => HostedBrowser.HostsBrowserInside(p.MainWindowHandle, p.Id) && HostedBrowser.BrowserWindows(p.Id).Length > 0).ToList();
        if (hosts.Count == 0) Assert.Skip("no app on this PC hosts a browser engine");
        var reader = new UiaReader();
        // Whether anything inside has the focus depends on the moment (in the background the engine may report none);
        // whatever is found must be the engine's element, never the frame's.
        var found = hosts.Select(p => (Host: p.Id, Element: new HostedBrowser().FocusedIn(reader.Automation, p.Id, p.MainWindowHandle)))
            .Where(f => f.Element is not null).ToList();
        Assert.All(found, f => Assert.NotEqual(f.Host, f.Element!.CurrentProcessId));

        // The frame of an app that only started a browser (this test's own process has no engine inside its window).
        Assert.False(HostedBrowser.HostsBrowserInside(Process.GetCurrentProcess().MainWindowHandle, Environment.ProcessId));
    }

    /// <summary>D88, measured in WhatsApp: 400 back from the caret ran out of the 138-character box into the chat above
    /// (10 objects, 25 line breaks), and 80 on ran into the send button (line breaks and objects).</summary>
    [Fact]
    public void R10_6_D88_TheTextAroundTheCaretIsTheFieldsOwn()
    {
        string chat = "See you then!\n￼ 13:54\n￼\n", box = "Thank you so much for reaching out";
        var (b, a) = CaretWindow.InField(chat + box, "\n￼\n￼", box, "", 400);
        Assert.Equal(box, b);
        Assert.Equal("", a);

        // The caret in the middle of the box: the rest of the box after it, nothing past the box.
        (b, a) = CaretWindow.InField(chat + "Thank you", " so much\n￼", "Thank you", " so much", 400);
        Assert.Equal(("Thank you", " so much"), (b, a));
    }

    [Theory]
    [InlineData("the end of a long letter", "Dear Sam, the start of the letter")]   // field longer than the window: its start isn't the window's end
    [InlineData("only a field", "only a field")]                                    // the field is the window already
    [InlineData("only a field", null)]                                              // couldn't read the field: the window stays
    public void R10_6_D88_OtherwiseTheUsualWindowStays(string before, string? fieldBefore) =>
        Assert.Equal((before, " and on"), CaretWindow.InField(before, " and on", fieldBefore, null, 400));

    /// <summary>D83: Intercom's reply box is read empty when focus lands; the font must still be learnt once typing starts.</summary>
    [Fact]
    public void R7_6_D83_AFieldFirstReadEmptyStillGetsItsFontOnceThereIsText()
    {
        var c = new FieldStyleCache();
        Assert.False(c.ShouldRead("box", ""));          // focus lands in the empty box: nothing to read the font from
        Assert.False(c.ShouldRead("box", "Hi All,\n"));  // just after Enter: the character before is a line break
        Assert.True(c.ShouldRead("box", "H"));           // the first letter
        c.Store("Arial", 10.5);
        Assert.False(c.ShouldRead("box", "Hi"));         // known: not asked again
        Assert.Equal(10.5, c.SizePt);
        Assert.True(c.ShouldRead("other", "x"));         // another field starts afresh
        Assert.Null(c.SizePt);
    }

    [Fact]
    public void R7_6_D83_AnAppThatNeverSaysItsSizeIsAskedOnlyAFewTimes()
    {
        var c = new FieldStyleCache();
        int asked = 0;
        for (int i = 0; i < 50; i++)
            if (c.ShouldRead("notepad", "abc")) { asked++; c.Store("Consolas", null); }
        Assert.Equal(FieldStyleCache.MaxTries, asked);
        Assert.Equal("Consolas", c.Font);                // an answer given once is kept
    }

    [Fact]
    public void R7_6_D53_InChromiumTheCaretHeightIsTheFontSize()
    {
        // CI measurement in CKEditor 5 (Edge, Arial): a 17 px caret beside 12 px capitals, i.e. a 17 px font. Dividing by
        // Arial's line spacing as for Notepad drew the suggestion at 14.8 px (10 px capitals).
        Assert.Equal(17.0, GlobalAutocorrect.Windows.Overlay.SuggestionOverlay.FontSizeFor(17.0, 1.15, caretIsFontHeight: true), 2);
        Assert.True(new UiaSnapshot(ReadStatus.Ok, "", "", "", 0, "", "", "", null, FrameworkId: "Chrome").CaretIsFontHeight);
        Assert.False(new UiaSnapshot(ReadStatus.Ok, "", "", "", 0, "", "", "", null, FrameworkId: "Win32").CaretIsFontHeight);
    }

    [Fact]
    public void R7_4_ModifiersDoNotCountAsAKeyInBetween()
    {
        // Shift (or any modifier) on its own must not cancel the Tab arm.
        foreach (ushort vk in new ushort[] { VK_CONTROL, VK_LCONTROL, VK_RCONTROL, VK_SHIFT, VK_LSHIFT, VK_MENU, VK_LWIN })
            Assert.True(KeyboardHook.IsModifier(vk));
        foreach (uint vk in new uint[] { 'Z', 'A', VK_TAB, VK_BACK, VK_LEFT })
            Assert.False(KeyboardHook.IsModifier(vk));
    }

    [Fact]
    public void R7_4_ArmIsOneShotAndOnlyForTheVeryNextKey()
    {
        var arm = new InputArm();
        arm.ArmAt(41);
        Assert.False(arm.TryConsume(42));   // a key arrived in between: stale
        arm.ArmAt(41);
        Assert.True(arm.TryConsume(41));
        Assert.False(arm.TryConsume(41));   // one shot
        arm.ArmAt(7);
        arm.Disarm();
        Assert.False(arm.TryConsume(7));
    }

    [Fact]
    public void R7_5_D221_EscapeTakesTheArmWithoutCountingAsAMissedTab()
    {
        var arm = new InputArm();
        arm.ArmAt(41);
        Assert.False(arm.TryConsumeFor(42));   // something came first: Escape goes to the app as ever
        Assert.Null(arm.TakeMiss());           // and it isn't logged as a Tab
        arm.ArmAt(41);
        Assert.True(arm.TryConsumeFor(41));    // the suggestion shows: Escape is its alone
        Assert.False(arm.TryConsume(41));      // and the Tab after it takes nothing
    }

    // ---- Overlay (10.3.d, 7.6) ------------------------------------------------------------------------------

    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int i);

    [Fact]
    public void R10_3_d_OverlayIsClickThroughNoActivateAndNotInAltTab_R7_6()
    {
        int ex = 0;
        bool visibleAfterShow = false, hiddenAfterHide = false;
        nint fgAfter = 0, overlay = 0;
        var t = new Thread(() =>
        {
            var o = new SuggestionOverlay(System.Windows.Media.Brushes.Gray);
            o.ShowAt("test", (-32000, -32000, 1, 16));   // off-screen: nothing flashes on the user's desktop
            overlay = new System.Windows.Interop.WindowInteropHelper(o).Handle;
            ex = GetWindowLongW(overlay, -20);
            fgAfter = GetForegroundWindow();
            visibleAfterShow = o.IsVisible;
            o.HideSuggestion();
            hiddenAfterHide = !o.IsVisible && !IsWindowVisible(new System.Windows.Interop.WindowInteropHelper(o).Handle);
            o.Close();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(10_000);
        Assert.True((ex & 0x20) != 0, "WS_EX_TRANSPARENT (click-through)");
        Assert.True((ex & 0x8000000) != 0, "WS_EX_NOACTIVATE");
        Assert.True((ex & 0x80) != 0, "WS_EX_TOOLWINDOW (not in Alt+Tab)");
        // Showing it never takes focus: the foreground isn't the overlay. (D187: not "the same window as before": since the
        // fast check runs the test projects at once (D186), another project's window can take the foreground meanwhile.)
        Assert.NotEqual(0, overlay);
        Assert.NotEqual(overlay, fgAfter);
        Assert.True(visibleAfterShow, "shown");
        Assert.True(hiddenAfterHide, "the suggestion really disappears (7.5)");
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
}
