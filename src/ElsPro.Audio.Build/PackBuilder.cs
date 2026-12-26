using System.Globalization;
using System.Text;
using ElsPro.Audio.Formats;
using ElsPro.Audio.Formats.Awc;
using ElsPro.Audio.Formats.Rel;

namespace ElsPro.Audio.Build;

public sealed class BuildException : Exception
{
    public BuildException(IEnumerable<string> errors) : base(string.Join(Environment.NewLine, errors)) => Errors = errors.ToList();
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Information about one built sound (also what goes into elspro_sounds.lua).</summary>
public sealed record BuiltSound(
    string Id, string Label, string Bank, string SoundSet, string ScriptName, string Kind, bool Loop,
    string Container, string WaveName, int Samples, LoopAnalyzer.LoopCheck? LoopCheck, int SampleRate = 0)
{
    /// <summary>Length of one pass in ms (0 if unknown).</summary>
    public int LengthMs => SampleRate > 0 ? (int)Math.Round(Samples * 1000.0 / SampleRate) : 0;
}

public sealed record BuildResult(string OutputDirectory, IReadOnlyList<BuiltSound> Sounds, IReadOnlyList<string> Banks,
    IReadOnlyList<string> Warnings, IReadOnlyDictionary<string, long> ContainerSizes);

/// <summary>
/// Builds a complete FiveM resource from a <see cref="PackProject"/>:
/// <code>
/// &lt;out&gt;/&lt;pack&gt;/dlc_&lt;pack&gt;/*.awc
///                 data/&lt;pack&gt;_sounds.dat54.rel + .nametable
///                 fxmanifest.lua, elspro_sounds.lua
/// </code>
/// Chain per sound in the .rel: SoundSet (&lt;prefix&gt;_&lt;group&gt;_soundset) → ScriptName (&lt;prefix&gt;_&lt;group&gt;_&lt;id&gt;)
/// → DirectionalSound (…_d) → SimpleSound (…_s) → container + wave. Field values follow the reference pack.
/// </summary>
public sealed class PackBuilder
{
    // values taken from the reference pack (NL-serversirens)
    public const uint RelVersion = 7126027;
    public const short AwcHeadroom = -200;
    public const ushort SimpleUnknownBit27 = 50;
    public const float DirInnerAngle = 20f, DirOuterAngle = 65f, DirRearAttenuation = -3f;

    private readonly Action<string> _log;

    public PackBuilder(Action<string>? log = null) => _log = log ?? (_ => { });

    public static string ResourceDirectory(PackProject p, string outputRoot) => Path.Combine(outputRoot, p.Pack);

