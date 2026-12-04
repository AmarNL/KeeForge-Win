using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace KeeForgeX.Core;

/// <summary>The KDBX container: headers, key derivation, authentication and encryption around the database XML.</summary>
public sealed class KdbxFile
{
    private const uint Sig1 = 0x9AA2D903, Sig2 = 0xB54BFB67;

    public ushort Major = 4, Minor;
    public Guid Cipher = KdbxCrypto.Aes256;
    public uint Compression = 1;
    public VariantMap Kdf = new();
    public uint InnerStreamId = 3;
    public byte[] InnerStreamKey = [];
    /// <summary>Attachment pool. Each item starts with its flags byte.</summary>
    public List<byte[]> Binaries = [];
    public byte[] Xml = [];
    private byte[] _masterSeed = [], _iv = [];
    private readonly List<(byte Id, byte[] Data)> _unknownOuter = [], _unknownInner = [];

    /// <summary>KDBX 3.1 opens for reading only.</summary>
    public bool ReadOnly => Major < 4;

    /// <param name="transform">Turns the header's KDF parameters into the transformed key.</param>
    public static KdbxFile Read(byte[] data, Func<VariantMap, byte[]> transform)
    {
        var f = new KdbxFile();
        var r = new ByteReader(data);
        if (data.Length < 12 || r.U32() != Sig1 || r.U32() != Sig2) throw new VaultException("This is not a KeePass (.kdbx) vault.");
        f.Minor = r.U16();
        f.Major = r.U16();
        try
        {
            if (f.Major == 4) f.Read4(data, r, transform);
            else if (f is { Major: 3, Minor: 1 }) f.Read3(r, transform);
            else throw new VaultException($"KeePass format {f.Major}.{f.Minor} is not supported.");
        }
        catch (Exception e) when (e is CryptographicException or InvalidDataException)
        {
            throw new VaultException("The vault file is damaged.", e);
        }
        return f;
    }

    private void Read4(byte[] data, ByteReader r, Func<VariantMap, byte[]> transform)
    {
        for (bool end = false; !end;)
        {
            var id = r.U8();
            var v = r.Bytes(r.Length());
            switch (id)
            {
                case 0: end = true; break;
                case 2: Cipher = KdbxCrypto.ToGuid(v); break;
                case 3: Compression = U32(v); break;
                case 4: _masterSeed = v; break;
                case 7: _iv = v; break;
                case 11: Kdf = VariantMap.Parse(v); break;
                default: _unknownOuter.Add((id, v)); break;
            }
        }
        var header = data.AsSpan(0, r.Position).ToArray();
        if (!Same(r.Bytes(32), SHA256.HashData(header))) throw new VaultException("The vault file is damaged (header checksum).");
        var headerMac = r.Bytes(32);
        var (master, hmac) = Keys(transform(Kdf));
        if (!Same(headerMac, HMACSHA256.HashData(BlockKey(ulong.MaxValue, hmac), header))) throw new WrongKeyException();

        using var cipherText = new MemoryStream();
        for (ulong i = 0; ; i++)
        {
            var mac = r.Bytes(32);
            var block = r.Bytes(r.Length());
            if (!Same(mac, BlockMac(i, block, hmac))) throw new VaultException("The vault file is damaged (block checksum).");
            if (block.Length == 0) break;
            cipherText.Write(block);
        }
        var payload = KdbxCrypto.Crypt(Cipher, false, cipherText.ToArray(), master, _iv);
        if (Compression > 1) throw new VaultException("This vault uses unsupported compression.");
        if (Compression == 1) payload = KdbxCrypto.Gunzip(payload);

        var inner = new ByteReader(payload);
        for (bool end = false; !end;)
        {
            var id = inner.U8();
            var v = inner.Bytes(inner.Length());
            switch (id)
            {
                case 0: end = true; break;
                case 1: InnerStreamId = U32(v); break;
                case 2: InnerStreamKey = v; break;
                case 3: Binaries.Add(v); break;
                default: _unknownInner.Add((id, v)); break;
            }
        }
        Xml = inner.Rest();
    }

