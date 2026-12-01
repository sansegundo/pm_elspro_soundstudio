using ElsPro.Audio.Formats.Awc;
using Xunit.Abstractions;

namespace ElsPro.Audio.Formats.Tests;

public class AwcTests
{
    private readonly ITestOutputHelper _out;
    public AwcTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Joaat_KnownValues()
    {
        // joaat of the chunk names equals the chunk tags in their lowest byte
        Assert.Equal(AwcChunkTag.Data, (byte)Joaat.Hash("data"));
        Assert.Equal(AwcChunkTag.Format, (byte)Joaat.Hash("format"));
        Assert.Equal(AwcChunkTag.Peak, (byte)Joaat.Hash("peak"));
        Assert.Equal(Joaat.Hash("ABC"), Joaat.Hash("abc"));
        Assert.Equal(0u, Joaat.Hash(""));
    }

    [FixtureFact]
    public void AllReferenceAwcs_RoundtripByteIdentical()
    {
        var files = Fixtures.AwcFiles;
        Assert.Equal(34, files.Length);
        var failed = new List<string>();
        foreach (var f in files)
        {
            var orig = File.ReadAllBytes(f);
            var written = AwcFile.Read(orig).Write();
            if (!orig.AsSpan().SequenceEqual(written))
            {
                int i = 0;
                while (i < Math.Min(orig.Length, written.Length) && orig[i] == written[i]) i++;
                failed.Add($"{Path.GetFileName(f)}: erster Unterschied bei 0x{i:X} (Länge {orig.Length} / {written.Length})");
            }
        }
        _out.WriteLine($"{files.Length - failed.Count}/{files.Length} AWCs byte-identisch");
        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed));
    }

    [FixtureFact]
    public void AllReferenceAwcs_RebuiltFromSamples_ByteIdentical()
    {
        // Rebuilds every container from its PCM samples, format values and peak values only, i.e. our own
        // chunk construction and layout must reproduce the reference exactly. (Peak values are taken from the
        // reference, see OwnPeakCalculation_MatchesReferenceClosely.)
        var failed = new List<string>();
        foreach (var f in Fixtures.AwcFiles)
        {
            var orig = File.ReadAllBytes(f);
            var awc = AwcFile.Read(orig);
            var rebuilt = new AwcFile { Version = awc.Version, Flags = awc.Flags };
            foreach (var s in awc.Streams)
            {
                var fmt = s.Format!;
                Assert.Equal(AwcCodec.Pcm, fmt.Codec);
                var ns = AwcStream.CreatePcm(s.Id, s.GetPcmSamples(), fmt.SampleRate, fmt.Headroom, fmt.Loops, AwcPeaksOf(s));
                var a = s.Chunks.OrderBy(c => c.Tag).ToList();
                var b = ns.Chunks.OrderBy(c => c.Tag).ToList();
                if (a.Count != b.Count || a.Zip(b).Any(p => p.First.Tag != p.Second.Tag || !p.First.Data.AsSpan().SequenceEqual(p.Second.Data)))
                {
                    var pa = AwcPeaksOf(s); var pb = AwcPeaksOf(ns);
                    failed.Add($"{Path.GetFileName(f)} 0x{s.Id:X8} n={fmt.Samples}: peaks ref=[{string.Join(",", pa)}] ours=[{string.Join(",", pb)}]");
                }
                rebuilt.Streams.Add(ns);
            }
            if (failed.Count == 0) Assert.True(orig.AsSpan().SequenceEqual(rebuilt.Write()), $"{Path.GetFileName(f)}: Neuaufbau nicht byte-identisch");
        }
        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed));
    }

    [FixtureFact]
    public void OwnPeakCalculation_MatchesReferenceClosely()
    {
        // The reference peak values were computed by an unknown tool, partly from source material that is not
        // in the container. Our rule (one value per full 4096-sample block, 2 x max |sample|, clamped) must
        // get the block count right within one block and most values exactly.
        int streams = 0, countExact = 0, values = 0, valuesExact = 0;
        foreach (var f in Fixtures.AwcFiles)
        {
            foreach (var s in AwcFile.Read(f).Streams)
            {
                var reference = AwcPeaksOf(s);
                var ours = AwcPeaks.Compute(s.GetPcmSamples());
                streams++;
                Assert.InRange(ours.Length - reference.Length, -1, 1);
                if (ours.Length == reference.Length) countExact++;
                for (int i = 0; i < Math.Min(ours.Length, reference.Length); i++) { values++; if (ours[i] == reference[i]) valuesExact++; }
            }
        }
        _out.WriteLine($"Streams: {streams}, Blockanzahl exakt: {countExact}, Werte exakt: {valuesExact}/{values}");
        Assert.True(countExact >= streams * 0.8, $"Blockanzahl nur {countExact}/{streams} exakt");
        Assert.True(valuesExact >= values * 0.9, $"Peak-Werte nur {valuesExact}/{values} exakt");
    }

    [Fact]
    public void CreatePcm_WriteRead_PreservesSamples()
    {
        var samples = Enumerable.Range(0, 10000).Select(i => (short)(Math.Sin(i * 0.05) * 20000)).ToArray();
        var awc = new AwcFile();
        awc.Streams.Add(AwcStream.CreatePcm("test_wave_b", samples, 32000, -200, true));
        awc.Streams.Add(AwcStream.CreatePcm("test_wave_a", samples[..100], 44100, 0, false));
        var back = AwcFile.Read(awc.Write());
        Assert.Equal(2, back.Streams.Count);
        var s = back.FindStream("test_wave_b")!;
        Assert.Equal(samples, s.GetPcmSamples());
        Assert.Equal(32000, s.Format!.SampleRate);
        Assert.True(s.Format.Loops);
        Assert.False(back.FindStream("test_wave_a")!.Format!.Loops);
        Assert.True(back.Streams[0].Id < back.Streams[1].Id);
    }

    private static ushort[] AwcPeaksOf(AwcStream s)
    {
        var r = new List<ushort> { s.Format!.Peak };
        if (s.Find(AwcChunkTag.Peak) is { } p)
            for (int i = 0; i < p.Data.Length; i += 2) r.Add(BitConverter.ToUInt16(p.Data, i));
        return r.ToArray();
    }
}