    public BuildResult Build(PackProject project, string outputRoot, CancellationToken ct = default)
    {
        var errors = project.Validate();
        if (errors.Count > 0) throw new BuildException(errors);

        var warnings = new List<string>();
        void Warn(string w) { warnings.Add(w); _log("WARNUNG: " + w); }

        string pack = project.Pack;
        string prefix = project.EffectivePrefix;
        string dlc = "dlc_" + pack;
        string resDir = ResourceDirectory(project, outputRoot);
        string awcDir = Path.Combine(resDir, dlc);
        string dataDir = Path.Combine(resDir, "data");
        Directory.CreateDirectory(awcDir);
        Directory.CreateDirectory(dataDir);
        foreach (var old in Directory.GetFiles(awcDir, "*.awc")) File.Delete(old);

        _log($"Pack {pack}: {project.Groups.Count} Gruppe(n), {project.Groups.Sum(g => g.Sounds.Count)} Ton/Töne, {project.SampleRate} Hz, max. {project.MaxContainerBytes:N0} Bytes pro AWC");
        _log($"Info: Präfix für SoundSets/ScriptNames: '{prefix}'" + (string.IsNullOrWhiteSpace(project.Prefix) ? " (aus Pack-Name abgeleitet; muss über alle geladenen Packs eindeutig sein)" : ""));

        var rel = new RelFile { Version = RelVersion };
        var names = new Dictionary<uint, string>();
        void Name(string n) => names[Joaat.Hash(n)] = n;
        var built = new List<BuiltSound>();
        var banks = new List<string>();
        var sizes = new Dictionary<string, long>();
        uint category = Joaat.Hash(project.Category);
        var containerOwners = new Dictionary<string, string>(); // container name → group id

        foreach (var group in project.Groups)
        {
            ct.ThrowIfCancellationRequested();
            string setName = $"{prefix}_{group.Id}_soundset";
            var set = new SoundSet { NameHash = Joaat.Hash(setName) };
            Name(setName);
            rel.Items.Add(set);

            // convert all sounds of the group
            var waves = new List<(SoundEntry Entry, short[] Samples, LoopAnalyzer.LoopCheck? Loop)>();
            foreach (var s in group.Sounds)
            {
                ct.ThrowIfCancellationRequested();
                var path = project.ResolvePath(s.File);
                var conv = AudioConverter.Convert(path, project.SampleRate, s.VolumeDb);
                _log($"  {group.Id}/{s.Id}: {Path.GetFileName(path)} {conv.SourceRate} Hz/{conv.SourceChannels} Kanal/{conv.SourceBits} Bit → {conv.Samples.Length} Samples mono");
                if (conv.Samples.Length == 0) throw new BuildException(new[] { $"Ton '{s.Id}': WAV enthält keine Samples." });
                if (conv.Clipped) Warn($"Ton '{s.Id}': Übersteuerung nach Lautstärke {s.VolumeDb:+0.0;-0.0} dB, Werte wurden begrenzt.");
                var samples = conv.Samples;
                LoopAnalyzer.LoopCheck? lc = null;
                if (s.Loop)
                {
                    if (s.LoopCrossfadeMs > 0)
                    {
                        samples = LoopFixer.Apply(samples, project.SampleRate, s.LoopCrossfadeMs);
                        _log($"    Loop-Überblendung {s.LoopCrossfadeMs} ms: {conv.Samples.Length} → {samples.Length} Samples");
                    }
                    lc = LoopAnalyzer.Analyze(samples);
                    if (lc.Clicks) Warn($"Ton '{s.Id}': {lc.Message}");
                }
                waves.Add((s, samples, lc));
            }

            // split into containers
            var containers = new List<(string Name, AwcFile Awc, List<int> Members)>();
            AwcFile? current = null;
            List<int>? members = null;
            for (int i = 0; i < waves.Count; i++)
            {
                var w = waves[i];
                var stream = AwcStream.CreatePcm(w.Entry.Id, w.Samples, project.SampleRate, AwcHeadroom, w.Entry.Loop);
                if (current != null)
                {
                    current.Streams.Add(stream);
                    if (current.ComputeSize() <= project.MaxContainerBytes) { members!.Add(i); continue; }
                    current.Streams.Remove(stream);
                }
                string cname = containers.Count == 0 ? group.Id : $"{group.Id}_{containers.Count + 1}";
                current = new AwcFile();
                current.Streams.Add(stream);
                members = new List<int> { i };
                containers.Add((cname, current, members));
                if (current.ComputeSize() > project.MaxContainerBytes)
                    Warn($"Ton '{w.Entry.Id}' ist allein größer als die Containergrenze ({current.ComputeSize():N0} Bytes) und bekommt einen eigenen Container.");
            }

            // container names must be unique over all groups (same AWC file, bank and container hash otherwise)
            foreach (var (cname, _, _) in containers)
                if (!containerOwners.TryAdd(cname, group.Id))
                    throw new BuildException(new[] { $"Container-Name '{cname}' entsteht doppelt (Gruppe '{containerOwners[cname]}' und Gruppe '{group.Id}'): " +
                        $"eine aufgeteilte Gruppe kollidiert mit einer Gruppe gleichen Namens. Bitte eine der Gruppen umbenennen." });

            foreach (var (cname, awc, idx) in containers)
            {
                var dupWave = awc.Streams.GroupBy(st => st.Id).FirstOrDefault(g => g.Count() > 1);
                if (dupWave != null)
                    throw new BuildException(new[] { $"Wave-ID-Kollision im Container '{cname}': Töne " +
                        string.Join(", ", idx.Where(i => (Joaat.WaveId(waves[i].Entry.Id) & 0x1FFFFFFF) == dupWave.Key).Select(i => $"'{waves[i].Entry.Id}'")) +
                        " haben dieselbe 29-Bit-Wave-ID. Bitte einen Ton umbenennen." });
                var bytes = awc.Write();
                var file = Path.Combine(awcDir, cname + ".awc");
                File.WriteAllBytes(file, bytes);
                sizes[cname] = bytes.Length;
                string bank = $"{dlc}\\{cname}".ToUpperInvariant();
                rel.WaveContainers.Add(bank);
                banks.Add(bank);
                uint containerHash = Joaat.Hash($"{dlc}/{cname}");
                _log($"  AWC {cname}.awc: {idx.Count} Wave(s), {bytes.Length:N0} Bytes, Bank {bank}");

                foreach (int i in idx)
                {
                    var (s, samples, lc) = waves[i];
                    string script = $"{prefix}_{group.Id}_{s.Id}";
                    string dName = script + "_d", sName = script + "_s";
                    Name(dName); Name(sName);

                    var simple = CreateSimpleSound(Joaat.Hash(sName), containerHash, Joaat.Hash(s.Id), category, (ushort)s.Range);
                    var dir = CreateDirectionalSound(Joaat.Hash(dName), simple.NameHash, category);

                    rel.Items.Add(simple);
                    rel.Items.Add(dir);
                    set.Entries.Add(new SoundSetEntry(Joaat.Hash(script), dir.NameHash));

                    built.Add(new BuiltSound(s.Id, string.IsNullOrWhiteSpace(s.Label) ? s.Id : s.Label, bank, setName, script,
                        s.Kind.ToString().ToLowerInvariant(), s.Loop, cname, s.Id, samples.Length, lc, project.SampleRate));
                }
            }

            var dupScript = set.Entries.GroupBy(e => e.ScriptNameHash).FirstOrDefault(g => g.Count() > 1);
            if (dupScript != null)
                throw new BuildException(new[] { $"Hash-Kollision der ScriptNames im SoundSet '{setName}': " +
                    string.Join(", ", built.Where(b => b.SoundSet == setName && Joaat.Hash(b.ScriptName) == dupScript.Key).Select(b => $"'{b.ScriptName}'")) +
                    ". Bitte einen Ton umbenennen." });

            // sorted by script name hash (works for linear and binary lookup)
            var sorted = set.Entries.OrderBy(e => e.ScriptNameHash).ToList();
            set.Entries.Clear();
            set.Entries.AddRange(sorted);
        }

        // hash collisions would silently break the chain
        var dup = rel.Items.GroupBy(i => i.NameHash).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new BuildException(new[] { $"Hash-Kollision bei Namen '{names[dup.Key]}'." });

        string baseName = $"{pack}_sounds";
        rel.Write(Path.Combine(dataDir, baseName + ".dat54.rel"));
        Nametable.For(rel, names).Write(Path.Combine(dataDir, baseName + ".dat54.nametable"));
        _log($"  data/{baseName}.dat54.rel: {rel.Items.Count} Einträge");

        File.WriteAllText(Path.Combine(resDir, "fxmanifest.lua"), FxManifest(project), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(resDir, "elspro_sounds.lua"), ElsproSoundsLua(pack, banks, built), new UTF8Encoding(false));
        _log($"Fertig: {resDir} ({warnings.Count} Warnung(en))");

        return new BuildResult(resDir, built, banks, warnings, sizes);
    }

