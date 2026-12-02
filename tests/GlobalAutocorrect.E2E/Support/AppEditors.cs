using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace GlobalAutocorrect.E2E.Support;

/// <summary>
/// D198 (user, 2026-12-01: "support more software packages... tested in the sandbox"): the apps the real-typing test types
/// into besides the browser pages, Notepad and the WPF box. Installed in Windows Sandbox by sandbox-apps.ps1 from
/// fetch-test-apps.ps1's installers. Each opens straight onto a blank document with the caret in it; the text is read back
/// once the fixes have stopped (an in-process box directly, an app with Ctrl+A, Ctrl+C), so reading never races a fix.
/// </summary>
internal static class AppEditors
{
    public static readonly string[] Names =
    [
        "winforms", "winforms-rich",
        "firefox", "firefox-contenteditable", "firefox-prosemirror", "firefox-lexical",
        "vscode", "notepadpp", "obsidian", "obs", "libreoffice",
        "word",   // this PC only, when the user says (their licence): never in the sandbox
    ];

    public static bool Handles(string editor) => Names.Contains(editor);

    public static IAppEditor Open(string editor, string run) => editor switch
    {
        "winforms" => new WinFormsBox(rich: false),
        "winforms-rich" => new WinFormsBox(rich: true),
        "firefox" => Firefox.Open("textarea", run),
        _ when editor.StartsWith("firefox-", StringComparison.Ordinal) => Firefox.Open(editor["firefox-".Length..], run),
        "vscode" => External.VsCode(run),
        "notepadpp" => External.NotepadPlusPlus(run),
        "obsidian" => External.Obsidian(run),
        "obs" => External.Obs(run),
        "libreoffice" => External.LibreOffice(run),
        "word" => new WordDocument(),
        _ => throw new ArgumentException(editor),
    };

    // ---- reading back --------------------------------------------------------------------------------------------------

    /// <summary>Select all and copy, in the app that has focus; the clipboard's text, or "" if none came.</summary>
    public static string CopyAll()
    {
        string? text = null;
        for (int attempt = 0; attempt < 3 && string.IsNullOrEmpty(text); attempt++)
        {
            OnSta(() => System.Windows.Clipboard.Clear());
            Desk.Keys(0x11, 0x41);   // Ctrl+A
            Desk.Keys(0x11, 0x43);   // Ctrl+C
            Thread.Sleep(600);
            OnSta(() => text = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : null);
        }
        Desk.Keys(0x23);   // End: the selection gone again
        return text ?? "";
    }

