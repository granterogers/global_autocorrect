# The brain

`brain.json` changes how every running copy behaves without a new build: each copy downloads it within 15 minutes (D102).

**To change a value:** add or edit it under `"tuning"` (the names below), bump `"updated"` (UTC ISO 8601), run `pwsh ./check.ps1 fast` (it checks every name is known and every value is in range), commit, and plain `git push`. A push that only touches `brain/` makes no new version and no release. A value outside its range is held to the range; a value left out goes back to its default.

**Before pushing:** a change to how text is corrected (`Rules.*`, `Instant.*`, `Tidy.*`, `Lang.*`, the `words` lists or the `prompt`) must pass `pwsh ./scripts/brain-eval.ps1` (D111, D175). Timings and switches change how fixes are typed: push them to the `brain-candidate` branch instead of main, and the Brain gate workflow runs the stress and real-use tests on them before merging to main (D138).

Switches are 1 (on) or 0 (off).


## Enter held for a pending fix (D154)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Enter.Hold` | 1 | 0–1 | D154: hold Enter in a field that sends on Enter while a fix is on its way (0 = off) |
| `Enter.MaxHoldMs` | 1500 | 300–3000 | D154: the longest Enter is held |
| `Enter.HardCapMs` | 4000 | 1000–8000 | D154: the longest, even while a write is in progress |
| `Enter.SendsAfter` | 1.5 | 1–5 | D154: sends seen (fading) before a field counts as sending on Enter |
| `Suggest.HoldKeysForCompletion` | 1500 | 0–3000 | D255: after Tab takes a suggestion, the keys typed next wait at most this long for the completion to be typed, so they always land after it ("Dan it makes my life Dan, it makes my life" when a fix was being written at the Tab); 0 = off |
| `Enter.LineHoldMs` | 800 | 0–2000 | D254, user: "when I start a new line quickly ... that somehow trips you up": in any field, Enter on a line with a likely typo waits this long at most for the line's AI fixes, so they land on their own line (0 = off: only the instant fix waits) |
| `Enter.InstantHoldMs` | 400 | 0–1500 | D156: in any field, Enter waits this long at most for the instant fix of the word just finished (0 = off) |
| `Enter.InstantOnlyWhileHeld` | 1 | 0–1 | D222: while Enter is held for an instant fix, only instant fixes are written (an AI write far back had held Enter past its budget in CKEditor) |
| `Enter.HoldForLastWordOnly` | 1 | 0–1 | D224: a held Enter waits only for the instant fix of the last word, not for one further back (CKEditor: Enter held 1.6 s for a fix 45 characters back) |
| `Enter.GapMs` | 60 | 0–300 | D161: after a held Enter is let go, the keys typed after it follow this much later (an editor handles Enter a moment late) |
| `Enter.SendCheckMs` | 300 | 100–1500 | D154: how long after Enter the field is looked at |

## Fixes placed through UI Automation (D122–D152)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Place.Enabled` | 1 | 0–1 | D122/D125/D143: place fixes in browsers (0 = arrows and retyping, as before) |
| `Place.Retries` | 3 | 1–6 | D144: tries for a refused placement |
| `Place.RetryGapMs` | 150 | 0–2000 | D167: a refused placement's next try waits this long (the editor settling) |
| `Place.SelectWaitMs` | 400 | 100–2000 | D122: wait for the field to show the fix selected |
| `Place.SettleMs` | 30 | 0–300 | D122: pause for the page's editor to take the selection |
| `Place.CkEditorSettleMs` | 120 | 0–1000 | D151: extra pause in CKEditor (Teams) |
| `Place.TypedWaitMs` | 1000 | 200–3000 | D122: wait for the replacement to show |
| `Place.ReturnWaitMs` | 500 | 100–2000 | D122: wait for the caret to be back |
| `Place.KeyWins` | 0 | 0–1 | D225: a key pressed while a fix on an earlier line is being placed sends the caret back with the fix untouched (it waits for the next pause): keys aren't held for the whole placement. D228: off until tuned (E2E: the fixes it put off all landed once typing stopped, and the idle CPU budget failed in five editors) |
| `Toast.Pause` | 1 | 0–1 | D227: the pause shortcut shows a pop-up above the tray saying correction is paused (or on) and which keys undo it (0 = off) |
| `Toast.PauseMs` | 2500 | 800–10,000 | D227: how long the pause pop-up stays before it fades |
| `Perf.AboveNormalPriority` | 1 | 0–1 | D249: the app runs at above-normal priority, so a collection that holds the keyboard hook isn't slowed by other programs on a busy PC (read at start) |
| `Perf.LagMs` | 150 | 30–2000 | D225: a key held or delayed this long by the app is written to the diagnostics log as lag (numbers and program only), so the user's felt lag can be traced |
| `Place.StrayCopyRepair` | 1 | 0–1 | D151: take out a fix typed beside the word (0 = off) |
| `Hold.MaxMs` | 3000 | 500–10,000 | D122: the longest the user's keys are held during a write |

