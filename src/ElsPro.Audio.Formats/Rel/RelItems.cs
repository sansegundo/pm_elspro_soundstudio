using System.Buffers.Binary;

namespace ElsPro.Audio.Formats.Rel;

/// <summary>Type byte of an item in a dat54 file (only the ones we need by name).</summary>
public static class RelItemType
{
    public const byte SimpleSound = 0x0C;
    public const byte DirectionalSound = 0x14;
    public const byte SoundSet = 0x20;
}

public abstract class RelItem
{
    public uint NameHash { get; set; }
    public abstract byte Type { get; }

    /// <summary>Complete item bytes, starting with the type byte.</summary>
    public abstract byte[] ToBytes();

    /// <summary>Offsets (relative to the item start) of fields holding hashes of other items.</summary>
    public abstract IEnumerable<int> GetHashRefOffsets();

    /// <summary>Offsets (relative to the item start) of fields holding wave container hashes.</summary>
    public abstract IEnumerable<int> GetPackRefOffsets();

    /// <summary>
    /// Parses an item. Known types become typed objects, but only if they re-serialise exactly to the
    /// same bytes with the same reference offsets; everything else is kept as <see cref="RelRawItem"/>.
    /// </summary>
    public static RelItem Parse(uint nameHash, byte[] raw, IReadOnlyList<int> hashRefs, IReadOnlyList<int> packRefs)
    {
        RelItem? typed = null;
        try
        {
            typed = raw[0] switch
            {
                RelItemType.SoundSet => SoundSet.ParseBody(raw),
                RelItemType.SimpleSound => SimpleSound.ParseBody(raw),
                RelItemType.DirectionalSound => DirectionalSound.ParseBody(raw),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or NotSupportedException)
        {
            typed = null;
        }

        if (typed != null)
        {
            typed.NameHash = nameHash;
            if (typed.ToBytes().AsSpan().SequenceEqual(raw)
                && typed.GetHashRefOffsets().SequenceEqual(hashRefs)
                && typed.GetPackRefOffsets().SequenceEqual(packRefs))
                return typed;
        }
        return new RelRawItem(nameHash, raw, hashRefs, packRefs);
    }

    protected static uint U32(byte[] b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o));
}

/// <summary>Item of a type we do not interpret; passed through unchanged.</summary>
public sealed class RelRawItem : RelItem
{
    public RelRawItem(uint nameHash, byte[] raw, IEnumerable<int> hashRefs, IEnumerable<int> packRefs)
    {
        NameHash = nameHash;
        Raw = raw;
        HashRefs = hashRefs.ToList();
        PackRefs = packRefs.ToList();
    }

    public byte[] Raw { get; }
    public List<int> HashRefs { get; }
    public List<int> PackRefs { get; }
    public override byte Type => Raw[0];
    public override byte[] ToBytes() => Raw;
    public override IEnumerable<int> GetHashRefOffsets() => HashRefs;
    public override IEnumerable<int> GetPackRefOffsets() => PackRefs;
}

/// <summary>
/// SoundSet: maps script names (used by natives like PlaySoundFromEntity) to sounds.
/// <code>u8 type, u32 flags (0xAAAAAAAA), u32 count, (u32 script name hash, u32 sound hash)[count]</code>
/// </summary>
public sealed class SoundSet : RelItem
{
    public override byte Type => RelItemType.SoundSet;
    public uint Flags { get; set; } = 0xAAAAAAAA;
    public List<SoundSetEntry> Entries { get; } = new();

    internal static SoundSet ParseBody(byte[] b)
    {
        var s = new SoundSet { Flags = U32(b, 1) };
        int n = (int)U32(b, 5);
        if (9 + 8 * n != b.Length) throw new InvalidDataException("SoundSet: Länge passt nicht.");
        for (int i = 0; i < n; i++) s.Entries.Add(new SoundSetEntry(U32(b, 9 + 8 * i), U32(b, 13 + 8 * i)));
        return s;
    }

    public override byte[] ToBytes()
    {
        var b = new byte[9 + 8 * Entries.Count];
        b[0] = Type;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(1), Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(5), (uint)Entries.Count);
        for (int i = 0; i < Entries.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(9 + 8 * i), Entries[i].ScriptNameHash);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(13 + 8 * i), Entries[i].SoundHash);
        }
        return b;
    }

    public override IEnumerable<int> GetHashRefOffsets() => Enumerable.Range(0, Entries.Count).Select(i => 13 + 8 * i);
    public override IEnumerable<int> GetPackRefOffsets() => Enumerable.Empty<int>();
}

public readonly record struct SoundSetEntry(uint ScriptNameHash, uint SoundHash);

/// <summary>
/// Common header of all sounds: a u32 bit mask, followed by one value for every set bit, in bit order.
/// Only bits whose value size is confirmed by the reference files are supported; other masks make the
/// item fall back to <see cref="RelRawItem"/>.
/// </summary>
public sealed class SoundHeader
{
    // bit -> size in bytes, confirmed by the reference files
    private static readonly Dictionary<int, int> FieldSizes = new()
    {
        [2] = 2,  // volume, signed, 1/100 dB
        [4] = 2,  // (pitch, unused by us)
        [13] = 2, // (unused by us)
        [14] = 2, // (unused by us)
        [15] = 4, // category hash
        [21] = 2, // volume curve scale, 1/100 (distance scaling; assumption, see README)
        [27] = 2, // (unknown, 50 in reference)
    };

