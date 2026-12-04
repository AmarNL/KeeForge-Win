using System.Buffers.Binary;
using System.Text;

namespace KeeForgeWin.Core;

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
