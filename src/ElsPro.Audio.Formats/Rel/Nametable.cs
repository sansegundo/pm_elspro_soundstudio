using System.Text;

namespace ElsPro.Audio.Formats.Rel;

/// <summary>
/// <c>*.dat54.nametable</c>: the item names of the matching .rel file as NUL-terminated strings,
/// in the order of the .rel index. Only needed by tools (the game works with hashes).
/// </summary>
public sealed class Nametable
{
    public List<string> Names { get; } = new();

    /// <summary>False if the last name was not NUL-terminated in the source file.</summary>
    public bool TrailingNul { get; set; } = true;

    public static Nametable Read(string path) => Read(File.ReadAllBytes(path));

    public static Nametable Read(ReadOnlySpan<byte> b)
    {
        var nt = new Nametable();
        int p = 0;
        while (p < b.Length)
        {
            int end = b[p..].IndexOf((byte)0);
            if (end < 0)
            {
                nt.Names.Add(Encoding.Latin1.GetString(b[p..]));
                nt.TrailingNul = false;
                break;
            }
            nt.Names.Add(Encoding.Latin1.GetString(b.Slice(p, end)));
            p += end + 1;
        }
        return nt;
    }

    public byte[] Write()
    {
        using var ms = new MemoryStream();
        for (int i = 0; i < Names.Count; i++)
        {
            ms.Write(Encoding.Latin1.GetBytes(Names[i]));
            if (i < Names.Count - 1 || TrailingNul) ms.WriteByte(0);
        }
        return ms.ToArray();
    }

    public void Write(string path) => File.WriteAllBytes(path, Write());

    /// <summary>Builds the nametable for a .rel file from a name lookup (hash -> name).</summary>
    public static Nametable For(RelFile rel, IReadOnlyDictionary<uint, string> names)
    {
        var nt = new Nametable();
        foreach (var h in rel.IndexOrderHashes())
            if (names.TryGetValue(h, out var n)) nt.Names.Add(n);
        return nt;
    }
}
