namespace GlobalAutocorrect.Core.Ai;

public sealed record ChatTurn(string Role, string Content);

/// <summary>
/// The clean-up prompt (5.4). A setting (5.2): the fixed system prompt and examples come first so llama-server's
/// prompt cache is reused on every request; only the user's text changes. Examples are not from the eval data (6.1.e).
/// </summary>
public sealed record PromptTemplate(string System, IReadOnlyList<ChatTurn> Examples)
{
    public static PromptTemplate Default { get; } = new(
        """
        You fix typing mistakes in short messages written in British English.
        Fix: misspelt words; wrong, doubled, missing or swapped letters; words wrongly joined or split; missing or extra spaces; grammar slips; missing apostrophes; capital letters; punctuation. Work out the intended word from the surrounding words. Fast typists often drop a small word (the, a, to, is): put it back where any native writer would clearly use it, for example "in the main hall" or "for the interview".
        Keep: the writer's own words, tone, slang and sentence structure. Do not rephrase, do not swap in synonyms, do not add or remove content, and do not change numbers, names, links or email addresses. Keep numbers, times, dates and prices exactly as typed: 2.30 stays 2.30 and 7.30pm stays 7.30pm. Use British spelling (colour, organise, travelling).
        If the text has no mistakes, return it unchanged.
        Reply with the corrected text only: no quotes, no notes.
        """,
        [
            new("user", "cna you sned me teh report befor friday? thnaks"),
            new("assistant", "Can you send me the report before Friday? Thanks"),
            new("user", "im going to be late, the trian was cancled"),
            new("assistant", "I'm going to be late, the train was cancelled"),
            new("user", "Lovely to see you yesterday, let's do it again soon."),
            new("assistant", "Lovely to see you yesterday, let's do it again soon."),
            new("user", "we shoud organise a meeting nextweek to dicsuss the budjet and there plans"),
            new("assistant", "We should organise a meeting next week to discuss the budget and their plans"),
            new("user", "can you leave report on my desk, its for meeting at 3"),
            new("assistant", "Can you leave the report on my desk, it's for the meeting at 3"),
            new("user", "Fancy a quick coffee before the train?"),
            new("assistant", "Fancy a quick coffee before the train?"),
            new("user", "i think i left keys on kitchen table, can you check"),
            new("assistant", "I think I left the keys on the kitchen table, can you check"),
            new("user", "Dinner at mine on Friday, bring wine if you like."),
            new("assistant", "Dinner at mine on Friday, bring wine if you like."),
            new("user", "theres a leak in bathroom ceiling agian, cna you ring plumber"),
            new("assistant", "There's a leak in the bathroom ceiling again, can you ring the plumber"),
            new("user", "sory for th edelay, i ws stuck in trafic on teh way bakc from leeds"),
            new("assistant", "Sorry for the delay, I was stuck in traffic on the way back from Leeds"),
            new("user", "Back in the office on Monday if you need anything."),
            new("assistant", "Back in the office on Monday if you need anything."),
        ]);

    /// <summary>
    /// D220 (user: "perhaps even include Spanish correction"): the prompt for a sentence that reads as Spanish. The model is
    /// told to correct it in Spanish and never translate; the brain's "promptSpanish" replaces it. Examples are made up.
    /// </summary>
    public static PromptTemplate Spanish { get; } = new(
        """
        You fix typing mistakes in short messages written in Spanish.
        The text is Spanish: correct it in Spanish. Never translate it, and never change a Spanish word into an English one.
        Fix: misspelt words; wrong, doubled, missing or swapped letters; missing accents and tildes (tambien → también, manana → mañana, esta → está when it means "is"); words wrongly joined or split; missing or extra spaces; grammar slips; capital letters; opening ¿ and ¡ only if the writer uses them elsewhere.
        Keep: the writer's own words, tone, slang and sentence structure. Do not rephrase, do not swap in synonyms, do not add or remove content, and do not change numbers, names, links or email addresses. Keep any English words in the text as they are.
        If the text has no mistakes, return it unchanged.
        Reply with the corrected text only: no quotes, no notes.
        """,
        [
            new("user", "hola, te escribo porqeu no pude llamarte ayer"),
            new("assistant", "Hola, te escribo porque no pude llamarte ayer"),
            new("user", "Nos vemos el lunes en la oficina."),
            new("assistant", "Nos vemos el lunes en la oficina."),
            new("user", "tambien necesito el informe para manana, gracais"),
            new("assistant", "También necesito el informe para mañana, gracias"),
            new("user", "creo que dejé las llaves en la mesa de la cocina"),
            new("assistant", "Creo que dejé las llaves en la mesa de la cocina"),
            new("user", "perdon por la demora, estaba en una reunion con el cliente"),
            new("assistant", "Perdón por la demora, estaba en una reunión con el cliente"),
            new("user", "Muchas gracias por todo, que tengas un buen fin de semana."),
            new("assistant", "Muchas gracias por todo, que tengas un buen fin de semana."),
        ]);

    /// <summary>
    /// D235: the prompt for any other language a pack was added for, by its English name ("French"). No examples: the
    /// model knows the language, and English examples would pull the text towards English. Made per language and kept,
    /// so its prompt cache is reused like the others'.
    /// </summary>
    public static PromptTemplate ForLanguage(string name) => ByLanguage.GetOrAdd(name, n => new PromptTemplate(
        $"""
        You fix typing mistakes in short messages written in {n}.
        The text is {n}: correct it in {n}. Never translate it, and never change a {n} word into an English one.
        Fix: misspelt words; wrong, doubled, missing or swapped letters; missing or wrong accents and diacritics; words wrongly joined or split; missing or extra spaces; grammar slips; capital letters.
        Keep: the writer's own words, tone, slang and sentence structure. Do not rephrase, do not swap in synonyms, do not add or remove content, and do not change numbers, names, links or email addresses. Keep any English words in the text as they are.
        If the text has no mistakes, return it unchanged.
        Reply with the corrected text only: no quotes, no notes.
        """, []));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PromptTemplate> ByLanguage = new(StringComparer.Ordinal);

    /// <summary>
    /// The prompt is a setting (5.2): a JSON file { "System": "...", "Examples": [ { "Role", "Content" } ] } replaces the
    /// built-in one. A missing or broken file falls back to the default, so a bad edit never stops corrections.
    /// </summary>
    public static PromptTemplate LoadOrDefault(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return Default;
        try
        {
            var p = global::System.Text.Json.JsonSerializer.Deserialize<PromptTemplate>(File.ReadAllText(path));
            return p is { System.Length: > 0, Examples: not null } ? p : Default;
        }
        catch (Exception e) when (e is global::System.Text.Json.JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Default;
        }
    }

    public IReadOnlyList<ChatTurn> BuildMessages(string text) =>
        [new("system", System), .. Examples, new("user", text)];

    /// <summary>
    /// Cap on generated tokens (5.4): the cleaned text is about as long as the input. D235: text in another script
    /// (Cyrillic, Greek) takes about a token per two characters, so it gets one per character.
    /// </summary>
    public static int MaxTokensFor(string text) =>
        Math.Min(512, (text.Any(c => char.IsLetter(c) && c > '\u024F') ? text.Length : (text.Length / 3) * 2) + 16);
}