    public const int BitVolume = 2;
    public const int BitCategory = 15;
    public const int BitVolumeCurveScale = 21;

    public uint Flags { get; private set; }
    private readonly SortedDictionary<int, uint> _values = new();

    public bool Has(int bit) => (Flags & (1u << bit)) != 0;
    public uint Get(int bit) => _values.TryGetValue(bit, out var v) ? v : 0;

    public void Set(int bit, uint value)
    {
        if (!FieldSizes.ContainsKey(bit)) throw new NotSupportedException($"Header-Bit {bit} wird nicht unterstützt.");
        Flags |= 1u << bit;
        _values[bit] = value;
    }

    public int Size => 4 + _values.Keys.Sum(k => FieldSizes[k]);

    internal static SoundHeader Parse(byte[] b, ref int p)
    {
        var h = new SoundHeader { Flags = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p)) };
        p += 4;
        for (int bit = 0; bit < 32; bit++)
        {
            if ((h.Flags & (1u << bit)) == 0) continue;
            if (!FieldSizes.TryGetValue(bit, out int size)) throw new NotSupportedException($"Header-Bit {bit} unbekannt.");
            uint v = size switch
            {
                2 => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(p)),
                4 => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p)),
                _ => b[p],
            };
            h._values[bit] = v;
            p += size;
        }
        return h;
    }

    internal void Write(Span<byte> o)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(o, Flags);
        int p = 4;
        foreach (var (bit, v) in _values)
        {
            int size = FieldSizes[bit];
            if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(o[p..], (ushort)v);
            else if (size == 4) BinaryPrimitives.WriteUInt32LittleEndian(o[p..], v);
            else o[p] = (byte)v;
            p += size;
        }
    }
}

/// <summary>
/// SimpleSound: plays one wave from a wave container.
/// <code>u8 type, header, u32 container hash (joaat("dlc_x/bank")), u32 wave name hash, u8 wave slot</code>
/// </summary>
public sealed class SimpleSound : RelItem
{
    public override byte Type => RelItemType.SimpleSound;
    public SoundHeader Header { get; set; } = new();
    public uint ContainerHash { get; set; }
    public uint WaveHash { get; set; }
    public byte WaveSlot { get; set; }

    internal static SimpleSound ParseBody(byte[] b)
    {
        int p = 1;
        var s = new SimpleSound { Header = SoundHeader.Parse(b, ref p) };
        if (p + 9 != b.Length) throw new InvalidDataException("SimpleSound: Länge passt nicht.");
        s.ContainerHash = U32(b, p);
        s.WaveHash = U32(b, p + 4);
        s.WaveSlot = b[p + 8];
        return s;
    }

    public override byte[] ToBytes()
    {
        int hs = Header.Size;
        var b = new byte[1 + hs + 9];
        b[0] = Type;
        Header.Write(b.AsSpan(1));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(1 + hs), ContainerHash);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(5 + hs), WaveHash);
        b[9 + hs] = WaveSlot;
        return b;
    }

    public override IEnumerable<int> GetHashRefOffsets() => Enumerable.Empty<int>();
    public override IEnumerable<int> GetPackRefOffsets() { yield return 1 + Header.Size; }
}

/// <summary>
/// DirectionalSound: wraps a child sound with directional attenuation.
/// <code>u8 type, header, u32 child sound hash, f32 inner angle, f32 outer angle, f32 rear attenuation (dB),
/// f32 yaw angle, f32 pitch angle</code>
/// </summary>
public sealed class DirectionalSound : RelItem
{
    public override byte Type => RelItemType.DirectionalSound;
    public SoundHeader Header { get; set; } = new();
    public uint ChildSound { get; set; }
    public float InnerAngle { get; set; }
    public float OuterAngle { get; set; }
    public float RearAttenuation { get; set; }
    public float YawAngle { get; set; }
    public float PitchAngle { get; set; }

    internal static DirectionalSound ParseBody(byte[] b)
    {
        int p = 1;
        var s = new DirectionalSound { Header = SoundHeader.Parse(b, ref p) };
        if (p + 24 != b.Length) throw new InvalidDataException("DirectionalSound: Länge passt nicht.");
        s.ChildSound = U32(b, p);
        s.InnerAngle = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p + 4));
        s.OuterAngle = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p + 8));
        s.RearAttenuation = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p + 12));
        s.YawAngle = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p + 16));
        s.PitchAngle = BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(p + 20));
        return s;
    }

    public override byte[] ToBytes()
    {
        int hs = Header.Size;
        var b = new byte[1 + hs + 24];
        b[0] = Type;
        Header.Write(b.AsSpan(1));
        int p = 1 + hs;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(p), ChildSound);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p + 4), InnerAngle);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p + 8), OuterAngle);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p + 12), RearAttenuation);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p + 16), YawAngle);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(p + 20), PitchAngle);
        return b;
    }

    public override IEnumerable<int> GetHashRefOffsets() { yield return 1 + Header.Size; }
    public override IEnumerable<int> GetPackRefOffsets() => Enumerable.Empty<int>();
}
