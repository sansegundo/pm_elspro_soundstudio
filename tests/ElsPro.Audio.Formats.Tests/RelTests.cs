using ElsPro.Audio.Formats.Awc;
using ElsPro.Audio.Formats.Rel;
using Xunit.Abstractions;

namespace ElsPro.Audio.Formats.Tests;

public class RelTests
{
    private readonly ITestOutputHelper _out;
    public RelTests(ITestOutputHelper output) => _out = output;

    [FixtureFact]
    public void ReferenceRel_RoundtripByteIdentical()
    {
        var orig = File.ReadAllBytes(Fixtures.RelPath);
        var rel = RelFile.Read(orig);
        var written = rel.Write();
        Assert.Equal(orig.Length, written.Length);
        Assert.True(orig.AsSpan().SequenceEqual(written), "REL nicht byte-identisch");
    }

    [FixtureFact]
    public void ReferenceRel_AllItemsTyped()
    {
        var rel = RelFile.Read(Fixtures.RelPath);
        var counts = rel.Items.GroupBy(i => i.GetType().Name).ToDictionary(g => g.Key, g => g.Count());
        _out.WriteLine(string.Join(", ", counts.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.DoesNotContain(rel.Items, i => i is RelRawItem);
        Assert.Equal(34, counts["SoundSet"]);
        Assert.Equal(214, counts["SimpleSound"]);
        Assert.Equal(214, counts["DirectionalSound"]);
        Assert.Equal(34, rel.WaveContainers.Count);
        Assert.Equal(54u, rel.FileType);
    }

    [FixtureFact]
    public void ReferenceRel_ChainResolvesToWavesInAwcs()
    {
        // SoundSet -> DirectionalSound -> SimpleSound -> container + wave, cross-checked against the AWCs.
        var rel = RelFile.Read(Fixtures.RelPath);
        var byHash = rel.Items.ToDictionary(i => i.NameHash);
        var containers = rel.WaveContainers.ToDictionary(
            n => Joaat.Hash(n.Replace('\\', '/')),
            n => n.Split('\\')[1].ToLowerInvariant());
        var awcs = Fixtures.AwcFiles.ToDictionary(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant(), AwcFile.Read);

        int resolved = 0;
        var dangling = new List<string>();
        foreach (var set in rel.Items.OfType<SoundSet>())
        {
            foreach (var e in set.Entries)
            {
                if (!byHash.TryGetValue(e.SoundHash, out var target))
                {
                    dangling.Add($"SoundSet 0x{set.NameHash:X8}: ScriptName 0x{e.ScriptNameHash:X8} -> fehlender Sound 0x{e.SoundHash:X8}");
                    continue;
                }
                var d = Assert.IsType<DirectionalSound>(target);
                var s = Assert.IsType<SimpleSound>(byHash[d.ChildSound]);
                Assert.True(containers.TryGetValue(s.ContainerHash, out var awcName), $"Container 0x{s.ContainerHash:X8} nicht in Namenstabelle");
                Assert.NotNull(awcs[awcName].FindStream(s.WaveHash));
                resolved++;
            }
        }
        foreach (var x in dangling) _out.WriteLine(x);
        // The reference itself contains broken references (typos in its XML source); they are reported, not fixed.
        Assert.Equal(214, resolved + dangling.Count);
        Assert.True(dangling.Count <= 2, string.Join(Environment.NewLine, dangling));
    }

    [FixtureFact]
    public void ReferenceRel_RebuiltFromTypedItems_ByteIdentical()
    {
        // Rebuild every item from its typed fields only (no raw bytes), then compare the whole file.
        var rel = RelFile.Read(Fixtures.RelPath);
        var copy = new RelFile { FileType = rel.FileType, Version = rel.Version };
        copy.WaveContainers.AddRange(rel.WaveContainers);
        foreach (var it in rel.Items)
        {
            RelItem n = it switch
            {
                SoundSet s => CopySet(s),
                SimpleSound s => new SimpleSound { NameHash = s.NameHash, Header = CopyHeader(s.Header), ContainerHash = s.ContainerHash, WaveHash = s.WaveHash, WaveSlot = s.WaveSlot },
                DirectionalSound d => new DirectionalSound
                {
                    NameHash = d.NameHash, Header = CopyHeader(d.Header), ChildSound = d.ChildSound, InnerAngle = d.InnerAngle,
                    OuterAngle = d.OuterAngle, RearAttenuation = d.RearAttenuation, YawAngle = d.YawAngle, PitchAngle = d.PitchAngle,
                },
                _ => throw new InvalidOperationException(),
            };
            copy.Items.Add(n);
        }
        Assert.True(File.ReadAllBytes(Fixtures.RelPath).AsSpan().SequenceEqual(copy.Write()));

        static SoundSet CopySet(SoundSet s)
        {
            var c = new SoundSet { NameHash = s.NameHash, Flags = s.Flags };
            c.Entries.AddRange(s.Entries);
            return c;
        }
        static SoundHeader CopyHeader(SoundHeader h)
        {
            var c = new SoundHeader();
            for (int bit = 0; bit < 32; bit++) if (h.Has(bit)) c.Set(bit, h.Get(bit));
            return c;
        }
    }

    [FixtureFact]
    public void ReferenceNametable_RoundtripByteIdentical()
    {
        var orig = File.ReadAllBytes(Fixtures.NametablePath);
        Assert.True(orig.AsSpan().SequenceEqual(Nametable.Read(orig).Write()));
    }

    [FixtureFact]
    public void ReferenceNametable_MatchesRelIndexOrder()
    {
        // The reference nametable lists the item names in .rel index order. It contains one damaged entry
        // (two names glued together without NUL), so exactly two items have no own entry there.
        var rel = RelFile.Read(Fixtures.RelPath);
        var nt = Nametable.Read(Fixtures.NametablePath);
        var names = nt.Names.Where(n => n.Length > 0).GroupBy(Joaat.Hash).ToDictionary(g => g.Key, g => g.First());
        var ordered = rel.IndexOrderHashes().Where(names.ContainsKey).Select(h => names[h]).ToList();
        var unnamed = rel.IndexOrderHashes().Count(h => !names.ContainsKey(h));
        _out.WriteLine($"Items ohne Namen: {unnamed}");
        Assert.Equal(2, unnamed);
        var itemHashes = rel.Items.Select(i => i.NameHash).ToHashSet();
        Assert.Equal(ordered, nt.Names.Where(n => itemHashes.Contains(Joaat.Hash(n))).ToList());

        // Our generator produces a clean nametable in the same order.
        var generated = Nametable.For(rel, names);
        Assert.Equal(ordered, generated.Names);
    }

    [Fact]
    public void UnknownItemType_IsPassedThroughRaw()
    {
        var rel = new RelFile();
        rel.WaveContainers.Add(@"DLC_TEST\BANK");
        var raw = new byte[] { 0x07, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
        rel.Items.Add(new RelRawItem(0x11223344, raw, new[] { 1 }, new[] { 5 }));
        var simple = new SimpleSound { NameHash = Joaat.Hash("x_s"), ContainerHash = Joaat.Hash("dlc_test/bank"), WaveHash = Joaat.Hash("x") };
        simple.Header.Set(SoundHeader.BitCategory, Joaat.Hash("vehicles_sirens"));
        rel.Items.Add(simple);

        var bytes = rel.Write();
        var back = RelFile.Read(bytes);
        var r = Assert.IsType<RelRawItem>(back.Items[0]);
        Assert.Equal(raw, r.Raw);
        Assert.Equal(new[] { 1 }, r.HashRefs);
        Assert.Equal(new[] { 5 }, r.PackRefs);
        var s = Assert.IsType<SimpleSound>(back.Items[1]);
        Assert.Equal(Joaat.Hash("x"), s.WaveHash);
        Assert.Equal(Joaat.Hash("vehicles_sirens"), s.Header.Get(SoundHeader.BitCategory));
        Assert.Equal(bytes, back.Write());
    }
}