    private static void OnSta(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is COMException) return;   // the clipboard busy: the caller tries again
        if (error is not null) throw error;
    }

    // ---- WinForms: Win32 EDIT and RichEdit, in-process -------------------------------------------------------------------

    private sealed class WinFormsBox : IAppEditor
    {
        private readonly System.Windows.Forms.Form _form;
        private readonly System.Windows.Forms.TextBoxBase _box;

        public WinFormsBox(bool rich)
        {
            System.Windows.Forms.Form? form = null;
            System.Windows.Forms.TextBoxBase? box = null;
            using var ready = new ManualResetEventSlim();
            var ui = new Thread(() =>
            {
                System.Windows.Forms.Application.EnableVisualStyles();
                box = rich
                    ? new System.Windows.Forms.RichTextBox { Dock = System.Windows.Forms.DockStyle.Fill, Font = new System.Drawing.Font("Segoe UI", 12) }
                    : new System.Windows.Forms.TextBox { Multiline = true, AcceptsReturn = true, Dock = System.Windows.Forms.DockStyle.Fill, Font = new System.Drawing.Font("Segoe UI", 12) };
                form = new System.Windows.Forms.Form { Text = rich ? "GA E2E RichTextBox" : "GA E2E TextBox", Width = 700, Height = 300, TopMost = true };
                form.Controls.Add(box);
                form.Shown += (_, _) => ready.Set();
                System.Windows.Forms.Application.Run(form);
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.IsBackground = true;
            ui.Start();
            Assert.True(ready.Wait(10_000, TestContext.Current.CancellationToken), "the WinForms window did not open");
            (_form, _box) = (form!, box!);
            nint hwnd = (nint)_form.Invoke(() => _form.Handle);
            Desk.BringToFront(hwnd);
            Desk.ClickCentre(hwnd);
            Assert.True(Desk.WaitUntil(() => (bool)_form.Invoke(() => _box.Focused), 3000), "the WinForms box did not get focus");
        }

        public bool LiveRead => true;
        public string Read() => (string)_form.Invoke(() => _box.Text);
        public void Dispose() { try { _form.Invoke(() => _form.Close()); } catch (Exception) { } }
    }

    // ---- Word, through its own automation: a blank document, read directly, closed unsaved -------------------------------

    private sealed class WordDocument : IAppEditor
    {
        private readonly dynamic _app, _doc;

        public WordDocument()
        {
            var type = Type.GetTypeFromProgID("Word.Application");
            if (type is null) Assert.Skip("Word isn't installed here.");
            _app = Activator.CreateInstance(type)!;   // its own Word, apart from any the user has open
            _app.Visible = true;
            _doc = _app.Documents.Add();
            _app.Activate();
            nint hwnd = (nint)(int)_app.ActiveWindow.Hwnd;
            Desk.BringToFront(hwnd);
            Thread.Sleep(2000);
            Desk.ClickCentre(hwnd);   // the document takes the caret
            External.RequireInFront("WINWORD");
        }

        public bool LiveRead => true;

        // Word ends every paragraph with a carriage return and keeps one empty paragraph at the end.
        public string Read() => ((string)_doc.Content.Text).TrimEnd('\r').Replace('\r', '\n');

        public void Dispose()
        {
            try { _doc.Close(0); } catch (Exception) { }   // wdDoNotSaveChanges: only the test's own document
            // Quit only a Word with nothing else open: if Word handed back the user's running copy, their documents stay.
            try { if ((int)_app.Documents.Count == 0) _app.Quit(0); } catch (Exception) { }
        }
    }

    // ---- Firefox (Gecko, native UIA from Firefox 143) ----------------------------------------------------------------------

    private static class Firefox
    {
        private const string Exe = @"C:\Program Files\Mozilla Firefox\firefox.exe";

        public static IAppEditor Open(string page, string run)
        {
            if (!File.Exists(Exe)) Assert.Skip("Firefox isn't installed here (sandbox-e2e.ps1 -Apps firefox).");
            string profile = Path.Combine(Path.GetTempPath(), $"ga-ff-{run}");
            Directory.CreateDirectory(profile);
            // No session restore, no first-run tabs, no spell check underline: a page and nothing else.
            File.WriteAllText(Path.Combine(profile, "user.js"),
                "user_pref(\"browser.shell.checkDefaultBrowser\", false);\nuser_pref(\"browser.startup.homepage_override.mstone\", \"ignore\");\n" +
                "user_pref(\"layout.spellcheckDefault\", 0);\nuser_pref(\"browser.aboutwelcome.enabled\", false);\nuser_pref(\"datareporting.policy.dataSubmissionEnabled\", false);\n" +
                // The Terms of Use page Firefox shows on a first start (2025 on): accepted for the test profile.
                "user_pref(\"browser.preonboarding.enabled\", false);\nuser_pref(\"termsofuse.bypassNotification\", true);\n" +
                "user_pref(\"termsofuse.acceptedVersion\", 999);\nuser_pref(\"termsofuse.acceptedDate\", \"1700000000000\");\n" +
                "user_pref(\"datareporting.policy.dataSubmissionPolicyBypassNotification\", true);\n");
            string url = new Uri(Path.Combine(Desk.Repo, "tests", "pages", page + ".html")).AbsoluteUri;
            // Its crash reporter off: closing it at the end of a test brought up the reporter's window, which then sat in
            // front of every test after it (sandbox, round 10).
            var psi = new ProcessStartInfo(Exe) { UseShellExecute = false };
            foreach (var a in new[] { "-no-remote", "-profile", profile, "-new-window", url }) psi.ArgumentList.Add(a);
            psi.Environment["MOZ_CRASHREPORTER_DISABLE"] = "1";
            var p = Process.Start(psi);
            // textarea and contenteditable focus themselves; the rich editors sit at the page's top left, below the toolbars.
            return External.Attach(p, "firefox", title: null, settleMs: 4000, focus: page is "textarea" or "contenteditable" ? null : h => External.ClickAt(h, 150, 170));
        }
    }

    // ---- apps started as their own processes ---------------------------------------------------------------------------

    internal static class External
    {
        public static IAppEditor VsCode(string run)
        {
            string exe = @"C:\Program Files\Microsoft VS Code\Code.exe";
            if (!File.Exists(exe)) Assert.Skip("VS Code isn't installed here (sandbox-e2e.ps1 -Apps vscode).");
            string data = Path.Combine(Path.GetTempPath(), $"ga-vsc-{run}");
            Directory.CreateDirectory(Path.Combine(data, "User"));
            // Only what keeps a first start quiet; editing settings stay VS Code's own defaults, as the user has them.
            File.WriteAllText(Path.Combine(data, "User", "settings.json"),
                "{ \"workbench.startupEditor\": \"none\", \"update.mode\": \"none\", \"telemetry.telemetryLevel\": \"off\", \"workbench.tips.enabled\": false, \"security.workspace.trust.enabled\": false, \"extensions.ignoreRecommendations\": true, \"editor.accessibilitySupport\": \"on\" }");   // VS Code shows its text to other apps only in screen-reader mode (README)
            string file = Path.Combine(Path.GetTempPath(), $"ga-{run}.md");
            File.WriteAllText(file, "");
            var p = Process.Start(exe, ["--new-window", "--skip-welcome", "--skip-release-notes", "--disable-workspace-trust", "--disable-extensions", "--user-data-dir", data, file]);
            return Attach(p, "Code", title: Path.GetFileName(file), settleMs: 8000, focus: Desk.ClickCentre);
        }

        public static IAppEditor NotepadPlusPlus(string run)
        {
            string exe = @"C:\Program Files\Notepad++\notepad++.exe";
            if (!File.Exists(exe)) Assert.Skip("Notepad++ isn't installed here (sandbox-e2e.ps1 -Apps notepadpp).");
            string file = Path.Combine(Path.GetTempPath(), $"ga-{run}.txt");
            File.WriteAllText(file, "");
            // Its word completion takes Enter to accept a suggestion (a new line lost); the test types as with it off.
            string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notepad++");
            Directory.CreateDirectory(cfg);
            if (!File.Exists(Path.Combine(cfg, "config.xml")))
                File.WriteAllText(Path.Combine(cfg, "config.xml"), "<?xml version=\"1.0\" encoding=\"UTF-8\" ?><NotepadPlus><GUIConfigs><GUIConfig name=\"auto-completion\" autoCAction=\"0\" triggerFromNbChar=\"1\" insertSelectedItemUseENTER=\"no\" insertSelectedItemUseTAB=\"yes\" funcParams=\"no\" /></GUIConfigs></NotepadPlus>");
            var p = Process.Start(exe, ["-multiInst", "-nosession", "-notabbar", file]);
            return Attach(p, "notepad++", title: Path.GetFileName(file), settleMs: 3000, focus: Desk.ClickCentre);
        }

        public static IAppEditor Obsidian(string run)
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Obsidian", "Obsidian.exe");
            if (!File.Exists(exe)) Assert.Skip("Obsidian isn't installed here (sandbox-e2e.ps1 -Apps obsidian).");
            // A vault already open on one empty note, so it starts on the note, not the vault chooser.
            string vault = Path.Combine(Path.GetTempPath(), $"ga-vault-{run}");
            Directory.CreateDirectory(Path.Combine(vault, ".obsidian"));
            File.WriteAllText(Path.Combine(vault, "Note.md"), "");
            File.WriteAllText(Path.Combine(vault, ".obsidian", "workspace.json"),
                "{\"main\":{\"id\":\"m\",\"type\":\"split\",\"children\":[{\"id\":\"t\",\"type\":\"tabs\",\"children\":[{\"id\":\"l\",\"type\":\"leaf\",\"state\":{\"type\":\"markdown\",\"state\":{\"file\":\"Note.md\",\"mode\":\"source\",\"source\":true}}}]}],\"direction\":\"vertical\"},\"active\":\"l\"}");
            string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obsidian");
            Directory.CreateDirectory(cfg);
            File.WriteAllText(Path.Combine(cfg, "obsidian.json"),
                $"{{\"vaults\":{{\"ga{Math.Abs(run.GetHashCode()) % 100000:D5}aaaaaaaa\":{{\"path\":{System.Text.Json.JsonSerializer.Serialize(vault)},\"ts\":{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},\"open\":true}}}},\"updateDisabled\":true}}");
            var p = Process.Start(exe);
            return Attach(p, "Obsidian", title: null, settleMs: 8000, focus: Desk.ClickCentre);
        }

        /// <summary>
        /// OBS (Qt Widgets): the multi-line text box of a Text source's properties. First run marked done (no setup
        /// wizard); the source is added through the Sources dock's Add button, found with UI Automation.
        /// </summary>
        public static IAppEditor Obs(string run)
        {
            string dir = @"C:\Program Files\obs-studio\bin\64bit";
            if (!File.Exists(Path.Combine(dir, "obs64.exe"))) Assert.Skip("OBS isn't installed here (sandbox-e2e.ps1 -Apps obs).");
            string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
            Directory.CreateDirectory(cfg);
            foreach (var f in new[] { "global.ini", "user.ini" })
                File.WriteAllText(Path.Combine(cfg, f), "[General]\nFirstRun=true\nLastVersion=999999999\nEnableAutoUpdates=false\n[BasicWindow]\nWarnBeforeStartingStream=false\n");
            var p = Process.Start(new ProcessStartInfo(Path.Combine(dir, "obs64.exe"), "--disable-updater --disable-missing-files-check --disable-shutdown-check") { WorkingDirectory = dir });
            nint hwnd = 0;
            Assert.True(Desk.WaitUntil(() => (hwnd = FindWindow("obs64", null)) != 0, 60_000), "OBS: no window");
            Thread.Sleep(8000);
            var uia = new FlaUI.UIA3.UIA3Automation();   // kept by the box, to read it
            var main = uia.FromHandle(FindWindow("obs64", null));
            Desk.BringToFront(main.Properties.NativeWindowHandle.Value);
            // The Sources dock's "+" button: its accessible name is "Add Source" in recent versions, "Add" before.
            Thread.Sleep(4000);   // OBS fills its docks after the window appears
            var add = Desk.WaitFor(() => main.FindAllDescendants().FirstOrDefault(e => e.ControlType == FlaUI.Core.Definitions.ControlType.Button
                && (e.Name.StartsWith("Add Source", StringComparison.OrdinalIgnoreCase) || (e.Name == "Add" && e.AutomationId.Contains("sourcesToolbar", StringComparison.Ordinal)))), 15_000)
                ?? throw new Xunit.Sdk.XunitException("OBS: no Add Source button; buttons: " + string.Join(" | ", main.FindAllDescendants().Where(e => e.ControlType == FlaUI.Core.Definitions.ControlType.Button).Take(60).Select(e => $"{e.Name}#{e.AutomationId}")));
            Press(add);
            Thread.Sleep(1000);
            FlaUI.Core.AutomationElements.AutomationElement? FindItem() => uia.GetDesktop().FindAllDescendants()
                .FirstOrDefault(e => e.ControlType == FlaUI.Core.Definitions.ControlType.MenuItem && e.Name.StartsWith("Text", StringComparison.Ordinal) && e.Name.Contains("GDI", StringComparison.Ordinal));
            var item = Desk.WaitFor(FindItem, 5_000);
            if (item is null)
            {
                // The menu didn't open from UI Automation: a real click in the middle of the button.
                var r = add.BoundingRectangle;
                ClickAt(main.Properties.NativeWindowHandle.Value, r.X + r.Width / 2 - main.BoundingRectangle.X, r.Y + r.Height / 2 - main.BoundingRectangle.Y);
                item = Desk.WaitFor(FindItem, 8_000);
            }
            if (item is null)
                throw new Xunit.Sdk.XunitException("OBS: no Text (GDI+) menu item; menu items: " + string.Join(" | ", uia.GetDesktop().FindAllDescendants()
                    .Where(e => e.ControlType == FlaUI.Core.Definitions.ControlType.MenuItem).Take(40).Select(e => e.Name)));
            Press(item);
            Thread.Sleep(1500);
            Desk.Keys(0x0D);   // "Create new" with its default name: OK
            Thread.Sleep(2500);
            // The properties dialog: its multi-line text box (QPlainTextEdit) is the first Edit that isn't one line.
            var box = Desk.WaitFor(() => uia.GetDesktop().FindAllDescendants().FirstOrDefault(e => e.ControlType == FlaUI.Core.Definitions.ControlType.Edit
                && e.Properties.ProcessId.ValueOrDefault == p!.Id && e.BoundingRectangle.Height > 40), 15_000)
                ?? throw new Xunit.Sdk.XunitException("OBS: no text box in the Text source's properties");
            box.Click();
            Thread.Sleep(800);
            return new UiaBox(uia, box, "obs64");
        }

        /// <summary>Presses a Qt button or menu item through UI Automation (a click found no clickable point on it).</summary>
        private static void Press(FlaUI.Core.AutomationElements.AutomationElement e)
        {
            if (e.Patterns.Invoke.TryGetPattern(out var invoke)) invoke.Invoke();
            else if (e.Patterns.ExpandCollapse.TryGetPattern(out var expand)) expand.Expand();
            else e.Click();
        }

        /// <summary>A text box read through UI Automation (Qt draws it without a window of its own to bring to the front).</summary>
        private sealed class UiaBox(FlaUI.UIA3.UIA3Automation uia, FlaUI.Core.AutomationElements.AutomationElement box, string processName) : IAppEditor
        {
            public bool LiveRead => true;

            public string Read()
            {
                if (box.Patterns.Text.TryGetPattern(out var text)) return text.DocumentRange.GetText(-1);
                return box.Patterns.Value.TryGetPattern(out var value) ? value.Value.Value ?? "" : "";
            }

            public void Dispose()
            {
                CloseApp(processName);
                uia.Dispose();
            }
        }

        public static IAppEditor LibreOffice(string run)
        {
            string exe = @"C:\Program Files\LibreOffice\program\soffice.exe";
            if (!File.Exists(exe)) Assert.Skip("LibreOffice isn't installed here (sandbox-e2e.ps1 -Apps libreoffice).");
            string profile = new Uri(Path.Combine(Path.GetTempPath(), $"ga-lo-{run}")).AbsoluteUri;
            var p = Process.Start(exe, ["--writer", "--norestore", "--nologo", "--nofirststartwizard", $"-env:UserInstallation={profile}"]);
            return Attach(p, "soffice.bin", title: "Writer", settleMs: 10000, focus: Desk.ClickCentre);
        }

        /// <summary>
        /// Waits for the app's main window, brings it to the front, and gives its editor the caret with a real click
        /// (<paramref name="focus"/>) where the app doesn't put it there itself. A click is also a session break.
        /// </summary>
        internal static IAppEditor Attach(Process? started, string processName, string? title, int settleMs, Action<nint>? focus)
        {
            nint hwnd = 0;
            Assert.True(Desk.WaitUntil(() => (hwnd = FindWindow(processName, title)) != 0, 60_000), $"{processName}: no window");
            Thread.Sleep(settleMs);   // first start: profile, extensions, the page's editor
            hwnd = FindWindow(processName, title);
            Desk.BringToFront(hwnd);
            focus?.Invoke(hwnd);
            RequireInFront(processName);
            Thread.Sleep(1500);   // Chromium and Gecko build their accessibility tree once UIA connects (10.6.d)
            return new ExternalApp(started, processName, hwnd);
        }

        /// <summary>
        /// Never type into the wrong window: stops the test, before a key is sent, unless the app is in front. A Word run on
        /// the user's PC typed into whatever window was in front when Word didn't take the focus.
        /// </summary>
        internal static void RequireInFront(string processName)
        {
            bool front = Desk.WaitUntil(() =>
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                try { return string.Equals(Process.GetProcessById((int)pid).ProcessName, processName, StringComparison.OrdinalIgnoreCase); }
                catch (ArgumentException) { return false; }
            }, 5000);
            Assert.True(front, $"{processName} is not in front: nothing typed");
        }

        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

        /// <summary>A real click at this offset from the window's top-left corner.</summary>
        internal static void ClickAt(nint hwnd, int dx, int dy)
        {
            GetWindowRect(hwnd, out var r);
            SetCursorPos(r.Left + dx, r.Top + dy);
            Thread.Sleep(50);
            mouse_event(0x0002, 0, 0, 0, 0);
            mouse_event(0x0004, 0, 0, 0, 0);
            Thread.Sleep(300);
        }

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, nint extra);

        private static nint FindWindow(string processName, string? title)
        {
            var ids = Process.GetProcessesByName(processName).Select(p => (uint)p.Id).ToHashSet();
            nint found = 0;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!ids.Contains(pid) || !IsWindowVisible(h)) return true;
                var sb = new System.Text.StringBuilder(512);
                GetWindowText(h, sb, sb.Capacity);
                if (sb.Length == 0 || (title is not null && !sb.ToString().Contains(title, StringComparison.OrdinalIgnoreCase))) return true;
                found = h;
                return false;
            }, 0);
            return found;
        }

        private delegate bool EnumProc(nint h, nint p);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, nint p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    }

    private sealed class ExternalApp(Process? started, string processName, nint hwnd) : IAppEditor
    {
        public bool LiveRead => false;

        public string Read()
        {
            Desk.BringToFront(hwnd);
            return CopyAll();
        }

        public void Dispose()
        {
            CloseApp(processName);
            try { started?.Kill(entireProcessTree: true); } catch (Exception) { }
        }
    }

    /// <summary>
    /// Closes an app as its window's close button would, then ends what is left, and any crash or error window an app
    /// put up on the way out: one left in front of the screen made every test after it fail (sandbox, round 10).
    /// </summary>
    internal static void CloseApp(string processName)
    {
        foreach (var p in Process.GetProcessesByName(processName))
            try { p.CloseMainWindow(); } catch (Exception) { }
        Desk.WaitUntil(() => Process.GetProcessesByName(processName).Length == 0, 4000);
        foreach (var name in new[] { processName, "crashreporter", "crashhelper", "minidump-analyzer", "WerFault" })
            foreach (var p in Process.GetProcessesByName(name))
                try { p.Kill(entireProcessTree: true); p.WaitForExit(3000); } catch (Exception) { }
        Desk.Keys(0x1B);   // Escape: a "save changes?" prompt the close button raised, never answered with yes
    }
}

internal interface IAppEditor : IDisposable
{
    /// <summary>True when reading is free (an in-process box): read as often as needed. False: read once, at the end.</summary>
    bool LiveRead { get; }
    string Read();
}