    private void Read3(ByteReader r, Func<VariantMap, byte[]> transform)
    {
        byte[] seed = [], start = [];
        ulong rounds = 0;
        for (bool end = false; !end;)
        {
            var id = r.U8();
            var v = r.Bytes(r.U16());
            switch (id)
            {
                case 0: end = true; break;
                case 2: Cipher = KdbxCrypto.ToGuid(v); break;
                case 3: Compression = U32(v); break;
                case 4: _masterSeed = v; break;
                case 5: seed = v; break;
                case 6: rounds = v.Length == 8 ? BitConverter.ToUInt64(v) : 0; break;
                case 7: _iv = v; break;
                case 8: InnerStreamKey = v; break;
                case 9: start = v; break;
                case 10: InnerStreamId = U32(v); break;
            }
        }
        Kdf = new VariantMap().Set("$UUID", KdbxCrypto.AesKdf.ToByteArray(bigEndian: true)).Set("R", rounds).Set("S", seed);
        var (master, _) = Keys(transform(Kdf));
        byte[] plain;
        // A wrong key usually surfaces as bad padding here.
        try { plain = KdbxCrypto.Crypt(Cipher, false, r.Rest(), master, _iv); }
        catch (CryptographicException) { throw new WrongKeyException(); }
        if (start.Length != 32 || plain.Length < 32 || !Same(plain.AsSpan(0, 32).ToArray(), start)) throw new WrongKeyException();

        var blocks = new ByteReader(plain);
        blocks.Bytes(32);
        using var xml = new MemoryStream();
        for (uint i = 0; ; i++)
        {
            var index = blocks.U32();
            var hash = blocks.Bytes(32);
            var block = blocks.Bytes(blocks.Length());
            if (index != i || !Same(hash, block.Length == 0 ? new byte[32] : SHA256.HashData(block)))
                throw new VaultException("The vault file is damaged (block checksum).");
            if (block.Length == 0) break;
            xml.Write(block);
        }
        Xml = Compression == 1 ? KdbxCrypto.Gunzip(xml.ToArray()) : xml.ToArray();
    }

    /// <summary>Rotates every seed and key. Call before masking protected values with <see cref="InnerStreamKey"/>.</summary>
    public void PrepareToWrite()
    {
        if (ReadOnly) throw new VaultException("KDBX 3.1 vaults are read-only.");
        InnerStreamId = 3;
        InnerStreamKey = RandomNumberGenerator.GetBytes(64);
        _masterSeed = RandomNumberGenerator.GetBytes(32);
        _iv = RandomNumberGenerator.GetBytes(KdbxCrypto.IvLength(Cipher));
        Kdf.Set("S", RandomNumberGenerator.GetBytes(Kdf.Bytes("S") is { Length: > 0 } s ? s.Length : 32));
    }

    public byte[] Write(Func<VariantMap, byte[]> transform)
    {
        var header = new MemoryStream();
        var w = new BinaryWriter(header);
        w.Write(Sig1); w.Write(Sig2); w.Write(Minor); w.Write(Major);
        Field(w, 2, Cipher.ToByteArray(bigEndian: true));
        Field(w, 3, BitConverter.GetBytes(Compression));
        Field(w, 4, _masterSeed);
        Field(w, 7, _iv);
        Field(w, 11, Kdf.Serialize());
        foreach (var (id, v) in _unknownOuter) Field(w, id, v);
        Field(w, 0, [0x0D, 0x0A, 0x0D, 0x0A]);
        var headerBytes = header.ToArray();

        var inner = new MemoryStream();
        var iw = new BinaryWriter(inner);
        Field(iw, 1, BitConverter.GetBytes(InnerStreamId));
        Field(iw, 2, InnerStreamKey);
        foreach (var (id, v) in _unknownInner) Field(iw, id, v);
        foreach (var b in Binaries) Field(iw, 3, b);
        Field(iw, 0, []);
        iw.Write(Xml);
        if (inner.Length > KdbxCrypto.MaxPayload) throw new VaultException("The vault is too large to save.");

        var payload = inner.ToArray();
        if (Compression == 1) payload = KdbxCrypto.Gzip(payload);
        var (master, hmac) = Keys(transform(Kdf));
        var cipherText = KdbxCrypto.Crypt(Cipher, true, payload, master, _iv);

        var output = new MemoryStream();
        var ow = new BinaryWriter(output);
        ow.Write(headerBytes);
        ow.Write(SHA256.HashData(headerBytes));
        ow.Write(HMACSHA256.HashData(BlockKey(ulong.MaxValue, hmac), headerBytes));
        ulong index = 0;
        for (var pos = 0; ; index++)
        {
            var block = cipherText.AsSpan(pos, Math.Min(1 << 20, cipherText.Length - pos)).ToArray();
            ow.Write(BlockMac(index, block, hmac));
            ow.Write(block.Length);
            ow.Write(block);
            if (block.Length == 0) return output.ToArray();
            pos += block.Length;
        }
    }