    /// <summary>SimpleSound with the header layout of the reference pack.</summary>
    public static SimpleSound CreateSimpleSound(uint nameHash, uint containerHash, uint waveHash, uint category, ushort range)
    {
        var simple = new SimpleSound { NameHash = nameHash, ContainerHash = containerHash, WaveHash = waveHash, WaveSlot = 0 };
        simple.Header.Set(4, 0);
        simple.Header.Set(13, 0);
        simple.Header.Set(14, 0);
        simple.Header.Set(SoundHeader.BitCategory, category);
        simple.Header.Set(SoundHeader.BitVolumeCurveScale, range);
        simple.Header.Set(27, SimpleUnknownBit27);
        return simple;
    }

    /// <summary>DirectionalSound with the header and angles of the reference pack.</summary>
    public static DirectionalSound CreateDirectionalSound(uint nameHash, uint child, uint category)
    {
        var dir = new DirectionalSound
        {
            NameHash = nameHash, ChildSound = child,
            InnerAngle = DirInnerAngle, OuterAngle = DirOuterAngle, RearAttenuation = DirRearAttenuation,
        };
        dir.Header.Set(SoundHeader.BitVolume, 0);
        dir.Header.Set(SoundHeader.BitCategory, category);
        return dir;
    }

    public static string FxManifest(PackProject p)
    {
        string dlc = "dlc_" + p.Pack;
        var sb = new StringBuilder();
        sb.Append("-- erzeugt von ELSPro Sound Studio\n");
        sb.Append("fx_version 'cerulean'\n");
        sb.Append("game 'gta5'\n\n");
        sb.Append("elspro_sound_pack 'yes'\n\n");
        sb.Append("files {\n");
        sb.Append("  'elspro_sounds.lua',\n");
        sb.Append($"  '{dlc}/*.awc',\n");
        sb.Append($"  'data/{p.Pack}_sounds.dat54.rel',\n");
        sb.Append($"  'data/{p.Pack}_sounds.dat54.nametable',\n");
        sb.Append("}\n\n");
        sb.Append($"data_file 'AUDIO_WAVEPACK'  '{dlc}'\n");
        sb.Append($"data_file 'AUDIO_SOUNDDATA' 'data/{p.Pack}_sounds.dat'\n");
        return sb.ToString();
    }

