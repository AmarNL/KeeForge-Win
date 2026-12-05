using System.Security.Cryptography;
using System.Text;

namespace KeeForgeX.Core;

public sealed record GeneratorOptions
{
    public bool Passphrase { get; init; }
    public int Length { get; init; } = 20;
    public bool Upper { get; init; } = true;
    public bool Lower { get; init; } = true;
    public bool Digits { get; init; } = true;
    public bool Symbols { get; init; } = true;
    public bool NoLookAlikes { get; init; } = true;
    public int Words { get; init; } = 6;
    public string Separator { get; init; } = "-";
}

/// <summary>Passwords and passphrases with KeeForge's character sets, word list and strength levels.</summary>
public static class Passwords
{
    private static readonly Lazy<string[]> Words = new(() =>
    {
        using var r = new StreamReader(typeof(Passwords).Assembly.GetManifestResourceStream("words")!);
        // Hyphenated words would blur where one word ends.
        return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[^1].Trim()).Where(w => w.Length > 0 && w.All(char.IsAsciiLetterLower)).ToArray();
    });

    public static string Generate(GeneratorOptions o)
    {
        if (o.Passphrase)
            return string.Join(o.Separator, Enumerable.Range(0, Math.Clamp(o.Words, 4, 12)).Select(_ => Words.Value[RandomNumberGenerator.GetInt32(Words.Value.Length)]));
        var sets = new List<string>();
        if (o.Upper) sets.Add("ABCDEFGHIJKLMNOPQRSTUVWXYZ");
        if (o.Lower || !(o.Upper || o.Digits || o.Symbols)) sets.Add("abcdefghijklmnopqrstuvwxyz");
        if (o.Digits) sets.Add("0123456789");
        if (o.Symbols) sets.Add("!@#$%^&*()-_=+[]{};:,.<>?/\\~|`'\"");
        if (o.NoLookAlikes) sets = sets.Select(s => string.Concat(s.Except("Il1O0|`'\""))).ToList();
        while (true)
        {
            var s = RandomNumberGenerator.GetString(string.Concat(sets), Math.Clamp(o.Length, 8, 128));
            if (sets.All(set => s.Any(set.Contains))) return s;
        }
    }

    /// <summary>1 very weak to 4 very good, with the estimated bits.</summary>
    public static (int Level, string Name, int Bits) Strength(string password)
    {
        var pool = (password.Any(char.IsLower) ? 26 : 0) + (password.Any(char.IsUpper) ? 26 : 0) + (password.Any(char.IsNumber) ? 10 : 0)
            + (password.Any(char.IsWhiteSpace) ? 1 : 0) + (password.Any(c => c < 128 && !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)) ? 33 : 0) + (password.Any(c => c > 127) ? 128 : 0);
        var bits = pool == 0 ? 0 : Math.Max(0, password.Length * Math.Log2(pool) - 1.5 * (password.Length - password.Distinct().Count()));
        bits = Math.Min(bits, PassphraseBits(password));
        var level = bits <= 40 ? 1 : bits < 75 ? 2 : bits < 100 ? 3 : 4;
        return (level, level switch { 1 => "Very weak", 2 => "Weak", 3 => "Good", _ => "Very good" }, (int)Math.Round(bits));
    }

    /// <summary>Listed words joined by one separator are only as strong as the number of words.</summary>
    private static double PassphraseBits(string password)
    {
        if (password.Length == 0 || !char.IsAsciiLetterLower(password[0]) || !char.IsAsciiLetterLower(password[^1])) return double.MaxValue;
        var words = new string(password.Select(c => char.IsAsciiLetterLower(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var gaps = password.Split(words, StringSplitOptions.RemoveEmptyEntries).Distinct().Count();
        return gaps <= 1 && words.All(Words.Value.Contains) ? words.Length * Math.Log2(Words.Value.Length) : double.MaxValue;
    }

    /// <summary>A new KeePass 2.0 key file.</summary>
    public static byte[] NewKeyFile()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        return Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="utf-8"?>
            <KeyFile>
              <Meta><Version>2.0</Version></Meta>
              <Key><Data Hash="{Convert.ToHexString(SHA256.HashData(key), 0, 4)}">{Convert.ToHexString(key)}</Data></Key>
            </KeyFile>
            """);
    }
}
