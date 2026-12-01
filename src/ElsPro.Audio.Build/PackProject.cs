using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ElsPro.Audio.Build;

/// <summary>
/// A sound pack project (<c>pack.elsproj</c>, JSON). WAV paths are relative to the project file.
/// </summary>
public sealed class PackProject
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Conservative default limit for one AWC (bytes); the real wave slot limit is still unknown.</summary>
    public const int DefaultMaxContainerBytes = 1_536 * 1024;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    /// <summary>Resource name of the pack, e.g. <c>pm_elspro_sounds_de</c>.</summary>
    public string Pack { get; set; } = "pm_elspro_sounds_de";

    /// <summary>Prefix for SoundSet and ScriptNames, e.g. <c>elspro_de</c>. Empty: derived from <see cref="Pack"/>.</summary>
    public string? Prefix { get; set; }

    /// <summary>Target sample rate of all waves (Hz).</summary>
    public int SampleRate { get; set; } = 44100;

    /// <summary>Upper limit for one AWC file in bytes; larger groups are split.</summary>
    public int MaxContainerBytes { get; set; } = DefaultMaxContainerBytes;

    /// <summary>Audio category of all sounds (hash name), as in the reference.</summary>
    public string Category { get; set; } = "vehicles_sirens";

    public List<SoundGroup> Groups { get; set; } = new();

    [JsonIgnore] public string? FilePath { get; set; }
    [JsonIgnore] public string BaseDirectory => FilePath != null ? Path.GetDirectoryName(Path.GetFullPath(FilePath))! : Directory.GetCurrentDirectory();

    [JsonIgnore] public string EffectivePrefix => string.IsNullOrWhiteSpace(Prefix) ? Naming.DerivePrefix(Pack) : Prefix!;

    public string ResolvePath(string relative) => Path.GetFullPath(Path.Combine(BaseDirectory, relative));

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static PackProject Load(string path)
    {
        var p = JsonSerializer.Deserialize<PackProject>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("Leere Projektdatei.");
        if (p.FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException($"Projektformat {p.FormatVersion} wird nicht unterstützt (erwartet {CurrentFormatVersion}).");
        p.FilePath = Path.GetFullPath(path);
        return p;
    }

    public void Save(string path)
    {
        var full = Path.GetFullPath(path);
        // keep WAV paths relative to the (possibly new) project location
        var newBaseDir = Path.GetDirectoryName(full)!;
        var oldBase = FilePath != null ? BaseDirectory : newBaseDir; // new project: paths are already relative to the target
        var newBase = Path.GetDirectoryName(full)!;
        foreach (var s in Groups.SelectMany(g => g.Sounds))
            if (!string.IsNullOrEmpty(s.File))
                s.File = Path.GetRelativePath(newBase, Path.GetFullPath(Path.Combine(oldBase, s.File))).Replace('\\', '/');
        FilePath = full;
        File.WriteAllText(full, JsonSerializer.Serialize(this, JsonOptions));
    }

    /// <summary>Checks names and settings; returns a list of errors (empty = ok).</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!Naming.IsValidId(Pack)) errors.Add($"Pack-Name '{Pack}' ungültig (erlaubt: a-z, 0-9, _).");
        if (!Naming.IsValidId(EffectivePrefix)) errors.Add($"Präfix '{EffectivePrefix}' ungültig (erlaubt: a-z, 0-9, _).");
        if (SampleRate is < 8000 or > 48000) errors.Add($"Samplerate {SampleRate} außerhalb 8000..48000.");
        if (MaxContainerBytes < 64 * 1024) errors.Add("Maximale Containergröße muss mindestens 64 KiB sein.");
        if (Groups.Count == 0) errors.Add("Das Pack enthält keine Gruppe.");

        var groupIds = new HashSet<string>();
        var soundIds = new HashSet<string>();
        foreach (var g in Groups)
        {
            if (!Naming.IsValidId(g.Id)) errors.Add($"Gruppen-ID '{g.Id}' ungültig (erlaubt: a-z, 0-9, _).");
            if (!groupIds.Add(g.Id)) errors.Add($"Gruppen-ID '{g.Id}' ist doppelt.");
            if (g.Sounds.Count == 0) errors.Add($"Gruppe '{g.Id}' enthält keinen Ton.");
            foreach (var s in g.Sounds)
            {
                if (!Naming.IsValidId(s.Id)) errors.Add($"Ton-ID '{s.Id}' ungültig (erlaubt: a-z, 0-9, _).");
                if (!soundIds.Add(s.Id)) errors.Add($"Ton-ID '{s.Id}' ist doppelt (Ton-IDs müssen im Pack eindeutig sein).");
                if (string.IsNullOrWhiteSpace(s.File)) errors.Add($"Ton '{s.Id}': keine WAV-Datei.");
                else if (!File.Exists(ResolvePath(s.File))) errors.Add($"Ton '{s.Id}': Datei nicht gefunden: {ResolvePath(s.File)}");
                if (s.VolumeDb is < -60 or > 12) errors.Add($"Ton '{s.Id}': Lautstärke {s.VolumeDb} dB außerhalb -60..+12.");
                if (s.Range is < 1 or > 65535) errors.Add($"Ton '{s.Id}': Reichweite {s.Range} außerhalb 1..65535.");
                if (s.LoopCrossfadeMs is < 0 or > LoopFixer.MaxFadeMs) errors.Add($"Ton '{s.Id}': Loop-Überblendung {s.LoopCrossfadeMs} ms außerhalb 0..{LoopFixer.MaxFadeMs}.");
            }
        }
        return errors;
    }
}

