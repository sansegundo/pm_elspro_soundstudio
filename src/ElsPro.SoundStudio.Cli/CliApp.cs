using ElsPro.Audio.Build;
using ElsPro.Audio.Formats;
using ElsPro.Audio.Formats.Awc;
using ElsPro.Audio.Formats.Rel;

namespace ElsPro.SoundStudio.Cli;

/// <summary>Command line: <c>soundstudio build pack.elsproj [-o out]</c>, <c>soundstudio info &lt;file.awc|file.rel&gt;</c>.</summary>
public static class CliApp
{
    public const string Usage =
        "ELSPro Sound Studio CLI\n" +
        "\n" +
        "  soundstudio build <pack.elsproj> [-o <ausgabeordner>]\n" +
        "      Baut das Pack. Die Resource landet in <ausgabeordner>/<pack>/\n" +
        "      (Standard für <ausgabeordner>: 'build' neben der Projektdatei).\n" +
        "  soundstudio info <datei.awc | datei.dat54.rel>\n" +
        "      Zeigt den Inhalt einer AWC- oder REL-Datei.\n";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
            {
                stdout.Write(Usage);
                return args.Length == 0 ? 1 : 0;
            }
            return args[0] switch
            {
                "build" => Build(args[1..], stdout, stderr),
                "info" => Info(args[1..], stdout, stderr),
                _ => Fail(stderr, $"Unbekannter Befehl '{args[0]}'.\n\n{Usage}"),
            };
        }
        catch (BuildException e)
        {
            stderr.WriteLine("Build fehlgeschlagen:");
            foreach (var err in e.Errors) stderr.WriteLine("  - " + err);
            return 2;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or System.Text.Json.JsonException)
        {
            stderr.WriteLine("Fehler: " + e.Message);
            return 2;
        }
    }

    private static int Build(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? project = null, output = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "-o" or "--output")
            {
                if (++i >= args.Length) return Fail(stderr, "-o braucht einen Ordner.");
                output = args[i];
            }
            else if (project == null) project = args[i];
            else return Fail(stderr, $"Unerwartetes Argument '{args[i]}'.");
        }
        if (project == null) return Fail(stderr, "Projektdatei fehlt.\n\n" + Usage);
        if (!File.Exists(project)) return Fail(stderr, $"Projektdatei nicht gefunden: {project}");

        var p = PackProject.Load(project);
        output ??= Path.Combine(p.BaseDirectory, "build");
        var result = new PackBuilder(stdout.WriteLine).Build(p, Path.GetFullPath(output));
        stdout.WriteLine($"Resource: {result.OutputDirectory}");
        return 0;
    }

    private static int Info(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length != 1) return Fail(stderr, "info braucht genau eine Datei.");
        var path = args[0];
        if (path.EndsWith(".awc", StringComparison.OrdinalIgnoreCase))
        {
            var awc = AwcFile.Read(path);
            stdout.WriteLine($"AWC {Path.GetFileName(path)}: Version {awc.Version}, Flags 0x{awc.Flags:X4}, {awc.Streams.Count} Stream(s)");
            foreach (var s in awc.Streams)
            {
                var f = s.Format;
                stdout.WriteLine(f == null
                    ? $"  0x{s.Id:X8}: {string.Join(", ", s.Chunks)}"
                    : $"  0x{s.Id:X8}: {f.Samples} Samples, {f.SampleRate} Hz, Codec {f.Codec}, Headroom {f.Headroom}, Loop {(f.Loops ? f.LoopPoint.ToString() : "nein")}, Chunks {string.Join(", ", s.Chunks)}");
            }
            return 0;
        }
        if (path.EndsWith(".rel", StringComparison.OrdinalIgnoreCase))
        {
            var rel = RelFile.Read(path);
            var ntPath = Path.ChangeExtension(path, ".nametable");
            var names = File.Exists(ntPath)
                ? Nametable.Read(ntPath).Names.Where(n => n.Length > 0).GroupBy(Joaat.Hash).ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<uint, string>();
            string N(uint h) => names.TryGetValue(h, out var n) ? n : $"0x{h:X8}";
            stdout.WriteLine($"REL {Path.GetFileName(path)}: Typ {rel.FileType}, Version {rel.Version}, {rel.Items.Count} Einträge");
            foreach (var c in rel.WaveContainers) stdout.WriteLine($"  Bank {c}");
            foreach (var it in rel.Items)
            {
                switch (it)
                {
                    case SoundSet s:
                        stdout.WriteLine($"  SoundSet {N(s.NameHash)}");
                        foreach (var e in s.Entries) stdout.WriteLine($"    0x{e.ScriptNameHash:X8} -> {N(e.SoundHash)}");
                        break;
                    case DirectionalSound d:
                        stdout.WriteLine($"  DirectionalSound {N(d.NameHash)} -> {N(d.ChildSound)} (Winkel {d.InnerAngle}/{d.OuterAngle}, hinten {d.RearAttenuation} dB)");
                        break;
                    case SimpleSound s:
                        stdout.WriteLine($"  SimpleSound {N(s.NameHash)}: Container 0x{s.ContainerHash:X8}, Wave 0x{s.WaveHash:X8}");
                        break;
                    default:
                        stdout.WriteLine($"  Typ 0x{it.Type:X2} {N(it.NameHash)} (Rohdaten)");
                        break;
                }
            }
            return 0;
        }
        return Fail(stderr, "Nur .awc und .rel werden unterstützt.");
    }

    private static int Fail(TextWriter stderr, string msg)
    {
        stderr.WriteLine(msg);
        return 1;
    }
}