    public static string ElsproSoundsLua(string pack, IEnumerable<string> banks, IEnumerable<BuiltSound> sounds)
    {
        var sb = new StringBuilder();
        sb.Append("-- erzeugt von ELSPro Sound Studio\n");
        sb.Append("return {\n");
        sb.Append("  formatVersion = 1,\n");
        sb.Append($"  pack = {Lua(pack)},\n");
        sb.Append("  banks = {\n");
        foreach (var b in banks) sb.Append($"    {Lua(b)},\n");
        sb.Append("  },\n");
        sb.Append("  sounds = {\n");
        foreach (var s in sounds)
        {
            string key = System.Text.RegularExpressions.Regex.IsMatch(s.Id, "^[a-z_][a-z0-9_]*$") && !Naming.IsLuaKeyword(s.Id) ? s.Id : $"[{Lua(s.Id)}]";
            sb.Append($"    {key} = {{\n");
            sb.Append($"      label = {Lua(s.Label)},\n");
            sb.Append($"      bank = {Lua(s.Bank)},\n");
            sb.Append($"      soundSet = {Lua(s.SoundSet)},\n");
            sb.Append($"      name = {Lua(s.ScriptName)},\n");
            sb.Append($"      kind = {Lua(s.Kind)},\n");
            sb.Append($"      loop = {(s.Loop ? "true" : "false")},\n");
            if (s.LengthMs > 0) sb.Append($"      length = {s.LengthMs},\n");
            sb.Append("    },\n");
        }
        sb.Append("  },\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    /// <summary>Lua string literal in single quotes.</summary>
    public static string Lua(string s)
    {
        var sb = new StringBuilder("'");
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '\'': sb.Append("\\'"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                default:
                    // always three digits: "\9" followed by a digit would otherwise be read as a different escape
                    if (c < 0x20) sb.Append('\\').Append(((int)c).ToString("D3", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('\'').ToString();
    }
}