public sealed class SoundGroup
{
    /// <summary>ID of the group, becomes the AWC/bank name (e.g. <c>polizei</c>).</summary>
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public List<SoundEntry> Sounds { get; set; } = new();
}

public enum SoundKind { Siren, Horn, Rumbler, Other }

public sealed class SoundEntry
{
    /// <summary>Sound ID (key in elspro_sounds.lua), unique over the pack, [a-z0-9_].</summary>
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";

    /// <summary>WAV path relative to the project file.</summary>
    public string File { get; set; } = "";

    public SoundKind Kind { get; set; } = SoundKind.Siren;
    public bool Loop { get; set; } = true;

    /// <summary>
    /// Loop cross-fade in ms applied at build time (0 = off, only used when <see cref="Loop"/> is set);
    /// see <see cref="LoopFixer"/>. The source WAV stays unchanged.
    /// </summary>
    public int LoopCrossfadeMs { get; set; }

    /// <summary>Gain in dB applied to the samples at build time (negative = more headroom).</summary>
    public double VolumeDb { get; set; }

    /// <summary>Distance scaling written to the SimpleSound (1/100; reference value 300).</summary>
    public int Range { get; set; } = 300;
}

public static class Naming
{
    private static readonly Regex IdRegex = new("^[a-z0-9_]+$", RegexOptions.Compiled);

    public static bool IsValidId(string? s) => !string.IsNullOrEmpty(s) && IdRegex.IsMatch(s) && s.Length <= 48;

    /// <summary>The 22 reserved words of Lua 5.4; they cannot be used as bare table keys.</summary>
    public static readonly IReadOnlySet<string> LuaKeywords = new HashSet<string>(StringComparer.Ordinal)
    {
        "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto", "if",
        "in", "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while",
    };

    public static bool IsLuaKeyword(string s) => LuaKeywords.Contains(s);

    /// <summary>Turns any text (e.g. a file name) into a valid ID.</summary>
    public static string Sanitize(string text)
    {
        var s = text.Trim().ToLowerInvariant()
            .Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        s = Regex.Replace(s, "[^a-z0-9_]+", "_").Trim('_');
        s = Regex.Replace(s, "_{2,}", "_");
        if (s.Length > 48) s = s[..48].TrimEnd('_');
        return s.Length == 0 ? "sound" : s;
    }

    /// <summary>Makes <paramref name="id"/> unique by appending _2, _3, ...</summary>
    public static string MakeUnique(string id, ICollection<string> taken)
    {
        if (!taken.Contains(id)) return id;
        for (int i = 2; ; i++)
        {
            var c = $"{id}_{i}";
            if (!taken.Contains(c)) return c;
        }
    }

    /// <summary><c>pm_elspro_sounds_de</c> → <c>elspro_de</c>.</summary>
    public static string DerivePrefix(string pack)
    {
        var p = pack.StartsWith("pm_") ? pack[3..] : pack;
        p = p.Replace("_sounds_", "_").Replace("_sounds", "");
        return p.Length == 0 ? "elspro" : p;
    }
}
