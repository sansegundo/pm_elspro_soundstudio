using System.Text.RegularExpressions;
using ElsPro.Audio.Formats;
using ElsPro.Audio.Formats.Awc;
using ElsPro.Audio.Formats.Rel;
using ElsPro.SoundStudio.Cli;
using Xunit.Abstractions;

namespace ElsPro.Audio.Build.Tests;

public sealed class PackBuildTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir;

    public PackBuildTests(ITestOutputHelper output)
    {
        _out = output;
        _dir = Path.Combine(Path.GetTempPath(), "elspro_soundstudio_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "wav"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const int Rate = 32000;

    private PackProject CreateProject(int maxContainerBytes = PackProject.DefaultMaxContainerBytes)
    {
        TestWaves.WriteMono16(Path.Combine(_dir, "wav", "Wail Sweep.wav"), Rate, TestWaves.LoopingSweep(Rate, 2.0, 600, 1400));
        TestWaves.WriteMono16(Path.Combine(_dir, "wav", "yelp.wav"), Rate, TestWaves.LoopingSweep(Rate, 0.5, 700, 1600));
        TestWaves.WriteStereo(Path.Combine(_dir, "wav", "horn_stereo_44k.wav"), 44100, 1.0, 400);
        TestWaves.WriteMono16(Path.Combine(_dir, "wav", "click.wav"), Rate, TestWaves.ClickingLoop(Rate, 0.7));

        var p = new PackProject
        {
            Pack = "pm_elspro_sounds_test",
            SampleRate = Rate,
            MaxContainerBytes = maxContainerBytes,
            Groups =
            {
                new SoundGroup
                {
                    Id = "polizei", Label = "Polizei",
                    Sounds =
                    {
                        new SoundEntry { Id = "test_wail", Label = "Wail 'Stadt'", File = "wav/Wail Sweep.wav", Kind = SoundKind.Siren, Loop = true },
                        new SoundEntry { Id = "test_yelp", Label = "Yelp", File = "wav/yelp.wav", Kind = SoundKind.Siren, Loop = true, Range = 450 },
                    },
                },
                new SoundGroup
                {
                    Id = "feuerwehr", Label = "Feuerwehr",
                    Sounds =
                    {
                        new SoundEntry { Id = "test_horn", Label = "Horn", File = "wav/horn_stereo_44k.wav", Kind = SoundKind.Horn, Loop = false, VolumeDb = -6 },
                        new SoundEntry { Id = "test_click", Label = "Klick", File = "wav/click.wav", Kind = SoundKind.Other, Loop = true },
                    },
                },
            },
        };
        p.Save(Path.Combine(_dir, "pack.elsproj"));
        return p;
    }

    [Fact]
    public void Cli_BuildsCompletePack_AndOurReadersUnderstandIt()
    {
        CreateProject();
        var outDir = Path.Combine(_dir, "out");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int rc = CliApp.Run(new[] { "build", Path.Combine(_dir, "pack.elsproj"), "-o", outDir }, stdout, stderr);
        _out.WriteLine(stdout.ToString());
        _out.WriteLine(stderr.ToString());
        Assert.Equal(0, rc);

        string res = Path.Combine(outDir, "pm_elspro_sounds_test");
        string dlc = "dlc_pm_elspro_sounds_test";

        // --- AWC
        var polizei = AwcFile.Read(Path.Combine(res, dlc, "polizei.awc"));
        var feuerwehr = AwcFile.Read(Path.Combine(res, dlc, "feuerwehr.awc"));
        Assert.Equal(2, polizei.Streams.Count);
        Assert.Equal(2, feuerwehr.Streams.Count);

        var wail = polizei.FindStream("test_wail")!;
        Assert.Equal(TestWaves.LoopingSweep(Rate, 2.0, 600, 1400), wail.GetPcmSamples()); // same rate: unchanged
        Assert.Equal(Rate, wail.Format!.SampleRate);
        Assert.True(wail.Format.Loops);
        Assert.Equal(AwcCodec.Pcm, wail.Format.Codec);

        var horn = feuerwehr.FindStream("test_horn")!;
        Assert.False(horn.Format!.Loops);
        Assert.Equal(Rate, horn.Format.SampleRate);
        Assert.InRange((int)horn.Format.Samples, Rate - 64, Rate + 64); // 1 s at 44.1 kHz resampled to 32 kHz
        // stereo 0.5 + 0.25 amplitudes averaged, then -6 dB → peak around 0.19 FS
        int peak = horn.GetPcmSamples().Max(v => Math.Abs((int)v));
        Assert.InRange(peak, (int)(0.12 * 32768), (int)(0.26 * 32768));

        // --- REL
        var rel = RelFile.Read(Path.Combine(res, "data", "pm_elspro_sounds_test_sounds.dat54.rel"));
        Assert.Equal(new[] { @"DLC_PM_ELSPRO_SOUNDS_TEST\POLIZEI", @"DLC_PM_ELSPRO_SOUNDS_TEST\FEUERWEHR" }, rel.WaveContainers);
        Assert.DoesNotContain(rel.Items, i => i is RelRawItem);
        Assert.Equal(2, rel.Items.OfType<SoundSet>().Count());
        Assert.Equal(4, rel.Items.OfType<SimpleSound>().Count());
        Assert.Equal(4, rel.Items.OfType<DirectionalSound>().Count());

        var awcs = new Dictionary<uint, AwcFile>
        {
            [Joaat.Hash($"{dlc}/polizei")] = polizei,
            [Joaat.Hash($"{dlc}/feuerwehr")] = feuerwehr,
        };
        var set = rel.Find<SoundSet>("elspro_test_polizei_soundset")!;
        Assert.NotNull(set);
        var entry = set.Entries.Single(e => e.ScriptNameHash == Joaat.Hash("elspro_test_polizei_test_yelp"));
        var dir = rel.Find<DirectionalSound>("elspro_test_polizei_test_yelp_d")!;
        Assert.Equal(dir.NameHash, entry.SoundHash);
        var simple = rel.Find<SimpleSound>("elspro_test_polizei_test_yelp_s")!;
        Assert.Equal(simple.NameHash, dir.ChildSound);
        Assert.NotNull(awcs[simple.ContainerHash].FindStream(simple.WaveHash));
        Assert.Equal(450u, simple.Header.Get(SoundHeader.BitVolumeCurveScale));
        Assert.Equal(Joaat.Hash("vehicles_sirens"), simple.Header.Get(SoundHeader.BitCategory));

        // every chain resolves
        var byHash = rel.Items.ToDictionary(i => i.NameHash);
        foreach (var s in rel.Items.OfType<SoundSet>())
            foreach (var e in s.Entries)
            {
                var d = Assert.IsType<DirectionalSound>(byHash[e.SoundHash]);
                var ss = Assert.IsType<SimpleSound>(byHash[d.ChildSound]);
                Assert.NotNull(awcs[ss.ContainerHash].FindStream(ss.WaveHash));
            }

        // --- nametable: every item named, in index order
        var nt = Nametable.Read(Path.Combine(res, "data", "pm_elspro_sounds_test_sounds.dat54.nametable"));
        Assert.Equal(rel.IndexOrderHashes(), nt.Names.Select(Joaat.Hash));
        Assert.Contains("elspro_test_feuerwehr_test_horn_s", nt.Names);

        // --- elspro_sounds.lua
        var lua = File.ReadAllText(Path.Combine(res, "elspro_sounds.lua"));
        _out.WriteLine(lua);
        Assert.StartsWith("-- ", lua);
        Assert.Contains("return {", lua);
        Assert.Matches(@"(?m)^\s*formatVersion = 1,$", lua);
        Assert.Contains("pack = 'pm_elspro_sounds_test',", lua);
        Assert.Contains(@"'DLC_PM_ELSPRO_SOUNDS_TEST\\POLIZEI',", lua);
        Assert.Contains(@"'DLC_PM_ELSPRO_SOUNDS_TEST\\FEUERWEHR',", lua);
        var sounds = ParseLuaSounds(lua);
        Assert.Equal(new[] { "test_wail", "test_yelp", "test_horn", "test_click" }, sounds.Keys);
        foreach (var (id, f) in sounds)
        {
            foreach (var key in new[] { "label", "bank", "soundSet", "name", "kind", "loop" }) Assert.True(f.ContainsKey(key), $"{id}: Feld {key} fehlt");
            Assert.Contains(f["kind"], new[] { "'siren'", "'horn'", "'rumbler'", "'other'" });
            Assert.Contains(f["loop"], new[] { "true", "false" });
            Assert.Contains(f["bank"] + ",", lua.Split("sounds = {")[0]); // bank listed in banks
            // name/soundSet resolve in the .rel
            Assert.NotNull(rel.Find<SoundSet>(Unquote(f["soundSet"])));
            Assert.Contains(rel.Find<SoundSet>(Unquote(f["soundSet"]))!.Entries, e => e.ScriptNameHash == Joaat.Hash(Unquote(f["name"])));
        }
        Assert.Equal(@"'Wail \'Stadt\''", sounds["test_wail"]["label"]);
        Assert.Equal("'elspro_test_polizei_soundset'", sounds["test_wail"]["soundSet"]);
        Assert.Equal("'elspro_test_polizei_test_wail'", sounds["test_wail"]["name"]);
        Assert.Equal("'horn'", sounds["test_horn"]["kind"]);
        Assert.Equal("false", sounds["test_horn"]["loop"]);
        Assert.Equal(@"'DLC_PM_ELSPRO_SOUNDS_TEST\\FEUERWEHR'", sounds["test_horn"]["bank"]);
        Assert.DoesNotMatch(@"\w+\s*\(", lua.Replace("-- erzeugt", "")); // data only, no function calls

        // --- fxmanifest.lua
        var fx = File.ReadAllText(Path.Combine(res, "fxmanifest.lua"));
        _out.WriteLine(fx);
        Assert.Contains("fx_version 'cerulean'", fx);
        Assert.Contains("game 'gta5'", fx);
        Assert.Contains("elspro_sound_pack 'yes'", fx);
        Assert.Contains("'elspro_sounds.lua',", fx);
        Assert.Contains($"'{dlc}/*.awc',", fx);
        Assert.Contains("'data/pm_elspro_sounds_test_sounds.dat54.rel',", fx);
        Assert.Contains("'data/pm_elspro_sounds_test_sounds.dat54.nametable',", fx);
        Assert.Matches($@"(?m)^data_file 'AUDIO_WAVEPACK'\s+'{dlc}'$", fx);
        Assert.Matches(@"(?m)^data_file 'AUDIO_SOUNDDATA'\s+'data/pm_elspro_sounds_test_sounds.dat'$", fx);

        // --- loop check warning for the clicking loop only
        Assert.Contains("test_click", stdout.ToString().Split('\n').Where(l => l.Contains("WARNUNG")).FirstOrDefault() ?? "");
        Assert.DoesNotContain(stdout.ToString().Split('\n'), l => l.Contains("WARNUNG") && (l.Contains("test_wail") || l.Contains("test_yelp")));
    }

    [Fact]
    public void Builder_SplitsLargeGroupsIntoSeveralContainers()
    {
        var p = CreateProject(maxContainerBytes: 100 * 1024);
        // polizei: wail 2 s (128 kB) + yelp 0.5 s (32 kB) at 32 kHz → does not fit into 100 KiB together
        var result = new PackBuilder(_out.WriteLine).Build(p, Path.Combine(_dir, "out"));
        Assert.Contains(@"DLC_PM_ELSPRO_SOUNDS_TEST\POLIZEI", result.Banks);
        Assert.Contains(@"DLC_PM_ELSPRO_SOUNDS_TEST\POLIZEI_2", result.Banks);
        Assert.Contains(result.Warnings, w => w.Contains("test_wail") && w.Contains("eigenen Container"));
        var yelp = result.Sounds.Single(s => s.Id == "test_yelp");
        Assert.Equal(@"DLC_PM_ELSPRO_SOUNDS_TEST\POLIZEI_2", yelp.Bank);
        foreach (var (name, size) in result.ContainerSizes.Where(kv => kv.Key != "polizei"))
            Assert.True(size <= p.MaxContainerBytes, $"{name}: {size}");

        var rel = RelFile.Read(Path.Combine(result.OutputDirectory, "data", "pm_elspro_sounds_test_sounds.dat54.rel"));
        var s = rel.Find<SimpleSound>("elspro_test_polizei_test_yelp_s")!;
        Assert.Equal(Joaat.Hash("dlc_pm_elspro_sounds_test/polizei_2"), s.ContainerHash);
        Assert.NotNull(AwcFile.Read(Path.Combine(result.OutputDirectory, "dlc_pm_elspro_sounds_test", "polizei_2.awc")).FindStream("test_yelp"));
    }

    [Fact]
    public void Builder_RejectsDuplicateAndInvalidIds()
    {
        var p = CreateProject();
        p.Groups[1].Sounds[0].Id = "test_wail";
        p.Groups[1].Sounds[1].Id = "Bad Name";
        var ex = Assert.Throws<BuildException>(() => new PackBuilder().Build(p, Path.Combine(_dir, "out")));
        Assert.Contains(ex.Errors, e => e.Contains("doppelt"));
        Assert.Contains(ex.Errors, e => e.Contains("Bad Name"));
    }

    [Fact]
    public void Cli_ReturnsErrorCodeForInvalidProject()
    {
        var p = CreateProject();
        p.Groups[0].Sounds[0].File = "wav/missing.wav";
        p.Save(Path.Combine(_dir, "pack.elsproj"));
        var err = new StringWriter();
        Assert.Equal(2, CliApp.Run(new[] { "build", Path.Combine(_dir, "pack.elsproj") }, new StringWriter(), err));
        Assert.Contains("missing.wav", err.ToString());
        Assert.Equal(1, CliApp.Run(Array.Empty<string>(), new StringWriter(), new StringWriter()));
    }

    [Fact]
    public void Project_SaveLoad_Roundtrip_KeepsRelativePaths()
    {
        var p = CreateProject();
        var loaded = PackProject.Load(Path.Combine(_dir, "pack.elsproj"));
        Assert.Equal("wav/Wail Sweep.wav", loaded.Groups[0].Sounds[0].File);
        Assert.Equal(SoundKind.Horn, loaded.Groups[1].Sounds[0].Kind);
        Assert.Equal(-6, loaded.Groups[1].Sounds[0].VolumeDb);
        Assert.Equal("elspro_test", loaded.EffectivePrefix);
        Assert.Contains("\"kind\": \"horn\"", File.ReadAllText(Path.Combine(_dir, "pack.elsproj")));

        // saving into a sub folder rewrites the relative WAV paths
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        loaded.Save(Path.Combine(_dir, "sub", "copy.elsproj"));
        var again = PackProject.Load(Path.Combine(_dir, "sub", "copy.elsproj"));
        Assert.True(File.Exists(again.ResolvePath(again.Groups[0].Sounds[0].File)));
    }

    [Fact]
    public void LoopAnalyzer_DetectsClicks()
    {
        Assert.False(LoopAnalyzer.Analyze(TestWaves.LoopingSweep(Rate, 1.0, 500, 1500)).Clicks);
        Assert.True(LoopAnalyzer.Analyze(TestWaves.ClickingLoop(Rate, 1.0)).Clicks);
        // pure sine with an integer number of periods loops cleanly
        var sine = Enumerable.Range(0, 32000).Select(i => (short)(Math.Sin(2 * Math.PI * 500 * i / 32000.0) * 20000)).ToArray();
        Assert.False(LoopAnalyzer.Analyze(sine).Clicks);
        // cut in the middle of a period → click
        Assert.True(LoopAnalyzer.Analyze(sine[..(32000 - 16)]).Clicks);
    }

    [Fact]
    public void LoopFixer_RemovesClicks()
    {
        // DC ramp + sine: clicks without fix, clean after the cross-fade
        var click = TestWaves.ClickingLoop(Rate, 1.0);
        var fixedClick = LoopFixer.Apply(click, Rate, LoopFixer.DefaultFadeMs);
        Assert.False(LoopAnalyzer.Analyze(fixedClick).Clicks);
        Assert.True(fixedClick.Length < click.Length);

        // sine cut mid-period: phase search keeps the level (no cancellation dip in the fade)
        var sine = Enumerable.Range(0, 32000 - 16).Select(i => (short)(Math.Sin(2 * Math.PI * 500 * i / 32000.0) * 20000)).ToArray();
        var fixedSine = LoopFixer.Apply(sine, 32000, LoopFixer.DefaultFadeMs);
        Assert.False(LoopAnalyzer.Analyze(fixedSine).Clicks);
        Assert.True(fixedSine.Max(v => (int)v) > 19000);
        int fadeStart = fixedSine.Length - LoopFixer.DefaultFadeMs * 32 - 64;
        Assert.True(fixedSine[fadeStart..].Max(v => (int)v) > 19000);

        // off or too short: unchanged
        Assert.Same(click, LoopFixer.Apply(click, Rate, 0));
        var tiny = new short[10];
        Assert.Same(tiny, LoopFixer.Apply(tiny, Rate, 30));
    }

    [Fact]
    public void Build_AppliesLoopCrossfade()
    {
        var p = CreateProject();
        var click =p.Groups.SelectMany(g => g.Sounds).Single(s => s.Id == "test_click");
        click.LoopCrossfadeMs = LoopFixer.DefaultFadeMs;
        var result = new PackBuilder().Build(p, Path.Combine(_dir, "out_fade"));
        var built = result.Sounds.Single(s => s.Id == "test_click");
        Assert.False(built.LoopCheck!.Clicks);
        Assert.True(built.Samples < (int)(Rate * 0.7));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("test_click"));

        click.LoopCrossfadeMs = LoopFixer.MaxFadeMs + 1;
        Assert.Contains(p.Validate(), e => e.Contains("Loop-Überblendung"));
    }

    [Fact]
    public void Naming_SanitizeAndUnique()
    {
        Assert.Equal("martinshorn_stadt_2", Naming.Sanitize("Martinshorn Stadt (2)"));
        Assert.Equal("uebergang", Naming.Sanitize("Übergang"));
        Assert.Equal("a_3", Naming.MakeUnique("a", new HashSet<string> { "a", "a_2" }));
        Assert.Equal("elspro_de", Naming.DerivePrefix("pm_elspro_sounds_de"));
    }

    [Fact]
    public void Lua_KeywordIdsAreWrittenInBracketForm()
    {
        Assert.Equal(22, Naming.LuaKeywords.Count);
        Assert.Contains("goto", Naming.LuaKeywords);
        var sounds = Naming.LuaKeywords.Append("test_wail").Append("2tone")
            .Select(id => new BuiltSound(id, id, "B", "set", "name", "siren", true, "c", id, 1, null)).ToList();
        var lua = PackBuilder.ElsproSoundsLua("p", new[] { "B" }, sounds);
        foreach (var kw in Naming.LuaKeywords)
        {
            Assert.Contains($"    ['{kw}'] = {{\n", lua);
            Assert.DoesNotMatch($@"(?m)^\s*{kw} = \{{", lua);
        }
        Assert.Contains("    test_wail = {\n", lua);
        Assert.Contains("    ['2tone'] = {\n", lua);
    }

    [Fact]
    public void Lua_ControlCharactersUseThreeDigitEscapes()
    {
        Assert.Equal(@"'a\0091'", PackBuilder.Lua("a\t1"));
        Assert.Equal(@"'\0002'", PackBuilder.Lua("\0" + "2"));
        Assert.Equal(@"'\0277'", PackBuilder.Lua("\u001b7"));
        Assert.Equal(@"'x\ny\\'", PackBuilder.Lua("x\ny\\"));
    }

    [Fact]
    public void Builder_RejectsContainerNameCollisionOfSplitGroup()
    {
        var p = CreateProject(maxContainerBytes: 100 * 1024);
        p.Groups[1].Id = "polizei_2"; // polizei overflows into polizei_2
        var ex = Assert.Throws<BuildException>(() => new PackBuilder().Build(p, Path.Combine(_dir, "out")));
        Assert.Contains(ex.Errors, e => e.Contains("polizei_2") && e.Contains("doppelt"));
    }

    [Fact]
    public void Builder_RejectsWaveIdCollisionInsideContainer()
    {
        var p = CreateProject();
        var (a, b) = FindCollision(id => Joaat.WaveId(id) & 0x1FFFFFFF);
        p.Groups[0].Sounds = new List<SoundEntry>
        {
            new() { Id = a, File = "wav/yelp.wav" },
            new() { Id = b, File = "wav/yelp.wav" },
        };
        var ex = Assert.Throws<BuildException>(() => new PackBuilder().Build(p, Path.Combine(_dir, "out")));
        Assert.Contains(ex.Errors, e => e.Contains("Wave-ID") && e.Contains(a) && e.Contains(b));
    }

    [Fact]
    public void Builder_RejectsScriptNameHashCollisionInsideSoundSet()
    {
        var p = CreateProject();
        var (a, b) = FindCollision(id => Joaat.Hash($"elspro_test_polizei_{id}"));
        p.Groups[0].Sounds = new List<SoundEntry>
        {
            new() { Id = a, File = "wav/yelp.wav" },
            new() { Id = b, File = "wav/yelp.wav" },
        };
        var ex = Assert.Throws<BuildException>(() => new PackBuilder().Build(p, Path.Combine(_dir, "out")));
        Assert.Contains(ex.Errors, e => e.Contains("ScriptNames") && e.Contains(a) && e.Contains(b));
    }

    /// <summary>Brute-forces two valid IDs with the same key (birthday search).</summary>
    private static (string, string) FindCollision(Func<string, uint> key)
    {
        var seen = new Dictionary<uint, string>();
        for (int i = 0; ; i++)
        {
            var id = "w" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (seen.TryGetValue(key(id), out var other)) return (other, id);
            seen[key(id)] = id;
        }
    }

    private static string Unquote(string s) => s.Trim('\'');

    /// <summary>Minimal parser for the generated sounds table (one field per line).</summary>
    private static Dictionary<string, Dictionary<string, string>> ParseLuaSounds(string lua)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        var body = lua[(lua.IndexOf("sounds = {", StringComparison.Ordinal) + 10)..];
        Dictionary<string, string>? cur = null;
        foreach (var line in body.Split('\n').Select(l => l.Trim()))
        {
            var m = Regex.Match(line, @"^([a-z0-9_]+) = \{$");
            if (m.Success) { cur = new(); result[m.Groups[1].Value] = cur; continue; }
            var f = Regex.Match(line, @"^([A-Za-z]+) = (.+),$");
            if (f.Success && cur != null) cur[f.Groups[1].Value] = f.Groups[2].Value;
        }
        return result;
    }
}
