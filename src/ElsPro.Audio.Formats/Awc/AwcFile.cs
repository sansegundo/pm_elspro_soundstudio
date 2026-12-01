using System.Buffers.Binary;

namespace ElsPro.Audio.Formats.Awc;

/// <summary>
/// Audio Wave Container ("ADAT"), the non-streamed variant used for addon sounds.
///
/// Layout (all little endian), as understood from the reference files:
/// <code>
/// 0x00  char[4]  magic "ADAT"
/// 0x04  u16      version (1)
/// 0x06  u16      flags   (bit 0: per-stream chunk start indices follow the header;
///                         bit 1: multi-channel/streamed; bit 2: encrypted; high byte usually 0xFF)
/// 0x08  u32      stream count
/// 0x0C  u32      offset of the first byte after all tables ("header size")
/// 0x10  u16[n]   index of the first chunk entry of each stream (only if flags bit 0)
///       u32[n]   stream info: bits 0..28 wave id (lower 29 bits of joaat(name)), bits 29..31 chunk count
///       u64[..]  chunk info: bits 0..27 offset, bits 28..55 size, bits 56..63 tag
/// </code>
/// Our writer lays the chunk payloads out like the reference files: first all format chunks,
/// then all other non-data chunks (e.g. peak), each group in stream order and tightly packed,
/// then all data chunks, each aligned to 16 bytes and zero padded in between.
/// </summary>
public sealed class AwcFile
{
    public const uint Magic = 0x54414441; // "ADAT"
    public const int DataAlignment = 16;

    public ushort Version { get; set; } = 1;
    public ushort Flags { get; set; } = 0xFF01;
    public List<AwcStream> Streams { get; } = new();

    public bool HasChunkIndices => (Flags & 0x0001) != 0;

    public AwcStream? FindStream(uint waveId) => Streams.FirstOrDefault(s => s.Id == (waveId & 0x1FFFFFFF));
    public AwcStream? FindStream(string waveName) => FindStream(Joaat.WaveId(waveName));

    public static AwcFile Read(string path) => Read(File.ReadAllBytes(path));

    public static AwcFile Read(ReadOnlySpan<byte> b)
    {
        if (b.Length < 16) throw new InvalidDataException("AWC: Datei zu kurz.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(b) != Magic)
            throw new InvalidDataException("AWC: Magic 'ADAT' fehlt (evtl. verschlüsselt oder Big Endian).");

        var awc = new AwcFile
        {
            Version = BinaryPrimitives.ReadUInt16LittleEndian(b[4..]),
            Flags = BinaryPrimitives.ReadUInt16LittleEndian(b[6..]),
        };
        if ((awc.Flags & 0x0004) != 0) throw new NotSupportedException("AWC: verschlüsselte Container werden nicht unterstützt.");
        if ((awc.Flags & 0x0002) != 0) throw new NotSupportedException("AWC: Stream-/Mehrkanal-Container werden nicht unterstützt.");

        int count = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b[8..]));
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(b[12..]);
        int p = 16;
        var startIndices = new int[count];
        if (awc.HasChunkIndices)
        {
            for (int i = 0; i < count; i++) { startIndices[i] = BinaryPrimitives.ReadUInt16LittleEndian(b[p..]); p += 2; }
        }

        var infos = new uint[count];
        for (int i = 0; i < count; i++) { infos[i] = BinaryPrimitives.ReadUInt32LittleEndian(b[p..]); p += 4; }