## What the app learns per program (D81–D137)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Health.RetypeAfter` | 0.25 | 0.05–3 | D89/D95/D121: failures (fading) before a program changes how it's written to |
| `Health.PlaceFailuresBeforeUnsafe` | 2 | 1–20 | D137: placed-fix failures before placing stops in a program |
| `Health.PlaceRefusalsBeforeAvoid` | 4 | 1–50 | D162: refused placements (fading) before placing stops in a program |
| `Health.PlaceRefusalShare` | 5 | 1–100 | D162: and more than one in this many of its fixes |
| `Health.PlaceFailureShare` | 20 | 2–200 | D137: and more than one in this many of its fixes |

## Writing and checking (D81, D65, D124)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Write.StuckLimit` | 8 | 2–50 | D81: field disagreements in a row before a write is given up |
| `Write.StuckMs` | 1500 | 300–10,000 | D81: within this long |
| `Ai.RetryAfterMs` | 40 | 10–500 | D65: retry a read that lagged the keys |
| `Ai.MaxReadRetries` | 20 | 2–100 | D65/D124: retries before the AI gives up on a field |
| `Ai.MaxRevisitsPerSession` | 20 | 0–200 | D49: looks back at earlier text per session |
| `Session.ResyncKeepsLines` | 1 | 0–1 | D257, user: after a few fast new lines "previous lines get forgotten": starting again from what the field shows keeps the lines the record had, not only the line being typed (0 = the line only, as before) |
| `Session.HiddenBreaks` | 1 | 0–1 | D213: a resync from a field that shows fewer line breaks than were typed (Firefox's rich editors join their paragraphs when read) takes only the line being typed, never the line above with it |
| `Session.UnshownAfterMs` | 1200 | 300–5000 | D124: keys the field never showed are dropped from the record after this long |
| `Learn.AfterMs` | 5000 | 1000–60,000 | 8.5: a word is learnt once it has stood this long |
| `Learn.TypedBackWithinSeconds` | 300 | 10–3600 | D185: a fix deleted and its word typed back in its place within this long is a fix the user didn't want |
| `Learn.TypedBackContextChars` | 8 | 3–24 | D185: how much of the text before a fix must be the same for a retyped word to be at its place (not the same typo elsewhere) |

## Suggestions and phrases (D59, D94, D97, D142)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Predict.ReadRetries` | 6 | 0–30 | D59/D150: re-reads while the field catches up |
| `Predict.ReadRetryMs` | 25 | 5–200 | D59: between them |
| `Predict.WaitForPauseMs` | 250 | 20–1000 | D94: typing pause before a suggestion is looked for. D242: 250, was 90: ordinary typing leaves 100-250 ms between keys, so the field was read between keys, and a read holds the field's program (60 ms in WPF): the next letter showed late |
| `Predict.LightWaitForPauseMs` | 500 | 50–2000 | D97: in programs whose reads are slow. D242: 500, was 300 (the usual pause is 250 now) |
| `Predict.UseModel` | 1 | 0–1 | D159: rank word completions by the AI model's reading of the sentence (0 = the word list only) |
| `Predict.ModelTimeoutMs` | 250 | 50–1500 | D159: how long a suggestion waits for the model before using the word list |
| `Predict.ModelContextChars` | 300 | 50–1500 | D159: how much text before the caret the model reads |
| `Predict.ModelMinChance` | 0.15 | 0–1 | D159: the model's pick needs at least this chance |
| `Predict.ModelNextMinChance` | 0.7 | 0–1 | D163: a next word (nothing typed yet) from the model needs this share of its word choices |
| `Predict.ModelLead` | 2 | 1–10 | D159: and this many times the next candidate's |
| `Phrases.MinUses` | 3 | 2–20 | D142: uses before a phrase is offered |
| `Phrases.MinDays` | 2 | 1–30 | D142: on at least this many days |
| `Phrases.AgreeShare` | 0.7 | 0.5–1 | D142: share of times the same words followed |
| `Phrases.ForgetAfterDays` | 90 | 7–730 | D142: unused phrases are forgotten after this long |

## Correction judgements (D140, D145)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Instant.ShortPickMaxLength` | 2 | 0–5 | D140: an instant fix that shortens a word to this many letters or fewer is left to the AI |
| `Load.QuietMs` | 2000 | 0–30000 | D244: a heavy load (a language's suggester) waits until no key has come for this long: building it causes collections that hold the user's keys (0 = load at once) |
| `Load.WarmLanguages` | 1 | 0–1 | D244: the suggesters of languages the user added load at the first quiet moment after start, not at the first word typed in them (0 = at first use) |
| `Lang.SpanishOnDemand` | 1 | 0–1 | D231: the Spanish suggester (about 150 MB of the process) loads when Spanish is first corrected, not at start: most users never type Spanish (0 = at start) |
| `Lang.ShortLineWords` | 5 | 0–20 | D145: a line this short with one foreign word and no English one reads as foreign |
| `Lang.ForeignRatio` | 1.5 | 1–5 | D116: foreign words needed per English word |
| `Lang.SentenceCheck` | 1 | 0–1 | D213: the instant layer leaves a word alone when its own sentence reads as another language, not only its line ("Ich bin heute im Büro." after English on one line: "im" became "I'm") |
| `Lang.SpanishDictionary` | 1 | 0–1 | D220: a word the Spanish dictionary has and the English one hasn't counts as Spanish (Spanish typed without accents, less common words) |
| `Lang.TieByDictionary` | 1 | 0–1 | D251: two added languages equally likely by their common words: the one whose dictionary knows more of the words wins (French "Le restaurant" was read as Spanish, listed first, and fixed into Spanish); 0 = the first listed, as before |
| `Lang.CorrectSpanish` | 1 | 0–1 | D220, user: "perhaps even include Spanish correction": Spanish is corrected as Spanish (Spanish dictionary, Spanish prompt); 0 = left as typed, as before |
| `Lang.RememberMinutes` | 10 | 0–240 | D220: a field that was last written in another language stays in it this long, until a sentence reads as English (the first words of a sentence are too few to tell); 0 = off |
| `Lang.AppRememberMinutes` | 60 | 0–480 | D234, user: "often I'm in WhatsApp typing Spanish and it's not detected": a program last written in another language stays in it this long for a new field (a chat app's box is a new field after each message), until a sentence reads as English; 0 = off |
| `Lang.SpanishWordGuard` | 1 | 0–1 | D220: a word of three letters or more that is Spanish, not English, is left for the AI while its sentence has no English word yet ("Bueno" became "Been", "Oye" "One") |
| `Lang.FieldContext` | 1 | 0–1 | D220: at the first word typed in a field, the text already above the caret says which language it is in (a reply under a Spanish message) |

## Rule switches (D175): 1 = on, 0 = off; the safety rules (numbers, links, line breaks, objects) have none

| Name | Default | Range | What it does |
|---|---|---|---|
| `Rules.WholeRejectOnProtected` | 0 | 0–1 | 4.5.d as written: a changed number, URL or email refuses the whole correction (D173 turned it off: only that edit is refused) |
| `Rules.JoinNonWords` | 1 | 0–1 | D173: pieces that aren't words may be joined into one word ("apprectea d." → "appreciated.") |
| `Rules.ShortFunctionWordSlip` | 1 | 0–1 | D190: a one-letter slip in a two-letter word that isn't common English may become a function word ("en email" → "an email") |
| `Rules.ShortCommonWordSlip` | 1 | 0–1 | D248: D190's two-letter slip also when the model's word is a common English word ("uy" → "my") and the typed one is no word at all |
| `Rules.NoSplitOfValidWord` | 1 | 0–1 | D37: a space never splits a real word ("inorganic" → "in organic") |
| `Rules.UnitAfterNumber` | 1 | 0–1 | D133: a short known word after a number is a unit, never changed ("10 mins") |
| `Rules.NoSpellingVariant` | 1 | 0–1 | D133: a correctly spelled word is never swapped for its other spelling ("colour" → "color") |
| `Rules.NoNewAllCaps` | 1 | 0–1 | D194: an edit never makes an all-capitals word out of one the user didn't type in capitals ("MMMum," → "MUM,") |
| `Rules.NoRepeatedWord` | 1 | 0–1 | D148: an edit never makes the same word twice in a row ("by by") |
| `Rules.NoDoubledPunctuation` | 1 | 0–1 | D136: a mark is never added beside the same mark (",,") |
| `Rules.OneWordLine` | 1 | 0–1 | D110: on a line of one word, fixing it is not a rewrite ("Thakms,") |
| `Ai.KeepTypedCapital` | 1 | 0–1 | D193: an AI spelling fix keeps the capital the user typed ("Best Wihes," → "Best Wishes,", not "Best wishes,") |
| `Rules.KeepLineEndMark` | 1 | 0–1 | D196: a "," ";" or ":" ending a line (a greeting, a sign-off, a list's lead-in) is never removed or replaced |
| `Rules.CapitalisationOnlyCase` | 1 | 0–1 | D197: a capital fix changes the case of letters and nothing else (a list's "- " was dropped with one) |
| `Apps.RemoteDesktopTextBoxes` | 1 | 0–1 | D214: AnyDesk, TeamViewer and the other remote-desktop apps are corrected in their own Edit boxes (a chat box), never on the remote screen |
| `Apps.ProseInCodeEditors` | 1 | 0–1 | D198: VS Code, Notepad++ and other code editors are corrected on a prose file (.md, .txt, untitled), never on code |
| `Apps.ScintillaReader` | 1 | 0–1 | D199: Notepad++ and other Scintilla editors are read with their own window messages (they give UI Automation no text) |
| `Apps.Ia2Reader` | 1 | 0–1 | D199: LibreOffice and other IAccessible2 apps are read through IAccessible2 (they give UI Automation no text) |
| `Suggest.ShownWaitMs` | 800 | 0–3000 | D216: after Tab types a completion, the engine waits up to this long for the field to show it before checking or fixing anything (Intercom's heavy page was still taking its letters) |
| `Suggest.KeepOnMatch` | 1 | 0–1 | D219 (7.5): a typed letter that matches the suggestion's next one keeps the rest on screen, and Tab still takes it (it hid, and Tab went to the page) |
| `Suggest.EscapeOnlyHides` | 1 | 0–1 | D221 (7.5): Escape while a suggestion shows only hides it and never reaches the app (Lexical's editors lose the focus on Escape: the user's typing went nowhere) |
| `Suggest.MarkTakesSpace` | 1 | 0–1 | D216: a full stop, comma or other mark typed straight after a Tab completion goes where the completion's space is ("questions ." became "questions.") |
| `Read.BreakSelectionIsCaret` | 1 | 0–1 | D215: a selection holding no text, or only a line break, is the caret at its end: Chromium reports the caret that way at a paragraph's edge in TipTap/ProseMirror (Intercom), and the caret was taken as unknown |
| `Place.TailWithoutLastBreak` | 0 | 0–1 | D201: off: a placed fix's tail also looked for without its last line break (Chromium leaves it out at an empty paragraph's start); the caret couldn't be brought back there safely |
| `Write.SameScreenLine` | 1 | 0–1 | D213: where the brain keeps fixes on the caret's own line ("same-line"), a fix on a line the box wrapped counts as another line: Firefox takes one more arrow at a wrap |
| `Write.RescueEveryMs` | 1000 | 100–10,000 | D229: with no new key, a kept fix (D207) not found in the field is looked for again only this often: each look reads the whole field |
| `Write.KeepAcrossBreaks` | 1 | 0–1 | D207: an AI fix waiting when the typing session ends (a click, Ctrl+End, a paste) is kept and written at the next pause if the field still shows its text |
| `Rules.KeepSymbols` | 1 | 0–1 | D209: a symbol the user typed (emoji, &, #, @, %, brackets, quote marks, currency; D213: a Tab) is never removed by a fix |
| `Rules.KeepAccents` | 1 | 0–1 | D213: an accent the user typed is never taken away by a fix ("café" → "cafe") |
| `Rules.RefuseNextToRefused` | 1 | 0–1 | D210: an edit within a character of a refused one is part of the same change and is refused too |
| `Rules.KeepAllCaps` | 1 | 0–1 | D211: a word the user typed in capitals (ASAP, TODO, FYI) stays in capitals; a typo in one may still be fixed into capitals |
| `Rules.KeepTitleCase` | 1 | 0–1 | D213: on a line in Title Case (a heading, a subject line) a capital the user typed is never made small ("Minutes Of The Board Meeting" became "Minutes of the Board Meeting") |
| `Rules.TitleCaseShare` | 0.75 | 0.5–1 | D213: share of a line's words (three or more) that start with a capital for it to be in Title Case |
| `Learn.RepeatIsUndo` | 1 | 0–1 | D212: a fix about to be made again in the same place soon after it was made was taken back by the user: not made, remembered as a mistake |
| `Rules.OneChangeLineWords` | 2 | 1–3 | D192: with Rules.OneWordLine on, a line of up to this many words may have one word fixed ("Best Wihes,") |
| `Instant.Contractions` | 1 | 0–1 | D172: a contraction typed without its apostrophe becomes that contraction ("wasnt" → "wasn't") |
| `Instant.KeepAccents` | 1 | 0–1 | D213: a word with an accented letter (café, résumé) is left to the AI, never fixed by the instant layer |
| `Instant.StrayBeforeCapital` | 1 | 0–1 | D247: a key next to the capital's hit just before it is taken out ("vBest" → "Best"); off, such a word is left as code |
| `Instant.HeldShift` | 1 | 0–1 | D96: Shift held into the second letter is fixed ("THe" → "The") |
| `Instant.Names` | 1 | 0–1 | D92: a slip of a name shown near the field becomes that name |
| `Tidy.SpaceBeforePunctuation` | 1 | 0–1 | D55: "steps ." → "steps." |
| `Tidy.MarkSpaceAlways` | 1 | 0–1 | D245: "steps ." → "steps." at a sentence end and in another language too ("." and "," only there), and before a held Enter |
| `Tidy.MissingSpaceAfter` | 1 | 0–1 | D55: "end.Next" → "end. Next" |
| `Tidy.GluedNumber` | 1 | 0–1 | D82: a word and a number typed together are spaced |
| `Tidy.DoubleSpace` | 1 | 0–1 | D55: two spaces between words become one |
| `Tidy.CapitalI` | 1 | 0–1 | D55: a lower-case "i" becomes "I" |
| `Tidy.TwoCapitals` | 1 | 0–1 | D96: two capitals at a word's start ("HEllo") are fixed |
| `Tidy.SentenceStart` | 1 | 0–1 | D55: a sentence's first word gets its capital |

## Updates (D131, D174)

| Name | Default | Range | What it does |
|---|---|---|---|
| `Update.IdleMinutes` | 3 | 2–60 | D131/D174: a found update installs by itself after this long without keyboard or mouse (or at once when the PC is locked). D233: 3 (was 10) |
| `Update.CheckMinutes` | 30 | 10–1440 | D233: how often GitHub is asked for a newer release (was every hour) |
| `Update.OverdueHours` | 4 | 1–48 | D233: an update waiting this long for idle minutes installs at a shorter break instead (Update.OverdueIdleSeconds) |
| `Update.OverdueIdleSeconds` | 60 | 15–600 | D233: the break an overdue update installs in (no keyboard or mouse this long) |

## Engine timings (a new engine is built when one changes)

| Name | Default | Range |
|---|---|---|
| `ActiveTypingMs` | 1500 | 500–5000 |
| `WriteGapMs` | 150 | 50–1000 |
| `WriteDeadlineMs` | 60,000 | 5000–120,000 |
| `InstantQuietMs` | 60 | 20–500 |
| `RevisitAfterMs` | 1500 | 0–10,000 |
| `MaxLineBreaksCrossed` | 8 | 0–50 |
| `ContextSentences` | 3 | 1–6 |
| `ShakyAppGapMs` | 600 | 0–3000 |
| `ParagraphsLookedBack` | 3 | 0–10 |
| `RetypeMaxDistance` | 300 | 0–1000 |
| `LongFixDistance` | 40 | 10–1000 |
| `LongFixQuietMs` | 1500 | 0–5000 |
| `WriteSettleMs` | 200 | 0–3000 |

## Correction rules (D111: check with brain-eval first)

| Name | Range |
|---|---|
| `Rules.MaxNormalisedDistance` | 0.2–0.8 |
| `Rules.MaxChangedWordRatio` | 0.2–0.9 |
| `Rules.MaxNonWordDistance` | 0.3–0.9 |
| `Rules.AcceptLikelyKeyboardSlips` | 0–1 |
| `Rules.LenientWithNonWords` | 0–1 |
| `Rules.AddQuestionMarks` | 0–1 |

## Word lists (D175: check with brain-eval first)

Under `"words"`, by list name: `{ "add": [...], "remove": [...] }`. Added entries join the built-in ones; `remove` takes a built-in one out (for a pair list, by its typed side). Entries are 1–64 characters; a pair is `typed=meant`. A list left out is the built-in one. Example: `"words": { "Instant.Fixes": { "add": ["recieve=receive"] } }`.

| Name | Kind | Built in | What it is for |
|---|---|---|---|
| `Words.Known` | words | 79 | D133: words the en_GB dictionary doesn't list (short forms, units, chat words): never typos, for every layer |
| `Words.NeverChange` | words, exact case | 0 | D175: words no layer ever changes, as typed (names, product words) |
| `Instant.Fixes` | pairs | 0 | D175: typed=meant pairs the instant layer fixes the moment the word ends (only words the dictionary doesn't know) |
| `Instant.Leave` | words | 0 | D175: typed words the instant layer leaves to the AI, which sees the sentence (a guess between very different words) |
| `Words.Function` | words | 38 | 4.5.b: short function words the AI may add or drop |
| `Words.SpellingPairs` | pairs, exact case | 10 | D133: UK=US spelling endings; a correctly spelled word is never swapped for its other spelling |
| `Words.SpellingPairsKnownOnly` | pairs, exact case | 3 | D133: UK=US pairs that also look like typo fixes ("untill"), only for a word the dictionary knows |
| `Sentence.Abbreviations` | words | 26 | 4.4.a: words whose full stop doesn't end a sentence (for the AI's context) |
| `Tidy.Abbreviations` | words | 34 | D55: words after which the next word doesn't get a sentence capital |
| `Tidy.ShiftedSmallWords` | words | 20 | D78, D253: two-letter words that Shift held a moment too long turns into capitals, fixed where a sentence or the text starts ("IF" -> "If", "HI" -> "Hi"); never IT, US, UK, OK |
| `Lang.English` | words | 88 | D116: common English words that make a sentence English (other languages get no fixes) |
| `Lang.Spanish` | words | 193 | D116, D213: common Spanish words that are not English ones (a sentence full of them gets no fixes) |
| `Lang.French` | words | 71 | D116, D213: common French words that are not English ones (a sentence full of them gets no fixes) |
| `Lang.Portuguese` | words | 41 | D116, D213: common Portuguese words that are not English ones (a sentence full of them gets no fixes) |
| `Lang.Italian` | words | 70 | D116, D213: common Italian words that are not English ones (a sentence full of them gets no fixes) |
| `Lang.German` | words | 76 | D116, D213: common German words that are not English ones (a sentence full of them gets no fixes) |

## Other sections

- `write`: per program, `"retype"`, `"arrows"` or `"same-line"` (D102, D201): how fixes are typed there (`same-line`: arrows, fixes on the caret's own line only). A program with a rule is never placed (D200).
- `prompt`: the AI's instructions and examples (D111: check with brain-eval first).
- `promptSpanish`: the same for a sentence that reads as Spanish (D220; built in: `PromptTemplate.Spanish`). Same shape and checks as `prompt`.
- `reportUrl`: where "Report a problem" sends a bug report the user chose to send (D236): the Cloudflare relay (`relay/`), https on the default port only. Without it reports wait in each PC's outbox; once set they go within 15 minutes.
- `apps`, `mistakes`, `pcs`: counts learnt on PCs (D103, D138), written by `scripts/publish-learning.ps1`. Not edited by hand.