    private static void Field(BinaryWriter w, byte id, byte[] v) { w.Write(id); w.Write(v.Length); w.Write(v); }
    private static uint U32(byte[] v) => v.Length == 4 ? BitConverter.ToUInt32(v) : throw new VaultException("The vault header is damaged.");
    private static bool Same(byte[] a, byte[] b) => CryptographicOperations.FixedTimeEquals(a, b);

    private (byte[] Master, byte[] Hmac) Keys(byte[] transformed) =>
        (SHA256.HashData((byte[])[.. _masterSeed, .. transformed]), SHA512.HashData((byte[])[.. _masterSeed, .. transformed, 1]));

    private static byte[] BlockKey(ulong index, byte[] hmac) => SHA512.HashData((byte[])[.. BitConverter.GetBytes(index), .. hmac]);
    private static byte[] BlockMac(ulong index, byte[] block, byte[] hmac) =>
        HMACSHA256.HashData(BlockKey(index, hmac), (byte[])[.. BitConverter.GetBytes(index), .. BitConverter.GetBytes(block.Length), .. block]);
}

/// <summary>KDBX 4's typed dictionary. Items keep their order and raw bytes, so unknown ones survive a save.</summary>
public sealed class VariantMap
{
    private readonly List<(string Key, byte Type, byte[] Value)> _items = [];
    private ushort _version = 0x0100;

    public static VariantMap Parse(byte[] data)
    {
        var map = new VariantMap();
        var r = new ByteReader(data);
        map._version = r.U16();
        if (map._version >> 8 != 1) throw new VaultException("The vault header is damaged or too new.");
        while (r.U8() is var type && type != 0)
            map._items.Add((Encoding.UTF8.GetString(r.Bytes(r.Length())), type, r.Bytes(r.Length())));
        return map;
    }

    public byte[] Serialize()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(_version);
        foreach (var (key, type, value) in _items)
        {
            var k = Encoding.UTF8.GetBytes(key);
            w.Write(type);
            w.Write(k.Length);
            w.Write(k);
            w.Write(value.Length);
            w.Write(value);
        }
        w.Write((byte)0);
        return ms.ToArray();
    }

    public byte[]? Bytes(string key) => _items.FirstOrDefault(i => i.Key == key && i.Type == 0x42).Value;

    public ulong? UInt(string key)
    {
        var (_, type, v) = _items.FirstOrDefault(i => i.Key == key);
        return type switch
        {
            0x04 when v.Length == 4 => BinaryPrimitives.ReadUInt32LittleEndian(v),
            0x05 when v.Length == 8 => BinaryPrimitives.ReadUInt64LittleEndian(v),
            _ => null,
        };
    }

    public VariantMap Set(string key, byte[] v) => Put(key, 0x42, v);
    public VariantMap Set(string key, uint v) => Put(key, 0x04, BitConverter.GetBytes(v));
    public VariantMap Set(string key, ulong v) => Put(key, 0x05, BitConverter.GetBytes(v));

    private VariantMap Put(string key, byte type, byte[] value)
    {
        var i = _items.FindIndex(x => x.Key == key);
        if (i >= 0) _items[i] = (key, type, value);
        else _items.Add((key, type, value));
        return this;
    }
}

/// <summary>Bounds-checked little-endian reader: any overrun is a damaged file.</summary>
internal sealed class ByteReader(byte[] data)
{
    public int Position { get; private set; }
    public bool More => Position < data.Length;

    public byte[] Bytes(int n)
    {
        if (n < 0 || n > data.Length - Position) throw new VaultException("The vault file is damaged or incomplete.");
        var slice = data.AsSpan(Position, n).ToArray();
        Position += n;
        return slice;
    }

    public byte U8() => Bytes(1)[0];
    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
    public int Length() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
    public byte[] Rest() => Bytes(data.Length - Position);
}