        int chunkBase = p;
        int running = 0;
        for (int i = 0; i < count; i++)
        {
            var s = new AwcStream { Id = infos[i] & 0x1FFFFFFF };
            int n = (int)(infos[i] >> 29);
            int first = awc.HasChunkIndices ? startIndices[i] : running;
            if (awc.HasChunkIndices && first != running)
                throw new InvalidDataException($"AWC: Chunk-Index von Stream {i} ist {first}, erwartet {running}.");
            for (int c = 0; c < n; c++)
            {
                ulong v = BinaryPrimitives.ReadUInt64LittleEndian(b[(chunkBase + 8 * (first + c))..]);
                int off = (int)(v & 0x0FFFFFFF);
                int size = (int)((v >> 28) & 0x0FFFFFFF);
                byte tag = (byte)(v >> 56);
                if (off + size > b.Length) throw new InvalidDataException($"AWC: Chunk 0x{tag:X2} liegt außerhalb der Datei.");
                s.Chunks.Add(new AwcChunk(tag, b.Slice(off, size).ToArray()));
            }
            running += n;
            awc.Streams.Add(s);
        }
        p = chunkBase + 8 * running;
        if (headerSize != p) throw new InvalidDataException($"AWC: Header-Größe {headerSize}, erwartet {p}.");
        return awc;
    }

    public byte[] Write()
    {
        var streams = Streams.OrderBy(s => s.Id).ToList();
        int count = streams.Count;
        int totalChunks = streams.Sum(s => s.Chunks.Count);
        foreach (var s in streams)
        {
            if (s.Chunks.Count > 7) throw new InvalidOperationException("AWC: höchstens 7 Chunks pro Stream.");
            if (s.Id > 0x1FFFFFFF) throw new InvalidOperationException("AWC: Wave-ID hat mehr als 29 Bit.");
        }

        int headerSize = 16 + (HasChunkIndices ? 2 * count : 0) + 4 * count + 8 * totalChunks;

        // Layout: format chunks, other non-data chunks, then 16-byte aligned data chunks.
        var ordered = streams.Select(s => s.Chunks.OrderBy(c => c.Tag).ToList()).ToList();
        var offsets = new Dictionary<AwcChunk, int>(ReferenceEqualityComparer.Instance);
        int pos = headerSize;
        foreach (int pass in new[] { 0, 1, 2 })
        {
            foreach (var list in ordered)
            {
                foreach (var c in list)
                {
                    int cls = c.Tag == AwcChunkTag.Format ? 0 : c.Tag == AwcChunkTag.Data ? 2 : 1;
                    if (cls != pass) continue;
                    if (cls == 2) pos = Align(pos, DataAlignment);
                    offsets[c] = pos;
                    pos += c.Data.Length;
                }
            }
        }

        var buf = new byte[pos];
        var o = buf.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(o, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(o[4..], Version);
        BinaryPrimitives.WriteUInt16LittleEndian(o[6..], Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(o[8..], (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(o[12..], (uint)headerSize);
        int p = 16;
        if (HasChunkIndices)
        {
            int idx = 0;
            foreach (var list in ordered) { BinaryPrimitives.WriteUInt16LittleEndian(o[p..], checked((ushort)idx)); p += 2; idx += list.Count; }
        }
        for (int i = 0; i < count; i++)
        {
            uint info = streams[i].Id | ((uint)ordered[i].Count << 29);
            BinaryPrimitives.WriteUInt32LittleEndian(o[p..], info); p += 4;
        }
        foreach (var list in ordered)
        {
            foreach (var c in list)
            {
                int off = offsets[c];
                if (off > 0x0FFFFFFF || c.Data.Length > 0x0FFFFFFF) throw new InvalidOperationException("AWC: Container größer als 256 MiB.");
                ulong v = (uint)off | ((ulong)(uint)c.Data.Length << 28) | ((ulong)c.Tag << 56);
                BinaryPrimitives.WriteUInt64LittleEndian(o[p..], v); p += 8;
                c.Data.CopyTo(o[off..]);
            }
        }
        return buf;
    }

    public void Write(string path) => File.WriteAllBytes(path, Write());

    /// <summary>Size the written file will have, without writing it.</summary>
    public int ComputeSize() => Write().Length;

    private static int Align(int v, int a) => (v + a - 1) / a * a;
}

public sealed class AwcStream
{
    public uint Id { get; set; }
    public List<AwcChunk> Chunks { get; } = new();

    public AwcChunk? Find(byte tag) => Chunks.FirstOrDefault(c => c.Tag == tag);

    public AwcFormat? Format => Find(AwcChunkTag.Format) is { } c ? AwcFormat.Parse(c.Data) : null;

    /// <summary>16-bit PCM samples of the data chunk (only valid for codec PCM).</summary>
    public short[] GetPcmSamples()
    {
        var d = Find(AwcChunkTag.Data) ?? throw new InvalidOperationException("AWC-Stream ohne Daten-Chunk.");
        var s = new short[d.Data.Length / 2];
        for (int i = 0; i < s.Length; i++) s[i] = BinaryPrimitives.ReadInt16LittleEndian(d.Data.AsSpan(2 * i));
        return s;
    }

    /// <summary>
    /// Creates a PCM stream laid out like the reference files: data, format (24 bytes) and,
    /// if there is more than one peak block, a peak chunk.
    /// </summary>
    public static AwcStream CreatePcm(string waveName, short[] samples, int sampleRate, short headroom, bool loop, ushort[]? peaks = null)
        => CreatePcm(Joaat.WaveId(waveName), samples, sampleRate, headroom, loop, peaks);

    public static AwcStream CreatePcm(uint waveId, short[] samples, int sampleRate, short headroom, bool loop, ushort[]? peaks = null)
    {
        if (sampleRate is <= 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        peaks ??= AwcPeaks.Compute(samples);
        if (peaks.Length == 0) throw new ArgumentException("Mindestens ein Peak-Wert nötig.", nameof(peaks));
        var data = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2 * i), samples[i]);

        var fmt = new AwcFormat
        {
            Samples = (uint)samples.Length,
            LoopPoint = loop ? 0 : -1,
            SampleRate = (ushort)sampleRate,
            Headroom = headroom,
            Codec = AwcCodec.Pcm,
            Peak = peaks[0],
            HasPeak = true,
        };

        var s = new AwcStream { Id = waveId & 0x1FFFFFFF };
        if (peaks.Length > 1)
        {
            var pk = new byte[(peaks.Length - 1) * 2];
            for (int i = 1; i < peaks.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(pk.AsSpan(2 * (i - 1)), peaks[i]);
            s.Chunks.Add(new AwcChunk(AwcChunkTag.Peak, pk));
        }
        s.Chunks.Add(new AwcChunk(AwcChunkTag.Data, data));
        s.Chunks.Add(new AwcChunk(AwcChunkTag.Format, fmt.ToBytes()));
        return s;
    }
}

public sealed class AwcChunk
{
    public AwcChunk(byte tag, byte[] data) { Tag = tag; Data = data; }
    public byte Tag { get; set; }
    public byte[] Data { get; set; }
    public override string ToString() => $"0x{Tag:X2} ({Data.Length} B)";
}

/// <summary>Chunk tags are the lowest byte of joaat(chunk name).</summary>
public static class AwcChunkTag
{
    public const byte Data = 0x55;      // joaat("data")
    public const byte Format = 0xFA;    // joaat("format")
    public const byte Peak = 0x36;      // joaat("peak")
    public const byte Markers = 0xBD;   // joaat("markers")
    public const byte SeekTable = 0xA3; // joaat("seektable")
    public const byte StreamFormat = 0x48;
}

public static class AwcCodec
{
    public const byte Pcm = 0;
    public const byte Adpcm = 4;
}

/// <summary>
/// Format chunk of a non-streamed wave (20 bytes, or 24 bytes with peak value):
/// <code>
/// u32 samples, i32 loop point (-1 = no loop, 0 = loop from start), u16 sample rate,
/// i16 headroom (1/100 dB), u16 loop begin, u16 loop end, u16 play end, u8 play begin, u8 codec,
/// [u16 peak of block 0, u16 reserved]
/// </code>
/// </summary>
public sealed class AwcFormat
{
    public uint Samples { get; set; }
    public int LoopPoint { get; set; } = -1;
    public ushort SampleRate { get; set; }
    public short Headroom { get; set; }
    public ushort LoopBegin { get; set; }
    public ushort LoopEnd { get; set; }
    public ushort PlayEnd { get; set; }
    public byte PlayBegin { get; set; }
    public byte Codec { get; set; }
    public bool HasPeak { get; set; }
    public ushort Peak { get; set; }
    public ushort Reserved { get; set; }

    public bool Loops => LoopPoint >= 0;

    public static AwcFormat Parse(ReadOnlySpan<byte> d)
    {
        if (d.Length != 20 && d.Length != 24) throw new InvalidDataException($"AWC: Format-Chunk mit {d.Length} Bytes nicht unterstützt.");
        var f = new AwcFormat
        {
            Samples = BinaryPrimitives.ReadUInt32LittleEndian(d),
            LoopPoint = BinaryPrimitives.ReadInt32LittleEndian(d[4..]),
            SampleRate = BinaryPrimitives.ReadUInt16LittleEndian(d[8..]),
            Headroom = BinaryPrimitives.ReadInt16LittleEndian(d[10..]),
            LoopBegin = BinaryPrimitives.ReadUInt16LittleEndian(d[12..]),
            LoopEnd = BinaryPrimitives.ReadUInt16LittleEndian(d[14..]),
            PlayEnd = BinaryPrimitives.ReadUInt16LittleEndian(d[16..]),
            PlayBegin = d[18],
            Codec = d[19],
        };
        if (d.Length == 24)
        {
            f.HasPeak = true;
            f.Peak = BinaryPrimitives.ReadUInt16LittleEndian(d[20..]);
            f.Reserved = BinaryPrimitives.ReadUInt16LittleEndian(d[22..]);
        }
        return f;
    }

    public byte[] ToBytes()
    {
        var d = new byte[HasPeak ? 24 : 20];
        var s = d.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(s, Samples);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], LoopPoint);
        BinaryPrimitives.WriteUInt16LittleEndian(s[8..], SampleRate);
        BinaryPrimitives.WriteInt16LittleEndian(s[10..], Headroom);
        BinaryPrimitives.WriteUInt16LittleEndian(s[12..], LoopBegin);
        BinaryPrimitives.WriteUInt16LittleEndian(s[14..], LoopEnd);
        BinaryPrimitives.WriteUInt16LittleEndian(s[16..], PlayEnd);
        s[18] = PlayBegin;
        s[19] = Codec;
        if (HasPeak)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(s[20..], Peak);
            BinaryPrimitives.WriteUInt16LittleEndian(s[22..], Reserved);
        }
        return d;
    }
}

/// <summary>
/// Peak levels per block of 4096 samples: twice the largest absolute sample value, clamped to 65535.
/// The number of blocks is derived from the reference files (see <see cref="BlockCount"/>).
/// </summary>
public static class AwcPeaks
{
    public const int BlockSize = 4096;

    public static int BlockCount(int samples) => Math.Max(1, samples / BlockSize);

    public static ushort[] Compute(ReadOnlySpan<short> samples)
    {
        int n = BlockCount(samples.Length);
        var r = new ushort[n];
        for (int i = 0; i < n; i++)
        {
            int start = i * BlockSize;
            int end = Math.Min(samples.Length, start + BlockSize);
            int max = 0;
            for (int k = start; k < end; k++)
            {
                int v = Math.Abs((int)samples[k]);
                if (v > max) max = v;
            }
            r[i] = (ushort)Math.Min(65535, max * 2);
        }
        return r;
    }
}
