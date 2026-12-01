using System.Runtime.CompilerServices;

namespace ElsPro.Audio.Formats.Tests;

/// <summary>
/// Locates the reference files from NL-serversirens (downloaded by tests/fetch-fixtures.ps1).
/// Tests that need them are skipped with a clear message if they are missing.
/// </summary>
public static class Fixtures
{
    public const string SkipMessage =
        "Referenzdateien fehlen: tests/fetch-fixtures.ps1 ausführen (lädt NL-serversirens nach tests/fixtures/).";

    public static string Root { get; } = Path.Combine(FindTestsDir(), "fixtures", "nl-serversirens");

    public static string AwcDir => Path.Combine(Root, "dlc_serversideaudio");
    public static string RelPath => Path.Combine(Root, "data", "serversideaudio_sounds.dat54.rel");
    public static string NametablePath => Path.Combine(Root, "data", "serversideaudio_sounds.dat54.nametable");

    public static bool Available => Directory.Exists(AwcDir) && File.Exists(RelPath) && File.Exists(NametablePath);

    public static string[] AwcFiles => Available
        ? Directory.GetFiles(AwcDir, "*.awc").OrderBy(f => f, StringComparer.Ordinal).ToArray()
        : Array.Empty<string>();

    private static string FindTestsDir([CallerFilePath] string here = "")
    {
        // tests/ElsPro.Audio.Formats.Tests/Fixtures.cs -> tests/
        var dir = Path.GetDirectoryName(Path.GetDirectoryName(here));
        if (dir != null && Directory.Exists(dir)) return dir;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fetch-fixtures.ps1"))) d = d.Parent;
        return d?.FullName ?? AppContext.BaseDirectory;
    }
}

/// <summary>[Fact] that is skipped when the reference files are missing.</summary>
public sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute()
    {
        if (!Fixtures.Available) Skip = Fixtures.SkipMessage;
    }
}
