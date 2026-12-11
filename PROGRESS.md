# Progress

Newest first. Each entry: date, milestone, requirement IDs completed, checks, next task (2.5.b, 2.7).

## 2026-11-05 — @mentions

- **D90 (4.5.d, 4.6; user report):** an `@name` mention is never changed, removed, stepped over or retyped; a fix before one is left. 7 tests.
- **D91 (4.6.d):** an empty box after Enter (message sent) restarts the record instead of leaving the field stuck; drop reasons logged as codes; this PC's Edge retype lesson (caused by D90) cleared. 2 tests.
- **D92 (4.3, 8.6):** a misspelt name is fixed to the name the app shows near the field (Intercom's "Reply Christopher Moyer"); names in memory only. 13 tests.
- **D93 (4.5.d):** an embedded object (Intercom's picked mention reads as U+FFFC, no "@") and the spaces beside it are never edited or deleted. 2 tests.
- **D94 (7.1, 10.6, 8.6):** the suggestion reads the field only once typing pauses (was up to 7 reads per key, each on the typed-in app's thread); key delay, reads, memory, CPU and GC pauses logged as a `perf:` line. 5 tests.
- **D95 (4.6.d):** retyping that fails is counted too, and a program retypes only while arrows have failed more (Edge went back to arrows); a failed check logs how the fix was written. 7 tests.
- **D96 (4.4.d, 4.3):** Shift held into the second letter is fixed: "IT" → "It" at a sentence start (the model decides), "THe" → "The" at once; acronyms stay. 12 tests.
- **D97 (10.6, 7.1, 9.3.a):** the app watches how slow each program is to read and does less there by itself (longer pause, shorter read) until it's quick again; Home shows it; low-latency GC. Claude scheduled check paused. 6 tests.
- **D98 (4.6.c, 10.7.a):** in a program where an arrow-key fix has gone wrong (Edge/Intercom), a fix far from the caret waits for a 600 ms pause instead of landing between two keys. 2 tests.
- **D99 (4.6.d, 10.7.a):** a fix that lands but leaves the caret short of the user's place (Intercom lost Right presses: "DWGfFile") is noticed and the caret put back before the next key. 5 tests.
- **D100 (4.6.c):** instant fixes are never written while Shift (or another modifier) is held: one went out as you pressed Shift for the next capital and came out in capitals. 1 test.
- **D146 (4.6.c):** messages longer than 400 characters no longer lose their fixes (the read limit taken for a changed field). 1 test.
- **D148 (4.5.b, 4.5.c):** a model's refused added or dropped first word no longer leaves a stray space at the line start or joins two words, and a repeated word ("by by") is never written. 6 tests.
- **D149 (4.2, 4.3):** a character typed with no key (emoji panel, IME, "£" on a keyboard without it) no longer makes the line's fixes vanish; a fixed first word gets its capital even when the field is a key behind. 2 tests.
- **D150 (7.1):** one unreadable moment just after typing no longer loses the suggestion; the read is retried.
- **D151 (4.6.d):** a placed fix that lands beside the word instead of over it (Teams "releaserelease") is taken back out; CKEditor gets longer to take the selection; every write is logged as numbers only. 5 tests.
- **D152 (4.6.d):** no retype is sent after a refused placement if the user typed meanwhile (stress: words lost in Slate); the overlay size test measures the field in both screenshots. 1 test.
- **D153 (13.3):** the quiet updater and the install scripts no longer mistake typing for days of idle time. 3 tests.
- **D154 (4.6):** in a chat box that sends on Enter, Enter waits (1.5 s at most) for the line's fixes, so a fast send keeps them; never let go in the middle of a write. 9 tests.
- **D155 (D102):** 35 more values (timings, retries, thresholds, three on/off switches) can be changed from the brain without a rebuild; `brain/README.md` lists them all. 3 tests.
- **D156 (4.3):** Enter waits (400 ms at most) for the fix of the word just finished, so a line break is never lost to a fix placed across it (the word Enter would finish is fixed first). 4 tests.
- **D157 (4.5.b, 4.6.d):** an instant fix never lands across a line break; a refused word keeps its comma. 3 tests.
- **D158 (7.1, 7.5):** suggestions come back after Backspace; a close call offers the word both candidates start with ("opt" → "option"). 2 tests.
- **D159 (7.1):** word completions are ranked by the AI model's reading of the sentence, on its own model slot so corrections stay as fast; the word list is the fallback. 5 tests.
- **D160 (7.1):** the model is asked from the word's start, so its suggestions are right four times as often as the word list's (42% of words against 10%; 59% of suggestions right); corrections never wait behind a suggestion. Benchmark: artifacts/suggest-bench.md.
- **D161 (4.6, 7.1):** keys after a released Enter follow a moment later (no more scrambled words in chat); suggestions no longer skipped by a coarse clock; Teams' record starts again when a message is sent. 2 tests.
- **D162 (4.6.d):** a program that keeps refusing placed fixes (WhatsApp) gets the old way of writing them, not lost fixes. 1 test.
- **D163 (7.1):** the next word comes from the model when it is clearly likeliest: three times as often right as the word list (26% against 9% of places). 1 test.
- **D164:** unreadable fields are logged with their kind of editor.
- **D165 (7.1):** suggestions shown and taken are counted per program; the weekly tuner adjusts the suggestion bars and the placement wait from everyone's counts. 1 test.
- **D166 (4.6):** the Enter hold keeps time on its own clock thread, so busy suggestion requests can't delay it (lost and scrambled lines in the gates). 1 test.
- **D167 (4.3, 4.6.d):** a refused placement retries after a short wait; a sentence's first word gets its capital even if the field was unreadable when the fix was decided. 1 test.
- **D168 (4.6):** held keys are sent outside the gate's lock: no 3-second stall when typing on during a release. 1 test.
- **D169 (4.6.d):** an AI insertion is left if the text before it changed since the model saw it. 1 test.
- **D170 (4.6):** the 3 s safety release of held keys keeps time on its own thread; v1.46.0 (never published) is superseded by the next version.
- **D171 (7.6):** an overlay is placed before it is shown, never briefly at a default size and place.
- **D173 (4.5.a, 4.5.d):** a changed or dropped number refuses only that edit, not the whole correction; pieces that aren't words can be joined into one word ("apprectea d." → "appreciated."). 2 tests.
- **D174 (13.3):** updates install themselves without asking: after 10 minutes without input, or as soon as the PC is locked. 1 test.
- **D175 (D102):** the brain holds the correction word lists (the instant layer's own fixes, words to leave, known words, never-change words, function words, spelling pairs, abbreviations, English words) and an on/off switch for every correction rule, so language fixes need no release. 6 tests.
- **D176 (7.1):** a suggestion is no longer skipped at random because the pause timer ended a moment early. 1 test.
- **D177 (13.2, 9.1):** the GitHub page: README rewritten as the front page (animated demo, stats, efficiency, features, diagram, light and dark screenshots), pictures built by `scripts/readme-images.py`; page-only pushes make no version.
- **D178 (13.1, 13.2):** one-command install: `get.ps1` (Windows PowerShell 5.1 or 7) checks the PC, installs PowerShell 7 with winget if missing, downloads the latest release, checks its SHA-256 and runs its install.ps1. Dry run in the nightly workflow.
- **D179 (8.6, D81, D84):** "Share what it learns" (About page, off by default): installs send counts and undone-change fingerprints (never words) to a relay; weekly they are folded into a candidate brain that passes the Brain gate and then waits for the owner's approval. 15 tests and 6 relay tests. Released after the E2E and Real use gates passed (runs 45477750647, 45477749930).
- **D145 (1.9):** a long English line with typos is no longer taken for French because one word ("pas") is French. 1 test.
- **D144 (4.6.d):** a refused placement is tried again (3 times) before the fix is dropped (Chrome/Slate slow to show the selection). 1 test.
- **D143 (4.6.e):** in browsers a fix right behind the caret is placed, never retyped with Backspaces ("tye" → "tythe" on a heavy page); refused placements fall back to the retype. 1 test.
- **D142 (7.1, 7.4):** phrase prediction from phrases the user repeats (3 times on 2 days), Tab takes it all; kept encrypted (DPAPI, this user only), never one-offs, numbers, links or pastes; Settings to see, remove or switch off. 8 tests.
- **D141 (4.3):** an instant fix at a sentence start carries the capital ("fungers" → "Fingers"). 2 tests.
- **D140 (4.3):** the instant layer no longer guesses "weh" → "we" or "Yi" → "I" (dropping a letter to leave a 1-2 letter word): the AI decides in context. 4 tests.
- **D138, D139 (D102, 11.3, 4.5.e):** brain lessons go through the Brain gate (stress + real-model test) before any PC gets them; known flaky screen tests reported apart; weekly automatic tuning of the correction settings with the real model.
- **D137 (4.6.d):** one placed failure no longer switches placed fixes off in Edge/Teams/WhatsApp (it takes 2+ and over 1 in 20); held keys are never replayed away from the end of the field. With D136 (no doubled comma). 1 test.
- **D136 (4.5):** a mark inserted right beside the same mark the user typed is refused (a repeated "Georgia, Georgia," from the model arrived as a lone "," and made "Georgia,," in every editor, stress issue #1). 1 test.
- **D135 (4.5):** a UK/US spelling swap is refused by the final write check, from every layer ("adaptor" stays). 3 tests.
- **D134 (4.6.d):** a late AI answer adding a word can no longer write it twice or inside a word ("t thehe"); "9 Mya" is fixed again; "adaptor" stays. 4 tests.
- **D133 (4.5):** from the first real-model run: short forms and units are words ("10 mins"), UK spellings are never Americanised, a fix brings at most one word of its own. 13 tests.
- **D132 (11.2):** Real use workflow: the real model on 55 real-life messages, failing on any stupid mistake (capitals, repeats, added ?/!, changed correct words, names, times). Releases held until it passes. 8 tests.
- **D131 (13.3):** updates checked every hour and installed by themselves, with no window, after 10 minutes without input. 1 test.
- **D130 (11.3):** Stress workflow every 3 hours on GitHub: varied tuning-set messages, chaos habits, and a misbehaving model stand-in (capitals, repeats, added ?/!); failures open a "stress" issue.
- **D129 (4.5.a):** the AI never adds a "?" or "!" the user didn't type (WhatsApp: "(or later)? at Portillo?"); brain knob Rules.AddQuestionMarks. 1 test.
- **D127, D128 (4.6.d, 4.6.e):** found by chaos typing: a late AI answer no longer re-fixes a fixed word ("tthe"); keys typed during a fix wait until it is in place (Notepad "kitnchen", "THE"). 2 tests.
- **D126 (11.3):** report shortcut Ctrl+Alt+R (last 90 s of events, no text); stand-in quirks (late arrows in Intercom pages, CKEditor in WebView2 as new Teams); chaos typing with seeds, nightly. 2 tests.
- **D125 (4.6.d):** in browsers every fix behind the caret is placed (D122), not stepped to with arrow keys: short arrow fixes doubled a word in real Intercom. 1 test.
- **D124 (4.4, 4.6.c):** keys recorded that never reached the field (WhatsApp) no longer stop a whole message being corrected silently; expired writes and abandoned AI passes are logged with a reason. 2 tests.
- **D123 (12.2):** fixes in apps that host a browser engine (new Teams) were all dropped as "not-sent"; focus is now compared with the window read as well. 1 test.
- **D122 (4.6.d, 4.6.e):** fixes on an earlier line in Chromium apps are placed through UI Automation (select, check, type, return), with the user's keys held and replayed meanwhile; no arrow keys across line breaks, so no D121 trade-off. Email stand-in page with a signature. 6 tests.
- **D121 (4.6.d):** a program where a fix on an earlier line went wrong (real Intercom) gets fixes on the caret's own line only; learnt and shared. 2 tests.
- **D120 (4.6.d):** the check after a fix must see the fix itself, so a heavy page can't pass it early (Intercom stand-in misses). GitHub run on 1.35.0: no editor damaged any text.
- **D119 (4.6.d):** after a long fix the next one waits 200 ms for the editor to catch up (Slate "Wi-ri", Intercom page misses). GitHub full run on 1.34.0: 8 editors 9/9, nothing damaged.
- **D118 (4.6.d):** after a fix on an earlier line the caret returns with Ctrl+End, so the next letter no longer lands on the line above ("Best Wishes,w"). 2 tests.
- **D117 (4.6.b):** a fix far back or on an earlier line waits for a 1.5 s pause, so a Shift for the next capital can't turn its arrow keys into a selection. 2 tests.
- **D116 (1.9):** text in another language (Spanish, French, Portuguese, Italian, German) is left as typed. 15 tests.
- **D113 (4.1, 11.3):** Intercom and Claude/ChatGPT stand-in pages in the real-typing test, run on GitHub's machines; test-only pushes build no release.
- **D112 (5.1):** the model server hands its loading pages back to Windows once ready and every 10 minutes idle: E2B working set 2.6 GB → 59 MB, same speed. 1 test.
- **D111 (4.5.e, 5.4):** the correction rules' thresholds and the AI prompt are in the brain (no rebuild to change them); `scripts/brain-eval.ps1` checks a change scores at least as well first. 2 tests.
- **D110 (4.5.d):** a one-word line (a sign-off like "Thakms,") can be corrected; it never could before. 6 tests.
- **D109 (4.6.d, 11.3):** real typing in the Sandbox, every editor twice: 8 editors 9/9 with nothing damaged; CKEditor (Teams) 6/9, nothing damaged (fixes on earlier lines are skipped there, by design). 1 test.
- **D108 (4.6.d, 10.7.a):** retyped fixes no longer come out in capitals: Caps Lock is read as the app in front sees it. Lexical 9/9 three runs in a row. 1 test.
- **D107 (4.2, 4.5.d):** pasted text is never corrected (context only); links without "http" are recognised and never changed. 4 tests.
- **D106 (5.1, 5.8.d):** the model server runs as GlobalAutocorrect-AI.exe, so Windows shows it as part of the app. 2 tests.
- **D105 (4.6.c, 10.7.b, 2.8):** screen tests run in Windows Sandbox (muted, hidden, tray icon); edit batches are fenced so a key already on its way can no longer put a fix in the wrong place or run it with Shift held. Real typing: WPF, textarea, contenteditable 9/9, nothing damaged. Lexical still open. 5 tests.
- **D104 (0.2, 4.1, 11.3):** careful mode removed; new real-typing screen test (types on without stopping, real Shift presses, 9 editors) and `scripts/realtyping.ps1` to run it when the user is away. First run pending.
- **D103 (4.6.d):** a PC no longer counts its own lessons twice: the brain keeps each PC's counts apart and the app leaves its own out. 1 test.
- **D102 (4.6.d, 9.3.g):** the app's learning and tuning are now a downloadable "brain" (`brain/brain.json`), checked for every 15 minutes and applied without a reinstall; the daily learning task runs with no window. 6 tests.
- **D101 (4.4.a, 4.6.c):** earlier lines are no longer lost after Enter: paragraphs the AI never saw in their final form are sent before the current one, and programs that learnt to retype step to fixes on earlier lines with arrows instead of dropping them. 2 tests.
## 2026-11-04 (late) — WhatsApp

- **D87 (10.6; user report):** WhatsApp's message box is read through the WebView2 engine it hosts (focus stopped at its WinUI frame before). 4 tests, one live against an app hosting an engine (skipped in CI). Tab E2E test updated to D80 (v1.1.0). v1.3.0: the engine's window is shown while WhatsApp is.
- **D88 (10.6):** the text read around the caret stays inside the field; WhatsApp's checks refused every write because the read ran into the chat above. 3 tests.
- **D89 (4.6.d):** a program where an arrow-key fix went wrong once gets its fixes retyped (learnt, faded, shared). 2 tests.
## 2026-11-04 (release) — Version 1.0.0

- **D86 (13.3, 13.1):** the user confirmed the RC on their PC and asked for 1.0. Tagged `v1.0.0`; every later pushed change is the next minor version and is released by GitHub Actions automatically. Builds carry the tag's version (`scripts/version.ps1`); About shows "Release".
## 2026-11-04 (night) — Learning from mistakes; suggestion size at 125%

- **D84 (4.8.c, 4.5, 4.6.d, 8.6; user request):** undone or typed-back fixes and guard refusals are remembered as fingerprints and never made again; fixes landing in capitals are repaired at once; shared daily when two PCs agree. 19 tests.
- **D85 (7.6; user report):** the system caret replaces Notepad's too-tall UIA caret box. Screen test on this PC at 125%: Notepad 1.92 → 1.00. The CKEditor and spaced pages timed out starting the test browser locally (CI covers them).

## 2026-11-04 (evening) — Suggestion size in Intercom, again

- **D83 (7.6; user report):** the field's font is asked again once there's text before the caret; it was learnt from the empty box and kept. 2 tests.

## 2026-11-04 (later) — The app learns per program; daily publishing to the source

- **D82 (4.3, 4.5.d; user report):** "tomorrow5th" → "tomorrow 5th" at the next space; codes like "Windows11" left alone. 15 tests.
- **D81 daily task registered** with the user's yes: "Global Autocorrect - publish learning", daily at 18:00.

- **D81 (4.6.d, 8.6, 6.5; user request):** per-program counts (written, failed checks, stuck, undos), fading daily. A field stuck disagreeing is given up on after 8 refused resyncs over 1.5 s instead of retried every tick (the Claude app logged 340 in a day); careful mode drops far-back AI fixes in programs that misbehave (rule `AppHealth.Decide`: written by the user, Normal until then). `scripts/publish-learning.ps1` commits this PC's counts and the rebuilt `assets/app-profiles.json` and pushes; `-Register` for a daily task, not yet registered (needs the user's yes). 4 tests. WhatsApp: its window showed only the title bar to UI Automation when opened from the tray; not yet tested with the self-chat open.

## 2026-11-04 — Always a next-word guess; Tab after Tab

- **D80 (7.1, 7.4, 9.3.c; user request):** new Prediction setting "Always guess the next word" (on by default): a next-word guess needs a 10% share instead of 60%. Tab now types the word and a space, and a guess for the following word appears straight away, so Tab can be pressed again and again. Tests: the setting is saved and sets the share (App), Tab-after-Tab carries a sentence further than the strict setting (Core). Fast tier green.
- **D79 checked in CI:** the suggestion's letter height equals the field's on Notepad, CKEditor and the spaced (Intercom-like) page, ratio 1.00 each.

## 2026-10-30 (night, early reload) — The model reloads before the first key after an idle unload

- **D67 (5.6.b, 12.3, 12.1, 8.2):** after the idle unload the reload starts when focus moves into a field the app would correct (not a password, excluded, elevated or own window), or on the first key; never while paused. Focus only starts a load, never restarts one, and isn't activity while the model is loaded, so the idle unload still comes after the full idle time. New timings model.load, model.reloadWait, model.reloadKeyToFix. 13 unit tests, each shown failing with its guard removed. Fast tier green. Not measured with the real model (no GPU room beside the user's running copy).

## 2026-10-30 (late, UI checks) — Screenshot tool fixed; layout checks at every size and scale

- **D62 (9.5):** the screenshot tool works again. The App it creates for its resources was running its own start-up as soon as the tool pumped the dispatcher, found the installed app's mutex and shut itself down, after which every pack:// load failed; with no copy running it would have started the real app. Its start-up is now cancelled and can't run. 140 shots: every page and first-run step, light and dark, at 100/125/150/175/200% and at the smallest window size at 100/150%.
- **D63 (9.5, 9.1, 9.4):** five layout checks as tests over 40 layouts (7 pages + 3 first-run steps, default and smallest size, 100% and 200%), each shown failing on a broken layout. Found and fixed: the mouse wheel didn't scroll settings pages longer than the window (a page's own ScrollViewer swallowed it); the first-run window couldn't scroll and cut off step 1 at its smallest size; every settings card was an empty, unnamed Tab stop; the boldness radio buttons had no accessible name.
- **Not checked by tests:** contrast and alignment (screenshots), open drop-downs, Windows' "Text size" setting, high contrast.
## 2026-10-30 (late) — Spacing, speed, per-app prediction, update check; Intercom report

- **User report (Intercom):** "liaise with  theServicees team to seee what are nthe ext stes ." D54: an article run into a capitalised word is a missed space, not code. The rest was fixed when replayed through the real model; the reply was typed while a deploy restarted the app, so `deploy.ps1` now waits for a 15 s break in typing, and `install.ps1` restarts the installed copy if anything fails after closing it. The sentence is now `u004` in the stress set.
- **D55 spacing (4.3):** space before punctuation, double spaces, missing space after a full stop, "i", sentence starts: instant, no AI. Realistic stress exact 49% → 55%; tuning identical item by item.
- **D56 speed (12.1):** lookup decoding in llama-server. Holdout p50 330 → 177 ms, p95 496 → 309 ms, accuracy identical (93.3%, 0.08%, 87% exact).
- **D57 per-app prediction (7.3):** measured neutral (per app = per process, and Intercom, Outlook web and Teams web are all Edge); kept at a mild weight.
- **D58 update check (13.1, 13.4):** daily check of GitHub releases, install only on the user's click, SHA-256 checked before unpacking; release.yml publishes SHA256SUMS.txt (v0.9.0-rc1 has none, so it is never offered).
- **D53 confirmed on screen in CI:** suggestion letters 12 px next to the field's 12 px in CKEditor (was 10). CI screen tests 27/27; the CKEditor suggestion check failed 3 times then passed, now with diagnostics for the next time.
- **Test fixes:** App tests no longer write to the user's crash.txt and can no longer start the real app (the shared test App's queued start-up is cancelled; a test proves it).
- **Needs the user:** real Teams and Intercom tests, v1.0 decision; per-website prediction if wanted.## 2026-10-30 (night) — Split words joined, prediction scored, settings switches, wider CI screen tests

- **Accepted plan (user: "Go ahead and do"):** five steps, each with tests, real-model measurement where it applies, CI screen tests, deploy and push.
- **D50:** words split into pieces ("ne arly", "the ir") are joined when the joined word is in the dictionary. Realistic stress: obvious misspellings left 6 → 3, fixed 89.5% → 90.6%, desyncs 0; tuning 94.6%.
- **D51:** word prediction scored for the first time (`eval predict`). Right suggestions on unseen text 23% → 43.5%, suggestions shown down about 40%, keystrokes saved 10–14%.
- **D52 (9.3.b):** Clean-up page switches "Fix the whole paragraph" and "Look back when you pause" (on by default; Cautious overrides) and "Free the AI's memory after" 5/15/30/60 minutes. New page-load test caught a misspelt icon (would have crashed the page) and a missing row.
- **CI screen tests (11.3.b, 7.6):** 27 tests on the Windows runner. Edge and Chrome, each with textarea, contenteditable, ProseMirror, Lexical, CKEditor 5, Quill, TinyMCE and Slate; Notepad, WPF, password box; suggestion size measured on screen in Notepad and CKEditor. No fixing bugs found in the new editors or Chrome.
- **D53 (7.6):** that size check found the suggestion 15% small in Chromium (caret is one em there, not one line); fixed, and the check tightened to one pixel.
- **Known:** the screenshot tool (`tools/GlobalAutocorrect.Screens`) fails on this PC with "URI prefix is not recognized" from WPF-UI when it isn't run as GlobalAutocorrect.exe; it was already broken before these changes. The page-load test covers what it was used for here.
- **Not automated:** real Teams and Intercom (the user's accounts), Google Docs.## 2026-10-30 (evening) — Rework: field is the truth; realistic simulator; CI screen tests

- **User:** "it works if I type slowly, not when I just type"; wants it confirmed internally, screen tests without them.
- **Root cause (D42):** the app compared its own copy of the typed keys with the field and silently stopped on any difference; real editors differ constantly (blank lines, non-breaking spaces, their own autocorrect, Edge's suggestion after the caret, lagging reads). Now: comparisons tolerant of how editors report text, re-read and carry on instead of stopping (3 failures a minute still stop), whole paragraph (D43), Edge suggestion tolerated and AI context in typed coordinates, Enter ends a line for the AI (D44), in-flight request positions move with earlier fixes (D45), CKEditor 5 (Teams) fixes retyped not arrowed and never across a line break (D46), instant fixes wait for 60 ms of quiet (D47).
- **Realistic simulator:** each real-editor quirk modelled (`SimulatedEditor`), eval `--realistic`; each has a test that fails without its fix (checked both ways).
- **Results (real model, stress set with all quirks on):** 67.2% → 88.6% fixed, desyncs 52 → 0, 96.4% of obvious misspellings fixed; the user's three real texts fixed. Tuning set unchanged (94.4%, 0.20%). Holdout not re-scored (it has no multi-line text, which is what changed).
- **CI screen tests (GitHub Actions, Windows Server, mock model):** `.github/workflows/e2e.yml` on every push to main; 14 tests (Notepad, WPF, Edge: textarea, contenteditable, ProseMirror, Lexical, CKEditor 5, password box). Found the CKEditor wrong-place bug (D46) and the in-flight key race (D47); latest runs all green.
- **Not automated:** real Teams and Intercom (need the user's accounts); a short session on the user's PC if wanted.
## 2026-10-30 (late afternoon) — Long garbled paragraphs, Ctrl+Z removed, suggestion font

- **User reports:** a long, badly typed paragraph in Notepad left obvious misspellings; "inorganic" became "in organic"; the suggestion's text size didn't match the field; Ctrl+Z interception clashes with other apps. (The first Notepad test ran while an E2E run had closed the installed app; that run was stopped and the app restarted.)
- **New stress set** `data/eval/stress.jsonl` (tuning only): 16 new multi-sentence messages at heavy and severe noise plus clean copies, and the user's paragraph.
- **Changes:** D34 (Ctrl+Z left to the app; undo is Ctrl+Alt+Z), D36 (non-words fixed leniently and not counted towards 4.5.d), D37 (a real word split only when the pair is 3× as common), D38 (sweep of non-words the model tried to fix), suggestion drawn in the field's own font at its size (UIA font name, 7.6).
- **Results:** stress set 83.5% → 89.1% fixed (severe 79.6% → 87.6%), false edits unchanged at 0.32%. Tuning set identical message by message (94.4%, 0.20%). Holdout scored once: 92.9% fixed, 0.08% false edits, p50 332 ms (unchanged: mostly single sentences).
- **Measured, not changed:** llama-server load modes. The model holds about 4 GB of RAM by design (per-layer embeddings); no flag reduces it without reserving more. Idle unload after 15 minutes stays.
- **Checks:** fast tier green (221 Core, 19 Llm, 58 Windows, 32 App). Deployed to %LOCALAPPDATA%\Programs\GlobalAutocorrect. Not run: the E2E tests for the Ctrl+Z change and the suggestion font (they need the keyboard idle).
## 2026-10-30 (afternoon) — Accuracy push after RC1 review

- **User asked to push accuracy higher before accepting RC1.** All tuning on the tuning set only (4.5.e, 6.1.e); the holdout scored once at the end.
- **Method:** the eval can now dump every tuning message with the raw whole-message model reply (`--dump`, refuses the holdout), which separated "the model missed it" from "a rule threw the model's fix away".
- **Changes:** D30 (two likely keyboard slips; lone `i` capitalised), D31 (a fix beside a dropped function word; a capital after a sentence end the reply adds; possessives), prompt v4 (dropped small words). A second clean-up pass was measured and not adopted (no gain, twice the time).
- **Tuning set:** 90.8% → 94.4% errors fixed, false edits 0.20% (unchanged), exact 83% → 89%. Log: `docs/tuning-log.md` T7–T10.
- **Holdout (once, on the frozen code; it had also been scored once before this round, disclosed in the README):** 92.3% → **92.9%** errors fixed (95% target still missed), false edits 0.19% → **0.08%**, exact 84% → 87%, p50 361 ms, p95 535 ms. `docs/metrics/holdout-2026-10-30.*`.
- **Checks:** fast tier green (195 Core, 19 Llm, 55 Windows, 31 App; 9 new rule tests). trace-check 223/223, coverage 0 gaps. RC zip rebuilt with the new metrics. E2E not re-run: the change is in the rules and prompt, which the E2E mock model doesn't exercise.
- **8-bit model (user approved the download):** tuning set 94.4% / 0.20%, identical to 5-bit, slower and about 2 GB more graphics memory. Not adopted (D32); the holdout was not re-scored.
- **Next task:** the user's RC1 review. Every lever inside the brief (rules, prompt, second pass, model precision) has now been measured.
## 2026-10-30 — Release candidate 1 (0.9.0-rc1) ready for review (2.6.e)

- **Audit:** an independent read of the brief against the code found 4 blockers, 7 majors and 12 minors; all blockers and majors and the meaningful minors are fixed with tests (pause 8.2, hotkey thread 8.1, UIA failures 10.6.c, undo with modifiers 4.8.a, auto-learn 8.5, password history 8.3, stale suggestion 7.5–7.6, About numbers 9.3.g, midnight counts 6.5, retry backoff and orphan servers 5.6).
- **End-to-end (11.3):** final full run 11/12. Both Tab tests then re-ran twice, 4/4. The one Tab failure ("Please t me") did not repeat and is unexplained; it is recorded in `e2e-results.txt`. These runs found 8 bugs, all fixed with unit tests: ToUnicodeEx crash, false desync, Ctrl+Z not seen (hook tracks modifiers), lost edit on one failed read (4.6.c), Edge read lagging the last keys (4.4.a), undo while Ctrl held (D29, 4.8.a–b), Edge arrow keys out of step (D28, 10.7.a), and orphaned model servers (5.6).
- **Accuracy (6.6, holdout, final code):** 92.3% of errors fixed (target 95%, **missed**), 0.19% false edits (target met), p50 344 ms, p95 511 ms.
- **Checks:** fast tier green (186 Core, 19 Llm, 55 Windows, 31 App). trace-check: 223/223 IDs. coverage: 0 gaps. UK spelling test over UI, messages and README. Package `artifacts/GlobalAutocorrect-0.9.0-rc1.zip` (6 MB) starts from a fresh unzip.
- **Decisions added:** D28 (retype a short tail instead of arrow keys), D29 (undo waits for modifiers to be released).
- **Needs the user (2.6.e):**
  - Accept or reject RC1 with accuracy at 92.3%.
  - Confirm D22 (key-press typing instead of Unicode keystrokes, a deviation from 10.7.a).
  - Try Intercom, Claude.ai and ChatGPT in Edge (not automatable).
  - Outlook untested.
  - Never tag v1.0.0 until RC1 is accepted (13.3).
- **Next task:** the user's RC1 review.
## 2026-10-29 (evening) — Spikes passed; Feature A wired end to end; tuning in progress

- **BRIEF re-read** (2.2.c).
- **Spike A PASS** (PLAN §4.1): Gemma 4 E4B Q5_K_M is the default (p50 360 ms, 91.8% fixed, 0.63% false edits, 43/43 layers on CUDA0). E2B is the CPU fallback. **Spike B PASS 6/7** after D22 (key-event typing fixed a Notepad reorder bug). Outlook is a harness limitation, logged as untested.
- **Done since last entry:**
  - M3 (SymSpell from Leipzig UK, I; noisy-channel instant layer D23, L).
  - M5 (host, watchdog, idle unload, CPU fallback with E2B, verify.ps1: all 7 checks pass on this PC; D21 per-launch API key).
  - M7 (hook, translator, UIA worker, target, focus tracker, engine loop, exclusions and integrity gate (I), hotkeys (I), app host, single instance, never elevated).
  - M6 runner with tracing.
  - E2E suite (FlaUI, Playwright, mock model, idle guard; not yet run).
  - Overlays.
  - Packaging script.
  - README draft.
- **Tuning (tuning set only):** errors fixed 86.1 → 88.6 → 89.2 → 90.5% (T4), false edits 0.67 → 0.29%. T5 is running. Log: `docs/tuning-log.md`. Decisions D23–D27.
- **Checks:** fast tier green (145 Core, 17 Llm, 32 Windows).
- **In flight:** T8.1/T8.2 n-grams and predictor (I). T9.1/9.2/9.5 tokens, icons and tray (I). Tuning T5.
- **Next tasks:**
  - Prediction controller and Tab path (L).
  - Settings and first-run windows (I, using `Models/ModelDownloader`).
  - Screenshot review (9.5, L).
  - E2E run when idle.
  - Holdout eval once (6.1.e).
  - README numbers, then `check.ps1 full`, then RC stop (2.6.e).
- **Noted for the user:** their global push hook double-fires and tags commits that weren't pushed (tags v0.2–v0.9 so far; never v1.0.0).

## 2026-10-29 — M0, M1, M2, M4 core; spikes in progress

- **BRIEF re-read** before closing this block (2.2.c).
- **M0 done:** T0.1 scaffold (I), T0.2 check.ps1 + trace-check (I). `check.ps1 fast` green in about 4 s (11.1.a).
- **M1 done:** 410 clean messages (I, two batches), 50 hand-garbled (L), UK keyboard noise + stratified split (I): holdout 200 (23.5% clean), tuning 260 (23.8% clean); scorer (I). IDs 6.1.a–e, 6.3.a–c.
- **M2 done (L):** tokeniser, two-stage word diff (LCS anchors, then alignment with merge/split), edit rules. IDs 4.4.e, 4.5.a–e, 3.4. D19 (what counts as a changed word).
- **M3 partial:** Hunspell en_GB-ise checker (L), personal dictionary (I, T3.4), instant corrector (L). Waiting for the corpus to build SymSpell frequencies (T3.1, T3.2 SymSpell part).
- **M4 done (L):** typing session (typed buffer, D5), write gate (4.6, D6/D7/D8), AI trigger (4.4.a/b), undo (4.8, D9/D10), counters (6.5), correction engine, simulated editor (10.2). 30 engine tests on virtual time.
- **M5 partial:** LLM client (I, T5.1) with per-launch API key (D21).
- **Spike A (in progress):** see PLAN §4.1. Qwen3.5-4B: p50 317 ms, 89.1% fixed, 0.94% false edits. Gemma 4 E2B: p50 200 ms, 91.2% fixed, 2.36% false edits. Gemma 4 E4B: still downloading. Both models are fully offloaded to CUDA0.
- **Spike B (in progress):** harness ready. The run is waiting for 2 minutes of keyboard/mouse idle (2.8, D20), because the user is active at the PC.
- **Delegation log (2.12.c/e):** T0.1, T0.2, T1.1a/b, T1.3, T1.4, T3.4, T5.1 went to the implementer. T5.1 was blocked by a file lock from my own Spike B run, not its code. I reviewed it, added the API key and committed it.
- **Next task:** Spike A on E4B, then decide the model. Spike B result. Then T3.1/T3.2 (SymSpell frequencies from the corpus), M5 host and verify.

## 2026-10-29 — Planning

- **Prerequisites (3.5, 2.3.a):** .NET SDK 10.0.403 ✅ (installed by the user after a 2.6.a stop), Git 2.53.0 ✅, Node.js 24.14.1 ✅, NVIDIA driver 596.98 on RTX PRO 2000 Blackwell (sm_120, 8 GB) ✅, Windows Sandbox ✅ (`WindowsSandbox.exe` present; feature state needs elevation to query). PowerShell 7.6.9 also installed.
- **Done:** 2.2.a (BRIEF.md first commit `0850a00`, pushed with baseline tag `v0.1.0`, D1), 2.12.a (implementer agent), 3.6 (CLAUDE.md, .claude/settings.json), 2.3.b–e (PLAN.md, DECISIONS.md, pinned versions §4, traceability §9: all 223 IDs present).
- **Spike B targets available:** Notepad 11.2607, Word, Outlook (classic and new), Edge, Chrome.
- **Next task:** T0.1 scaffold (implementer), then M1 data, then Spike A and Spike B.
- **D172:** instant layer: a contraction typed without its apostrophe is that contraction, not a word with a letter dropped (4.3, 4.3.d). Stress issue #2's "llief" → "life" damage not reproduced; open.
- **D180:** brain: `Instant.Fixes` gets `oe=or` (stress issue #2 damage "oe" became "for"). Pushed to brain-candidate for the Brain gate (4.5.e).
- **D181:** D179 (sharing what installs learn) withdrawn at the user's request: the switch, relay, weekly job and approval step removed; brain address removed first; Cloudflare Worker, storage, GitHub secret and environment deleted. D178 stays.
- **D182 (13.1, 13.2, 13.3, 12.6):** one-line install fixed for clean PCs: self-contained package, Visual C++ runtime installed when missing, the app counted as started only when .NET runs in it, PowerShell 7 from its official zip without winget, exit code 1 on failure; `scripts/sandbox-install-test.ps1` checks it on a clean Windows. Idle time read from Windows' input clock (GetTickCount): after a sleep it was zero for ever, so quiet updates never installed and the hook was re-installed every tick.
- **D183 (4.1):** stress test stand-in no longer chains two fixes ("oe"→"or"→"for", runs 67, 69), checked for seeds 0–400 by `StandInTests`; nightly pass-rate decided by the e2e jobs' own result, not an API count that lagged.
- **D184 (8.6):** settings.json no longer saves the worked-out `NextWordShare`; a test checks only settings that load back are saved.
- **D185 (4.8.c):** a fix deleted (Ctrl+Backspace, a selection, a click) and its word typed back in its place within 5 minutes is not made again and the word is learnt; the same typo elsewhere is still fixed. 4 tests.
- **D186 (11.1.a):** fast check 70 s -> 19 s (the D148 simulations side by side, the four test projects at once). brain-eval.ps1's verdict fixed.
- **D187 — v2.0.0:** the 1.x line (v1.0.0 to v1.54.0) closed out as 2.0 at the user's request, before the next major change. Same code as v1.54.0 (gated); next code push is v2.1.0.
- **D188 (9.2.d):** icons in Border cards (Clean-up's boldness card, the Shortcuts card) no longer black in dark mode (`CardIcon` style); a test checks every settings page's icons in dark mode.
- **D189 (4.8.c):** a cleared message typed again is no longer taken as fixes rejected (D185 only counts a word whose text before it wasn't retyped). 2 tests.
- **D190 (4.5.a):** a slip in a two-letter word the model turns into a function word is accepted ("en email" → "an email"; LinkedIn report). `Rules.ShortFunctionWordSlip`. 1 test.
- **D191 (10.6):** with the page reported as focused but the caret in a text box on it (LinkedIn), the box is read, not the page around it. E2E test on a LinkedIn-like page.
- **D192 (4.5.a):** a two-word line can have one word fixed ("Best Wihes," → "Best Wishes,"; Intercom report). `Rules.OneChangeLineWords`. 1 test.
- **D193 (4.5):** an AI spelling fix keeps the capital the user typed ("Best Wihes," → "Best Wishes,", not "Best wishes,"). `Ai.KeepTypedCapital`. 3 tests.
- **D194 (4.5.c):** an edit never makes an all-capitals word the user didn't type ("MMMum," → "MUM,"; stress run 85). `Rules.NoNewAllCaps`. 1 test.
- **D195 (6.1, 11.1):** generated messages in real shapes (emails with greeting and sign-off, chat, lists, one-liners), slips aimed at sign-offs, capitals and two-letter words; `data/eval/shapes.jsonl`, eval by shape, typed in every editor with `-Shapes`. First run found D196 and D197.
- **D196 (4.5.a):** a "," ";" or ":" ending a line is never removed or replaced ("Thank you," kept its comma). `Rules.KeepLineEndMark`. 6 tests.
- **D197 (4.5):** a capital fix changes only case, and no fix removes a list bullet. `Rules.CapitalisationOnlyCase`. 4 tests.
- **D198 (8.4, 4.1):** official installers of six apps fetched and signature-checked for the sandbox; app drivers for WinForms, Firefox, VS Code, Notepad++, Obsidian, LibreOffice; code editors corrected on prose files only. `Apps.ProseInCodeEditors`. 10 tests.
- **D199 (10.6):** Notepad++ (Scintilla) and LibreOffice (IAccessible2) read their own way. `Apps.ScintillaReader`, `Apps.Ia2Reader`. 8 tests.
- **D200 (4.6):** a program with a brain `write` rule is never placed; VS Code written with arrows. 1 test.
- **D201 (4.6, 10.6):** brain `write` "same-line" (Firefox, Obsidian); a placed fix's tail found without the last line break (Edge ProseMirror, Intercom); tray notices in the diagnostics log. `Place.TailWithoutLastBreak`. 5 tests.
- **D202 (5.6):** the tray's hidden window never visible or activated: the app starting (or updating) no longer takes the keyboard from the field being typed in. 1 test.
- **D203 (4.5, 4.6, 11.1):** stress fuzzer with a right answer: every kind of line and list, clicks back, overtyping, Ctrl+Backspace, paste; fails on any damage; fix delivery by kind. 1 test (120 sessions; 3,000 run).
- **D204 (4.3):** a contraction is only a real one ("oer" no longer becomes "o'er"). 3 tests.
- **D205 (4.6):** fixes lost at a session break counted and logged ("session-break"). Fuzzer shows it.
- **D206 (4.1, 5.6):** every real-typing run checks the app never takes focus or shows a window, and keeps CPU (15% typing, 3% at rest), memory (400 MB) and the engine's per-key time (2 ms p99) within budget.
- **D207 (4.6, 4.4):** fixes waiting at a click or edit key, and late answers, kept and written at the next pause if the field still shows their text; the paragraph just left sent at the break. `Write.KeepAcrossBreaks`. Browser editors ~70% -> ~90% of fixes landing in the fuzzer, no damage. 4 tests.
- **D208 (4.6, 11.1):** edits mid-typing (insert, overtype, Ctrl+Backspace, paste) in 13 real editors, right-answer check; no damage; nightly.
- **D209 (4.5, 6.1):** hard-content set for the real model (`--rich`); symbols the user typed are never removed; list markers after Tabs and numbered/lettered kept. `Rules.KeepSymbols`. 10 tests.
- **D210 (4.5.c):** an edit next to a refused one is refused with it. `Rules.RefuseNextToRefused`.
- **D211 (4.5):** words typed in capitals stay in capitals. `Rules.KeepAllCaps`. 3 tests. Hard content: stupid mistakes 100 -> 13 in 300 messages.
- **D212 (4.8):** the same fix again in the same place soon after is taken as the user taking it back: not made again (user report, Claude app). `Learn.RepeatIsUndo`. 5 tests.
- **D213 (4.1, 4.3, 4.5, 4.6, 6.1, 11.1):** torture set (300 messages: lines, lists, Tabs, case, four other languages, accents, markdown, tables, long, units); nightly on GitHub: real-model scoring of the generated, hard and torture sets, 20,000-session fuzzer, third-party editors installed on a fresh runner. Fixes: foreign sentences on English lines, accents, table Tabs, Title Case, Firefox's joined lines and wrapped lines, CPU at rest. `Lang.SentenceCheck`, `Lang.*` lists, `Instant.KeepAccents`, `Rules.KeepAccents`, `Rules.KeepTitleCase`, `Rules.TitleCaseShare`, `Session.HiddenBreaks`, `Write.SameScreenLine`. Torture: 87.6% fixed, 0.47% false edits; tuning 93.3% (main 93.0%).
- **D214 (8.4):** remote-desktop apps' own text boxes (AnyDesk's chat) are corrected; the remote screen never. `Apps.RemoteDesktopTextBoxes`. 2 tests.
- **D215 (10.6, 4.1, 11.3.b):** Intercom's real reply box is TipTap; a caret reported as a selection over only a line break is read as the caret (`Read.BreakSelectionIsCaret`); why a caret is unknown is logged in counts; a TipTap page in the gate, stress and brain-gate runs; caret test at every kind of line end. User report, Intercom in Edge.
- **D216 (7.4, 4.3, 4.6):** Tab completion then "." then Enter in Intercom: the engine waits for the field to show the completion (`Suggest.ShownWaitMs`), and a mark straight after a completion takes its space (`Suggest.MarkTakesSpace`). Sandbox test in three Intercom boxes (found user keys landing 26 characters back); 5 unit tests. User report.
- **D217 (4.3):** brain: "ttthe"/"tttthe" are fixed to "the" by the instant layer (was "tithe"); stress run 92.
- **D218 (4.6.b):** Fixes for the words just typed come after a 0.9 s pause, not 1.5 s (`ActiveTypingMs` in the brain), through the Brain gate. User report ("sluggish").
- **D219 (7.4, 7.5, 4.6, 11.3):** The stress runs type as a person: suggestions on, Tab taken and read back, marks straight after, real Enter, holds of the user's keys measured (`GA_RT_HUMAN`, `-Human`, a third stress slot). Found and fixed: a shifted mark ("!", "?", ":") after a completion kept its space; a typed letter matching the suggestion hid it, so Tab went to the page (`Suggest.KeepOnMatch`). User request.
- **D220 (1.9, 4.3, 4.4, 4.5):** Spanish recognised sooner and corrected as Spanish: the Spanish dictionary as evidence, only one language's sentences sent to the model, each field's language remembered and read from the text above the caret, Spanish words at a sentence's start left for the AI; a Spanish instant layer (accents put back), a Spanish prompt that never translates, Spanish edit rules. Switches: `Lang.CorrectSpanish`, `Lang.SpanishDictionary`, `Lang.RememberMinutes`, `Lang.FieldContext`, `Lang.SpanishWordGuard`. 40 unit tests (13 typist messages end to end); the stress typist types Spanish and mixed messages. User report.
- **D221 (7.5, 7.4):** Escape while a suggestion shows only hides it (`Suggest.EscapeOnlyHides`): Lexical blurred on it and the rest of the message was lost. Found by the human typist on GitHub; 1 test.
- **D222 (4.6, 7.1):** while Enter is held for an instant fix, only instant fixes are written (`Enter.InstantOnlyWhileHeld`): an AI write held CKEditor's Enter 1.6 s. 2 tests.
- **D223 (7.4, 7.5):** the suggestion overlay arms and notes what it shows before drawing, so a key in the gap can't leave a drawn suggestion with Tab armed for the key before (the rare Tab escape: TinyMCE lost the rest of a line).
- **D224 (4.6, 7.1):** a held Enter waits only for the last word's instant fix (`Enter.HoldForLastWordOnly`): CKEditor held it 1.6 s for a fix 45 characters back. 1 test.
- **D225 (4.6, 7.1):** the user's key wins over a placed fix (`Place.KeyWins`); lag past `Perf.LagMs` logged (numbers only); typist budgets 400 ms keys, 600 ms Enter; hook max reported.
- **D226 (11.3):** Stress v2.0: the human typist also clicks into the text, presses Ctrl+Z (and puts it back), pastes, and selects all and retypes.
- **D227 (8.2):** The pause shortcut shows a semi-transparent pop-up above the tray ("Corrections paused", and the keys to resume; "Corrections on" when resumed). It takes no focus or clicks and follows light/dark. Brain: `Toast.Pause`, `Toast.PauseMs`.
- **D228 (11.3, 10.x):** E2E on D225–D227: the D226 trip-ups are Stress v2.0's only (Ctrl+Z with no redo now puts the field back whole); `Place.KeyWins` defaults off until tuned. Lag logging (D225) stays on.
- **D229 (10.2, 4.4, 11.3):** No more busy CPU at rest after a click: a kept fix not found is looked for again only after a key or every `Write.RescueEveryMs` (1 s), not every tick (400 field reads in 10 s before). An AI answer whose text our own fix changed while it was out is no longer written from that point on; it is asked again (fuzz seed 10866: "laee!" became "laet!"). Test typist: no Ctrl+End where the field read ends above a signature (email page).
- **D230 (11.3):** Stress v2.0 types at a mix of speeds (40 % fast ~100 wpm, 35 % steady ~50 wpm, 25 % slow ~28 wpm hunt and peck; slower typists write shorter messages so runs fit), and selects: Shift+Left over the word just typed and typed over, and a double click on a word back in the text. The release gate stays fast. `GA_RT_PACE` sets one pace.
- **D231 (10.2):** The Spanish suggester (57 MB managed, about 150 MB of the app's memory) loads in the background the first time Spanish is corrected, not at start; English typing never loads it, and no key waits for it. Brain: `Lang.SpanishOnDemand`. 3 tests.
- **D233 (13.3):** Updates arrive sooner, still silently: checked every 30 minutes (was hourly), installed after 3 idle minutes (was 10) or at once on lock, and an update waiting 4 hours goes in at the next one-minute break. All four are brain values (`Update.*`). 1 test.
- **D234 (9.3, 1.9):** Languages in Settings (Clean-up page), English only by default; Spanish is a switch (no download, about 2 MB shipped). Short Spanish chat messages are recognised (chat words), and a chat app remembers the language of your last message for the next one (`Lang.AppRememberMinutes`). 23 tests.
- **D235 (9.3, 1.9, 11.4):** Any of 31 languages can be added in Settings (Clean-up, Languages); each but Spanish is a download of about 1 MB, made only then, checked by SHA-256. The engine, detection and AI prompt now work for any added language. Packs built and published by `languages.yml`. 18 tests.
- **D236 (8.5, 13.x):** Report a problem (tray and report shortcut): paste what it wrote, what you wanted, a screenshot or a description. "Teach it" adds rules on this PC only (Dictionary page lists them); "Report a bug" shows everything, sends on Send to a Cloudflare relay (`relay/`, set by the brain's `reportUrl`) that files a private issue. 17 tests plus relay tests.
- **D237 (4.6.b):** Typing stalls since D218: `ActiveTypingMs` back to 1.5 s through the Brain gate.
- **D238 (10.2):** Typing lag: the Enter check at each key weighed the paragraph's language with both dictionaries every key (about 190 KB of garbage a key; collections hold the keyboard hook). Now once per word. 1 test.
- **D239 (8.2):** The pause pop-up shows however correction is paused or resumed (tray, Home page, shortcut), not only by the shortcut.
- **D240 (8.2):** The pause pop-up is the size of its content (it was a large mostly empty card).
- **D241 (8.6):** Lag tracking on the user's PC: a "perf:" line every minute while typing with app, model and whole-PC CPU, memory, collections, key delay and hold times; the daily learning publish uploads the last day's perf/lag lines (numbers only) to data/learning/perf/<pc>.txt. 1 test.
- **D242 (10.2, 11.3):** Lag in the tests: a Core budget on garbage and time per key (and no growth with the paragraph), which found and fixed the paragraph's language being weighed whole at every word (92 KB a key, growing; now 39 KB, flat); an E2E test timing each key from sent to shown with and without the app, on a quiet and a busy PC, in every stress, gate and release run; one stress slot types on a busy PC throughout. Its first run found suggestion reads between ordinary keys holding the field's program (WPF: 1 key in 20 late by 46-64 ms): a suggestion now waits for a 250 ms pause (was 90). 2 tests.
- **D243 (7.4, 11.3):** The stress runs' duplicated text was the test typist leaving a suggestion in when a fix landed as it pressed Tab; it now finds the suggestion at the caret. 3 tests; no app change.
- **D244 (10.2):** A language's suggester is built only when the user isn't typing (2 s without a key), and an added language's at the first quiet moment after start: building it mid-typing caused a 243 ms collection pause and a key 110 ms late. 1 test.
- **D245 (7.4):** No space left before a full stop: Enter typed straight after a Tab completion and "." is held until the space is out, and "word ." is tidied at a sentence end and in Spanish too ("." and ","). Brain switch Tidy.MarkSpaceAlways. 9 tests.

- **D246 (8.6, 11.3):** Refused AI edits logged as reason codes and counts (never text); every E2E run lists its missed words in missed.md. 2 tests.
- **D247 (4.3):** "Cheesr," no longer becomes "Cheese," (brain fix) and "vBest," becomes "Best," (a neighbouring key before a capital is a slip, not code; brain switch Instant.StrayBeforeCapital). 11 tests.
- **D248 (4.5.c):** A slip in a two-letter non-word now takes the model's common English word ("uy" → "my"), the stress runs' steady miss. Brain switch Rules.ShortCommonWordSlip. 1 test.
- **D249 (10.2, 11.3):** The app runs at above-normal priority, so a collection on a busy PC isn't slowed by other programs (a 207 ms key in the lag test); the test typist logs what it did, to find the source of a chat duplication.
- **D250 (7.4):** Enter is held from the moment Tab takes a completion, so "." and Enter typed while the completion goes in can't leave "viernes .".- **D251 (1.9, 6.2):** The other languages get a score: 100 made-up messages in five languages, run on GitHub with the real model and each language's pack (languages-eval.yml), plus English with those languages added. No app change.
- **D252 (1.9):** A tie between two added languages goes to the one whose dictionary knows the words, so French isn't fixed into Spanish ("restaurante"). Brain switch Lang.TieByDictionary. 1 test. First language scores: de 97%, it 98%, pt 95%, es 93%, fr 88%.
- **D253 (4.3):** "HI" at the start of a message becomes "Hi" (Shift held too long; the start of the text now counts, and the list is in the brain as Tidy.ShiftedSmallWords). 5 tests.
- **D254 (4.6):** Enter on a line with a likely typo waits (at most Enter.LineHoldMs, 800 ms) for the line's AI fixes, so a fast new line no longer leaves them behind a line break. 10 tests.
- **D255 (7.4):** Keys typed after Tab wait until the completion is in, so a completion that comes late (a fix being written) can't land among them. 3 Windows tests.
- **D256 (4.1):** Gmail compose stand-in (Smart Compose grey words) in the real-typing E2E: 22/22 fixes, no damage.
- **D257 (4.6.c):** Starting again from the field keeps the lines already typed, so fast new lines no longer lose the fixes still due on the lines above. 5 tests.
