using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace KeeForgeWin.Core;

/// <summary>One-time codes (RFC 6238), read from any of the formats KeePass apps store them in.</summary>
public sealed record Totp(byte[] Secret, int Period = 30, int Digits = 6, string Algorithm = "SHA1")
{
    /// <summary>Fields that hold the secret or its settings, hidden from the list of ordinary fields.</summary>
    public static bool IsTotpField(string name) =>
        name.Equals("otp", StringComparison.OrdinalIgnoreCase) || name.StartsWith("TimeOtp-") || name is "TOTP Seed" or "TOTP Settings";

    public static Totp? From(VaultEntry e)
    {
        foreach (var name in new[] { "otp", "OTP", "Otp" })
            if (Parse(e[name]) is { } t) return t;
        byte[]? secret = null;
        try
        {
            if (e["TimeOtp-Secret"] is { Length: > 0 } s) secret = Encoding.UTF8.GetBytes(s);
            else if (e["TimeOtp-Secret-Hex"] is { Length: > 0 } h) secret = Convert.FromHexString(h);
            else if (e["TimeOtp-Secret-Base32"] is { Length: > 0 } b) secret = Base32(b);
            else if (e["TimeOtp-Secret-Base64"] is { Length: > 0 } b64) secret = Convert.FromBase64String(b64);
        }
        catch (FormatException) { return null; }
        if (secret != null)
            return Make(secret, e["TimeOtp-Period"], e["TimeOtp-Length"], e["TimeOtp-Algorithm"].Replace("HMAC-", "").Replace("-", ""));
        var settings = e["TOTP Settings"].Split(';');
        // A "S" length means Steam codes, which use a different alphabet.
        return settings.ElementAtOrDefault(1) == "S" ? null : Make(Base32(e["TOTP Seed"]), settings[0], settings.ElementAtOrDefault(1), null);
    }

    /// <summary>An otpauth://totp URI or a KeeOTP query string (key=...&amp;step=...).</summary>
    public static Totp? Parse(string text)
    {
        text = text.Trim();
        var isUri = text.StartsWith("otpauth://totp", StringComparison.OrdinalIgnoreCase);
        if (!isUri && !text.Contains('=')) return null;
        var q = isUri ? text[(text.IndexOf('?') + 1)..] : text;
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in q.Split('&'))
            if (part.Split('=', 2) is [var k, var v]) args.TryAdd(k, Uri.UnescapeDataString(v));
        string? Get(string k) => args.GetValueOrDefault(k);
        if (isUri)
            return Get("encoder")?.ToLowerInvariant() == "steam" ? null : Make(Base32(Get("secret") ?? ""), Get("period"), Get("digits"), Get("algorithm"));
        if (Get("type") is { } type && !type.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;
        if (Get("encoding") is { } enc && !enc.Equals("base32", StringComparison.OrdinalIgnoreCase)) return null;
        return Make(Base32(Get("key") ?? ""), Get("step"), Get("size"), Get("otpHashMode"));
    }

    private static Totp? Make(byte[]? secret, string? period, string? digits, string? algorithm)
    {
        algorithm = string.IsNullOrEmpty(algorithm) ? "SHA1" : algorithm.ToUpperInvariant();
        if (secret is not { Length: > 0 } || algorithm is not ("SHA1" or "SHA256" or "SHA512")) return null;
        return new Totp(secret, int.TryParse(period, out var p) && p > 0 ? p : 30, int.TryParse(digits, out var d) && d is > 0 and < 10 ? d : 6, algorithm);
    }

    public string Code(DateTimeOffset at)
    {
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, at.ToUnixTimeSeconds() / Period);
        var mac = Algorithm switch
        {
            "SHA256" => HMACSHA256.HashData(Secret, counter),
            "SHA512" => HMACSHA512.HashData(Secret, counter),
            _ => HMACSHA1.HashData(Secret, counter),
        };
        var value = BinaryPrimitives.ReadUInt32BigEndian(mac.AsSpan(mac[^1] & 15)) & 0x7FFFFFFF;
        return (value % (uint)Math.Pow(10, Digits)).ToString().PadLeft(Digits, '0');
    }

    public int SecondsLeft(DateTimeOffset at) => Period - (int)(at.ToUnixTimeSeconds() % Period);

    public static byte[]? Base32(string input)
    {
        var output = new List<byte>();
        int acc = 0, bits = 0;
        foreach (var c in input.ToUpperInvariant())
        {
            if (char.IsWhiteSpace(c) || c is '=' or '-') continue;
            var v = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c);
            if (v < 0) return null;
            acc = (acc << 5) | v;
            if ((bits += 5) < 8) continue;
            bits -= 8;
            output.Add((byte)(acc >> bits));
            acc &= (1 << bits) - 1;
        }
        return output.ToArray();
    }
}

public static class PasswordGenerator
{
    private const string Lower = "abcdefghijkmnopqrstuvwxyz", Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "23456789", Symbols = "!@#$%^&*()-_=+[]{};:,.?";

    /// <summary>Look-alike characters (l, I, O, 0, 1) are left out. Each chosen set appears at least once.</summary>
    public static string Generate(int length = 20, bool symbols = true)
    {
        string[] sets = symbols ? [Lower, Upper, Digits, Symbols] : [Lower, Upper, Digits];
        while (true)
        {
            var s = RandomNumberGenerator.GetString(string.Concat(sets), length);
            if (sets.All(set => s.Any(set.Contains))) return s;
        }
    }
}
