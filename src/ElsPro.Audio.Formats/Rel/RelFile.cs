using System.Buffers.Binary;
using System.Text;

namespace ElsPro.Audio.Formats.Rel;

/// <summary>
/// Sound definition file (<c>*.dat54.rel</c>).
///
/// Layout (little endian), as understood from the reference file:
/// <code>
/// u32  file type (54 for sound data)
/// u32  length of the data block
///      data block: u32 version, then the items back to back (each starts with its type byte)
/// u32  length of the wave container name table (count + offsets + strings)
/// u32  count, u32[count] string offsets, NUL-terminated strings ("DLC_X\BANK")
/// u32  index count, then (u32 name hash, u32 offset in data block, u32 length) per item,
///      sorted by (lowest byte of the hash, hash)
/// u32  count, u32[count] file offsets of fields holding hashes of other sounds (patched at load time)
/// u32  count, u32[count] file offsets of fields holding wave container hashes
/// </code>
/// </summary>
public sealed class RelFile
{
    public const uint SoundDataType = 54;
    private const int DataStart = 8;

    public uint FileType { get; set; } = SoundDataType;
    public uint Version { get; set; } = 7126027;

    /// <summary>Wave container (bank) names, e.g. <c>DLC_SERVERSIDEAUDIO\OISS_SSA_VEHAUD_LSPD_NEW</c>.</summary>
    public List<string> WaveContainers { get; } = new();

    /// <summary>Items in data block order.</summary>
    public List<RelItem> Items { get; } = new();

    public RelItem? Find(uint nameHash) => Items.FirstOrDefault(i => i.NameHash == nameHash);
    public RelItem? Find(string name) => Find(Joaat.Hash(name));
    public T? Find<T>(string name) where T : RelItem => Find(name) as T;

    public static RelFile Read(string path) => Read(File.ReadAllBytes(path));

    public static RelFile Read(ReadOnlySpan<byte> b)
    {
        var rel = new RelFile { FileType = U32(b, 0) };
        int dataLen = checked((int)U32(b, 4));
        var data = b.Slice(DataStart, dataLen);
        rel.Version = U32(data, 0);

        int p = DataStart + dataLen;
        int ntLen = checked((int)U32(b, p)); p += 4;
        var nt = b.Slice(p, ntLen);
        int ntCount = (int)U32(nt, 0);
        int strBase = 4 + 4 * ntCount;
        for (int i = 0; i < ntCount; i++)
        {
            int off = strBase + (int)U32(nt, 4 + 4 * i);
            int end = nt[off..].IndexOf((byte)0);
            if (end < 0) throw new InvalidDataException("REL: Namenstabelle ohne Abschluss-NUL.");
            rel.WaveContainers.Add(Encoding.Latin1.GetString(nt.Slice(off, end)));
        }
        p += ntLen;

        int indexCount = (int)U32(b, p); p += 4;
        var entries = new List<(uint Hash, int Offset, int Length)>(indexCount);
        for (int i = 0; i < indexCount; i++, p += 12)
            entries.Add((U32(b, p), (int)U32(b, p + 4), (int)U32(b, p + 8)));

        var hashRefs = ReadOffsets(b, ref p);
        var packRefs = ReadOffsets(b, ref p);
        if (p != b.Length) throw new InvalidDataException($"REL: {b.Length - p} unerwartete Bytes am Dateiende.");

        int expected = 4;
        foreach (var e in entries.OrderBy(e => e.Offset))
        {
            if (e.Offset != expected) throw new InvalidDataException($"REL: Lücke oder Überlappung im Datenblock bei {e.Offset}.");
            expected = e.Offset + e.Length;
            var raw = data.Slice(e.Offset, e.Length).ToArray();
            int abs = DataStart + e.Offset;
            var hr = hashRefs.Where(o => o >= abs && o < abs + e.Length).Select(o => o - abs).ToList();
            var pr = packRefs.Where(o => o >= abs && o < abs + e.Length).Select(o => o - abs).ToList();
            rel.Items.Add(RelItem.Parse(e.Hash, raw, hr, pr));
        }
        if (expected != dataLen) throw new InvalidDataException("REL: Datenblock nicht vollständig durch Einträge abgedeckt.");
        return rel;
    }

    public byte[] Write()
    {
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);

        // data block
        var data = new MemoryStream();
        var dw = new BinaryWriter(data);
        dw.Write(Version);
        var placed = new List<(RelItem Item, int Offset, byte[] Bytes)>();
        var hashRefs = new List<int>();
        var packRefs = new List<int>();
        foreach (var item in Items)
        {
            var bytes = item.ToBytes();
            int off = (int)data.Position;
            dw.Write(bytes);
            placed.Add((item, off, bytes));
            hashRefs.AddRange(item.GetHashRefOffsets().Select(o => DataStart + off + o));
            packRefs.AddRange(item.GetPackRefOffsets().Select(o => DataStart + off + o));
        }

        w.Write(FileType);
        w.Write((uint)data.Length);
        w.Write(data.ToArray());

        // wave container name table
        var strings = new MemoryStream();
        var offsets = new List<int>();
        foreach (var name in WaveContainers)
        {
            offsets.Add((int)strings.Length);
            var nb = Encoding.Latin1.GetBytes(name);
            strings.Write(nb);
            strings.WriteByte(0);
        }
        w.Write((uint)(4 + 4 * offsets.Count + strings.Length));
        w.Write((uint)offsets.Count);
        foreach (var o in offsets) w.Write((uint)o);
        w.Write(strings.ToArray());

        // index
        w.Write((uint)placed.Count);
        foreach (var e in IndexOrder(placed.Select(x => (x.Item.NameHash, x.Offset, x.Bytes.Length))))
        {
            w.Write(e.Hash);
            w.Write((uint)e.Offset);
            w.Write((uint)e.Length);
        }

        hashRefs.Sort();
        packRefs.Sort();
        w.Write((uint)hashRefs.Count);
        foreach (var o in hashRefs) w.Write((uint)o);
        w.Write((uint)packRefs.Count);
        foreach (var o in packRefs) w.Write((uint)o);
        w.Flush();
        return ms.ToArray();
    }

    public void Write(string path) => File.WriteAllBytes(path, Write());

    /// <summary>Item names in index order (this is the order of the matching .nametable).</summary>
    public IEnumerable<uint> IndexOrderHashes() => IndexOrder(Items.Select((it, i) => (it.NameHash, i, 0))).Select(e => e.Hash);

    private static IEnumerable<(uint Hash, int Offset, int Length)> IndexOrder(IEnumerable<(uint Hash, int Offset, int Length)> e)
        => e.OrderBy(x => x.Hash & 0xFF).ThenBy(x => x.Hash).ThenBy(x => x.Offset);

    private static List<int> ReadOffsets(ReadOnlySpan<byte> b, ref int p)
    {
        int n = (int)U32(b, p); p += 4;
        var r = new List<int>(n);
        for (int i = 0; i < n; i++, p += 4) r.Add((int)U32(b, p));
        return r;
    }

    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
}
