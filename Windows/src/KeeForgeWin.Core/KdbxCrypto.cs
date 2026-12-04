using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Parameters;

namespace KeeForgeWin.Core;

/// <summary>A vault that cannot be opened or saved, with a message fit to show the user.</summary>
public class VaultException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Wrong password or key file (or, rarely, a tampered header).</summary>
public sealed class WrongKeyException() : VaultException("Wrong password or key file.");

public static class KdbxCrypto
{
    public static readonly Guid Aes256 = Uuid("31C1F2E6BF714350BE5805216AFC5AFF");
    public static readonly Guid ChaCha20 = Uuid("D6038A2B8B6F4CB5A524339A31DBB59A");
    public static readonly Guid Twofish = Uuid("AD68F29F576F4BB9A36AD47AF965346C");
    public static readonly Guid AesKdf = Uuid("C9D9F39A628A4460BF740D08C18A4FEA");
    public static readonly Guid Argon2d = Uuid("EF636DDF8C29444B91F7A9A403E30A0C");
    public static readonly Guid Argon2id = Uuid("9E298B1956DB4773B23DFC3EC6F0A1E6");

    public const int MaxPayload = 256 * 1024 * 1024;
    // The header is attacker-controlled, so its cost parameters are bounded before any work runs.
    private const ulong MaxArgon2Memory = 1UL << 32;
    private const ulong MaxArgon2Work = 64UL << 30;
    private const uint MaxArgon2Lanes = 256;
    private const ulong MaxAesRounds = 100_000_000;

    private static Guid Uuid(string hex) => new(Convert.FromHexString(hex), bigEndian: true);
    public static Guid ToGuid(byte[] b) => b.Length == 16 ? new Guid(b, bigEndian: true) : Guid.Empty;

    public static int IvLength(Guid cipher) => cipher == ChaCha20 ? 12 : 16;

    public static byte[] CompositeKey(string? password, byte[]? keyFile)
    {
        using var pre = new MemoryStream();
        // An empty password contributes nothing, as in KeePassXC and KeeForge.
        if (!string.IsNullOrEmpty(password)) pre.Write(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        if (keyFile != null) pre.Write(KeyFileKey(keyFile));
        return SHA256.HashData(pre.ToArray());
    }

    public static byte[] KeyFileKey(byte[] data)
    {
        if (data.Length == 0) throw new VaultException("The key file is empty.");
        if (data.Length == 32) return data;
        if (data.Length == 64 && data.All(b => char.IsAsciiHexDigit((char)b)))
            return Convert.FromHexString(Encoding.ASCII.GetString(data));
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(256, data.Length));
        if (head.Contains("<?xml") || head.Contains("<KeyFile"))
        {
            XElement? root = null;
            try { using var s = new MemoryStream(data); root = XDocument.Load(s).Root; }
            catch (System.Xml.XmlException) { }
            var el = root?.Element("Key")?.Element("Data");
            if (el != null) return XmlKey(root!.Element("Meta")?.Element("Version")?.Value.Trim() ?? "", el);
        }
        return SHA256.HashData(data);
    }

    private static byte[] XmlKey(string version, XElement el)
    {
        byte[] key;
        try
        {
            key = version.Split('.')[0] switch
            {
                "" or "1" => Convert.FromBase64String(el.Value.Trim()),
                "2" => Convert.FromHexString(string.Concat(el.Value.Where(c => !char.IsWhiteSpace(c)))),
                _ => throw new VaultException("This key file version is not supported."),
            };
            if (el.Attribute("Hash") is { } h && version.StartsWith('2'))
            {
                var want = Convert.FromHexString(h.Value);
                if (!SHA256.HashData(key).AsSpan(0, Math.Min(32, want.Length)).SequenceEqual(want))
                    throw new VaultException("The key file is damaged (its checksum does not match).");
            }
        }
        catch (FormatException e) { throw new VaultException("The key file is damaged.", e); }
        if (key.Length != 32) throw new VaultException("The key file is damaged.");
        return key;
    }

    // --- Key derivation ---

