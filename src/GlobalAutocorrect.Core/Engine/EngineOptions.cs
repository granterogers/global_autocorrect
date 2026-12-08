using GlobalAutocorrect.Core.Text;

namespace GlobalAutocorrect.Core.Engine;

/// <summary>Timing and behaviour settings for Feature A (4.4, 4.6). All are user or tuning settings.</summary>
public sealed record EngineOptions
{
    /// <summary>4.4.a: AI pass after this pause. Setting range 300–2000 ms.</summary>
    public int PauseMs { get; init; } = 700;

    /// <summary>4.6.b: the last two words become fixable after this pause.</summary>
    public int ActiveTypingMs { get; init; } = 1500;

    /// <summary>4.6.c: an AI write needs this long without a key.</summary>
    public int WriteGapMs { get; init; } = 150;

    /// <summary>
    /// A queued write that can't go out within this time is dropped. D41: was 6 s, so a fast typist's fixes for a long
    /// reply expired before the next 150 ms gap (user report, Intercom). Staleness is caught anyway: the write is
    /// re-checked against the field and typed text just before it goes out (4.6.c) and verified after (4.6.d).
    /// </summary>
    public int WriteDeadlineMs { get; init; } = 60_000;

    /// <summary>
    /// D47: an instant fix waits until no key has arrived for this long. Written the moment the word ended, a key already
    /// on its way (not yet seen by the hook) was deleted with the space: "teh d" became "tthe og" (CI screen tests).
    /// </summary>
    public int InstantQuietMs { get; init; } = 60;

    /// <summary>D49: after this long without a key, recently typed sentences that still hold an obvious misspelling are
    /// sent to the AI again (0 turns it off).</summary>
    public int RevisitAfterMs { get; init; } = 1500;

    /// <summary>D43: correct the whole current paragraph, not only what was typed since the last click or paste.</summary>
    public bool FixWholeParagraph { get; init; } = true;

    /// <summary>
    /// D234, user: "the default is only English, and if we want to add a language, that we do through settings": Spanish
    /// is corrected as Spanish only when the user has added it under Settings, Clean-up, Languages. Off, Spanish is still
    /// recognised and left as typed (D116). Settings default to English only; the engine's own default keeps it on.
    /// </summary>
    public bool CorrectSpanish { get; init; } = true;

    /// <summary>D39: how many line breaks typed since a word a fix may still cross to reach it.</summary>
    public int MaxLineBreaksCrossed { get; init; } = 8;

    /// <summary>4.4.b: current sentence plus up to two before it.</summary>
    public int ContextSentences { get; init; } = 3;

    /// <summary>D98: in a program whose arrow-key fixes went wrong recently, a fix far behind the caret waits this long without a key.</summary>
    public int ShakyAppGapMs { get; init; } = 600;

    /// <summary>D101: how many earlier paragraphs are looked back over for lines the AI hasn't seen yet.</summary>
    public int ParagraphsLookedBack { get; init; } = 3;

    /// <summary>D89/D101: a fix further back than this is never retyped (too much to delete and type again).</summary>
    public int RetypeMaxDistance { get; init; } = 300;

    /// <summary>D117: a fix further back than this (or on an earlier line) waits for <see cref="LongFixQuietMs"/> without a key.</summary>
    public int LongFixDistance { get; init; } = 40;

    /// <summary>D117: how long without a key a long fix waits for (4.6.b's pause).</summary>
    public int LongFixQuietMs { get; init; } = 1500;

    /// <summary>D119: after a fix goes in, the next one waits this long, so the editor has caught up with the first.</summary>
    public int WriteSettleMs { get; init; } = 200;

    public bool InstantEnabled { get; init; } = true;

    /// <summary>D55: spacing and punctuation fixed by the instant layer (space before ".", two spaces, "i", sentence starts).</summary>
    public bool TidySpacing { get; init; } = true;
    public bool AiEnabled { get; init; } = true;

    public EditRuleSettings Rules { get; init; } = new();

    public EngineOptions Validate() => this with { PauseMs = Math.Clamp(PauseMs, 300, 2000) };
}
