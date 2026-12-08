using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace GlobalAutocorrect.Core.Text;

/// <summary>One pack in the release's <c>languages.json</c>: its zip, size and SHA-256.</summary>
public sealed record PackEntry(string Code, string File, long Bytes, string Sha256);

/// <summary>
/// D235: the language packs on this PC, in <c>%LOCALAPPDATA%\GlobalAutocorrect\cache\languages\&lt;code&gt;</c> (11.4).
/// A pack is downloaded only when the user adds its language in Settings: the release's <c>languages.json</c> says its
/// zip's size and SHA-256, the zip is checked against both and unpacked to a folder of its own, then moved into place,
/// so a half-done download never looks installed. Packs hold only a dictionary, a word-frequency list and their
/// licence; nothing is ever sent.
/// </summary>
public sealed class LanguagePacks(string root, Func<Uri, CancellationToken, Task<byte[]>> fetch)
{
    /// <summary>The release assets' address: <c>https://github.com/{repo}/releases/download/{tag}/</c>.</summary>
    public static Uri BaseUrl { get; } = new($"https://github.com/{Updates.Releases.Repository}/releases/download/{LanguageCatalogue.ReleaseTag}/");

    /// <summary>No pack is near this; a bigger answer is refused unread.</summary>
    public const long MaxPackBytes = 40L * 1024 * 1024;

    public string Root => root;

    public string DirFor(string code) => Path.Combine(root, code);

    public bool IsInstalled(string code) =>
        File.Exists(Path.Combine(DirFor(code), "pack.dic")) && File.Exists(Path.Combine(DirFor(code), "pack.aff")) && File.Exists(Path.Combine(DirFor(code), "freq.txt"));

    /// <summary>The installed pack for <paramref name="code"/>, with its suggester made when first used (D231), or null.</summary>
    public LanguagePack? Load(string code, Instant.ISpellChecker english, Action<string>? diagnose = null)
    {
        if (LanguageCatalogue.Find(code) is not { } info || !IsInstalled(code)) return null;
        try
        {
            return LanguagePack.Load(DirFor(code), info.Code, info.Name, english,
                freq => new Instant.LazySuggester(() => new Instant.SymSpellSuggester(freq), diagnose));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            diagnose?.Invoke($"language: pack {code} not loaded ({e.GetType().Name}, D235)");
            return null;
        }
    }

    /// <summary>
    /// Downloads and installs <paramref name="code"/>'s pack, unless it is installed. Throws
    /// <see cref="InvalidDataException"/> when the release has no such pack or the zip isn't the one listed.
    /// </summary>
    public async Task InstallAsync(string code, CancellationToken ct)
    {
        if (IsInstalled(code)) return;
        if (LanguageCatalogue.Find(code) is null) throw new InvalidDataException($"No language {code}.");
        var index = await fetch(new Uri(BaseUrl, "languages.json"), ct).ConfigureAwait(false);
        var entry = Index(index).FirstOrDefault(e => e.Code == code) ?? throw new InvalidDataException($"No pack for {code}.");
        if (entry.Bytes > MaxPackBytes || entry.File.Contains('/') || entry.File.Contains('\\') || entry.File.Contains(".."))
            throw new InvalidDataException($"Pack {code} is not usable.");
        var zip = await fetch(new Uri(BaseUrl, entry.File), ct).ConfigureAwait(false);
        if (zip.LongLength != entry.Bytes || !Convert.ToHexString(SHA256.HashData(zip)).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Pack {code} did not match its checksum.");
        Unpack(code, zip);
    }

    /// <summary>The packs <c>languages.json</c> lists (a broken file lists none).</summary>
    public static IReadOnlyList<PackEntry> Index(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<PackEntry>();
            foreach (var p in doc.RootElement.GetProperty("packs").EnumerateArray())
                list.Add(new PackEntry(p.GetProperty("code").GetString()!, p.GetProperty("file").GetString()!,
                    p.GetProperty("bytes").GetInt64(), p.GetProperty("sha256").GetString()!));
            return list;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return []; }
    }

    /// <summary>Only these names are taken from a zip, and only from its top level.</summary>
    private static readonly string[] Files = ["pack.dic", "pack.aff", "freq.txt", "LICENSE.txt", "pack.json"];

    private void Unpack(string code, byte[] zip)
    {
        Directory.CreateDirectory(root);
        string tmp = Path.Combine(root, $".{code}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (var e in archive.Entries)
                {
                    if (!Files.Contains(e.FullName, StringComparer.Ordinal)) continue;
                    if (e.Length > MaxPackBytes) throw new InvalidDataException($"Pack {code} is not usable.");
                    e.ExtractToFile(Path.Combine(tmp, e.FullName), overwrite: true);
                }
            }
            if (!File.Exists(Path.Combine(tmp, "pack.dic")) || !File.Exists(Path.Combine(tmp, "pack.aff")) || !File.Exists(Path.Combine(tmp, "freq.txt")))
                throw new InvalidDataException($"Pack {code} is incomplete.");
            string dir = DirFor(code);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.Move(tmp, dir);
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }
}