    public static byte[] Derive(byte[] composite, VariantMap kdf)
    {
        var id = ToGuid(kdf.Bytes("$UUID") ?? []);
        var salt = kdf.Bytes("S") ?? throw new VaultException("The vault header is damaged (no key salt).");
        if (id == AesKdf) return DeriveAes(composite, salt, kdf.UInt("R") ?? 0);
        if (id != Argon2d && id != Argon2id) throw new VaultException("This vault uses an unsupported key derivation function.");

        ulong iterations = kdf.UInt("I") ?? 3, memory = kdf.UInt("M") ?? 64 << 20;
        uint lanes = (uint)(kdf.UInt("P") ?? 1), version = (uint)(kdf.UInt("V") ?? 0x13);
        if (iterations < 1 || lanes < 1 || memory < 8192 || memory / 1024 < 8UL * lanes || version is not (0x10 or 0x13))
            throw new VaultException("The vault header has invalid Argon2 settings.");
        if (memory > MaxArgon2Memory || lanes > MaxArgon2Lanes || iterations > MaxArgon2Work / memory)
            throw new VaultException("This vault's Argon2 settings need more memory or time than KeeForge-Win allows.");

        var p = new Argon2Parameters.Builder(id == Argon2d ? Argon2Parameters.Argon2d : Argon2Parameters.Argon2id)
            .WithVersion((int)version).WithIterations((int)iterations).WithMemoryAsKB((int)(memory / 1024))
            .WithParallelism((int)lanes).WithSalt(salt);
        if (kdf.Bytes("K") is { } secret) p.WithSecret(secret);
        if (kdf.Bytes("A") is { } extra) p.WithAdditional(extra);
        var gen = new Argon2BytesGenerator();
        gen.Init(p.Build());
        var output = new byte[32];
        gen.GenerateBytes(composite, output);
        return output;
    }

    private static byte[] DeriveAes(byte[] composite, byte[] seed, ulong rounds)
    {
        if (seed.Length != 32 || rounds is < 1 or > MaxAesRounds)
            throw new VaultException("The vault header has invalid AES-KDF settings.");
        var result = new byte[32];
        // CBC over zero blocks is ECB iterated on the IV, so whole chunks run in one native call.
        Parallel.For(0, 2, half =>
        {
            using var aes = Aes.Create();
            aes.Key = seed;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None;
            aes.IV = composite.AsSpan(half * 16, 16).ToArray();
            using var enc = aes.CreateEncryptor();
            var zeros = new byte[1 << 16];
            var output = new byte[1 << 16];
            for (var left = rounds; left > 0;)
            {
                var blocks = (int)Math.Min(left, 1 << 12);
                enc.TransformBlock(zeros, 0, blocks * 16, output, 0);
                left -= (ulong)blocks;
                if (left == 0) Buffer.BlockCopy(output, (blocks - 1) * 16, result, half * 16, 16);
            }
        });
        return SHA256.HashData(result);
    }

    // --- Payload ciphers ---

    public static byte[] Crypt(Guid cipher, bool encrypt, byte[] data, byte[] key, byte[] iv)
    {
        if (cipher == Aes256)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            return encrypt ? aes.EncryptCbc(data, iv) : aes.DecryptCbc(data, iv);
        }
        if (cipher == ChaCha20)
        {
            var engine = new ChaCha7539Engine();
            engine.Init(encrypt, new ParametersWithIV(new KeyParameter(key), iv));
            var output = new byte[data.Length];
            engine.ProcessBytes(data, 0, data.Length, output, 0);
            return output;
        }
        if (cipher == Twofish)
        {
            var c = new PaddedBufferedBlockCipher(new CbcBlockCipher(new TwofishEngine()), new Pkcs7Padding());
            c.Init(encrypt, new ParametersWithIV(new KeyParameter(key), iv));
            try { return c.DoFinal(data); }
            catch (Org.BouncyCastle.Crypto.CryptoException e) { throw new CryptographicException("Bad padding", e); }
        }
        throw new VaultException("This vault uses an unsupported encryption cipher.");
    }

    public static byte[] Gunzip(byte[] data)
    {
        using var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = gz.Read(buffer)) > 0;)
        {
            if (output.Length + n > MaxPayload) throw new VaultException("The vault is too large to open.");
            output.Write(buffer, 0, n);
        }
        return output.ToArray();
    }

    public static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gz = new GZipStream(output, CompressionLevel.Optimal)) gz.Write(data);
        return output.ToArray();
    }
}

/// <summary>The keystream masking protected XML values: one stream across the whole document, in order.</summary>
public sealed class InnerStream
{
    private readonly Org.BouncyCastle.Crypto.IStreamCipher? _cipher;

    public InnerStream(uint id, byte[] key)
    {
        switch (id)
        {
            case 0: break;
            case 2:
                _cipher = new Salsa20Engine();
                _cipher.Init(true, new ParametersWithIV(new KeyParameter(SHA256.HashData(key)), Convert.FromHexString("E830094B97205D2A")));
                break;
            case 3:
                var h = SHA512.HashData(key);
                _cipher = new ChaCha7539Engine();
                _cipher.Init(true, new ParametersWithIV(new KeyParameter(h, 0, 32), h, 32, 12));
                break;
            default: throw new VaultException("This vault protects its fields with an unsupported cipher.");
        }
    }

    public byte[] Apply(byte[] data)
    {
        if (_cipher == null || data.Length == 0) return data;
        var output = new byte[data.Length];
        _cipher.ProcessBytes(data, 0, data.Length, output, 0);
        return output;
    }
}
