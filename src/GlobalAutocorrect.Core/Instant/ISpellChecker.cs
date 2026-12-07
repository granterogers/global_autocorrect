namespace GlobalAutocorrect.Core.Instant;

/// <summary>Hunspell en_GB-ise validity (1.5, 3.4).</summary>
public interface ISpellChecker
{
    bool IsValid(string word);
}

/// <summary>D220: a word either dictionary knows (Spanish edit rules: a Spanish message holds names and English words too).</summary>
public sealed class EitherSpeller(ISpellChecker first, ISpellChecker second) : ISpellChecker
{
    public bool IsValid(string word) => first.IsValid(word) || second.IsValid(word);
}
