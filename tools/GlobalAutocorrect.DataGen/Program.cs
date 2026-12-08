namespace GlobalAutocorrect.DataGen;

internal static class Program
{
    private const string Usage = """
        Usage:
          GlobalAutocorrect.DataGen noise --in <messages.jsonl> --out <noisy.jsonl> --seed <int>
          GlobalAutocorrect.DataGen split --noisy <noisy.jsonl> --garbled <garbled.jsonl> --seed <int> --holdout <int> --out <dir>
          GlobalAutocorrect.DataGen freq --words <words.txt> --assets <assetsDir> --out <freq_en_GB.txt> [--lang es]
          GlobalAutocorrect.DataGen languages   (D235: the languages on offer)
          GlobalAutocorrect.DataGen freq --words <words.txt> --dic <xx.dic> --aff <xx.aff> --out <freq.txt>   (D235: language packs)
          GlobalAutocorrect.DataGen ngram --sentences <sentences.txt> --assets <assetsDir> --out <ngram.bin> [--min-count <int>]
          GlobalAutocorrect.DataGen userstyle --tuning <tuning.jsonl> --out <userstyle.jsonl> --seed <int> --per-kind <int>
          GlobalAutocorrect.DataGen learning --local <apphealth.json> --pc <id> --dir <data/learning> --out <brain/brain.json>
          GlobalAutocorrect.DataGen brain-defaults --out <brain/brain.json>
          GlobalAutocorrect.DataGen shapes --tuning <tuning.jsonl> --out <shapes.jsonl> --seed <int> --count <int> [--rich true | --torture true]
        """;

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("noise" or "split" or "freq" or "languages" or "ngram" or "userstyle" or "learning" or "brain-defaults" or "shapes"))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        var opts = ParseOptions(args.Skip(1).ToArray());
        if (opts is null)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            if (args[0] == "noise")
            {
                if (!Has(opts, "in", "out", "seed") || !int.TryParse(opts["seed"], out int seed)) return Fail();
                Commands.Noise(opts["in"], opts["out"], seed);
            }
            else if (args[0] == "ngram")
            {
                if (!Has(opts, "sentences", "assets", "out")) return Fail();
                int minCount = 3;
                if (opts.TryGetValue("min-count", out var mc) && !int.TryParse(mc, out minCount)) return Fail();
                NgramBuilder.Build(opts["sentences"], opts["assets"], opts["out"], minCount);
            }
            else if (args[0] == "userstyle")
            {
                if (!Has(opts, "tuning", "out", "seed", "per-kind") || !int.TryParse(opts["seed"], out int seed) || !int.TryParse(opts["per-kind"], out int perKind)) return Fail();
                Commands.UserStyle(opts["tuning"], opts["out"], seed, perKind);
            }
            else if (args[0] == "shapes")
            {
                // D195: messages in the shapes people type, paragraphs from the tuning set only (6.1).
                if (!Has(opts, "tuning", "out", "seed", "count") || !int.TryParse(opts["seed"], out int seed) || !int.TryParse(opts["count"], out int count)) return Fail();
                var paragraphs = JsonLines.Read<CleanMessage>(opts["tuning"]).Select(m => m.Clean).Where(c => !c.Contains('\n')).Distinct().ToList();
                var items = opts.ContainsKey("torture") ? Shapes.GenerateTorture(paragraphs, seed, count)   // D213
                    : opts.ContainsKey("rich") ? Shapes.GenerateRich(paragraphs, seed, count) : Shapes.Generate(paragraphs, seed, count);   // D209
                JsonLines.Write(opts["out"], items);
                Console.WriteLine($"shapes: {items.Count} messages ({string.Join(", ", items.GroupBy(i => i.Level).Select(g => $"{g.Key} {g.Count()}"))}) -> {opts["out"]}");
            }
            else if (args[0] == "brain-defaults")
            {
                if (!Has(opts, "out")) return Fail();
                Learning.WriteDefaults(opts["out"]);
            }
            else if (args[0] == "learning")
            {
                if (!Has(opts, "local", "pc", "dir", "out")) return Fail();
                Learning.Publish(opts["local"], opts["pc"], opts["dir"], opts["out"]);
            }
            else if (args[0] == "languages")   // D235: the catalogue, one "code npm corpus" line each, for scripts/language-packs.sh
            {
                foreach (var l in GlobalAutocorrect.Core.Text.LanguageCatalogue.All) Console.WriteLine($"{l.Code} {l.Npm} {l.Corpus}");
            }
            else if (args[0] == "freq")
            {
                if (opts.ContainsKey("dic"))   // D235: a language pack's own dictionary
                {
                    if (!Has(opts, "words", "dic", "aff", "out")) return Fail();
                    Commands.FreqFor(opts["words"], new GlobalAutocorrect.Core.Instant.HunspellSpellChecker(opts["dic"], opts["aff"], everydayWords: false), FreqTokenKind.AnyLetters, opts["out"], minCount: 3);
                    return 0;
                }
                if (!Has(opts, "words", "assets", "out")) return Fail();
                Commands.Freq(opts["words"], opts["assets"], opts["out"], opts.GetValueOrDefault("lang", "en"));   // D220: --lang es
            }
            else
            {
                if (!Has(opts, "noisy", "garbled", "seed", "holdout", "out")
                    || !int.TryParse(opts["seed"], out int seed)
                    || !int.TryParse(opts["holdout"], out int holdout)) return Fail();
                Commands.Split(opts["noisy"], opts["garbled"], seed, holdout, opts["out"]);
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {ex.GetType().Name}");
            return 1;
        }
    }

    private static int Fail()
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }

    private static bool Has(Dictionary<string, string> opts, params string[] keys) => keys.All(opts.ContainsKey);

    private static Dictionary<string, string>? ParseOptions(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length) return null;
            d[args[i][2..]] = args[i + 1];
        }
        return d;
    }
}
