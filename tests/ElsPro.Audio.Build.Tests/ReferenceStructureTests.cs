using System.Runtime.CompilerServices;
using ElsPro.Audio.Formats.Rel;

namespace ElsPro.Audio.Build.Tests;

/// <summary>
/// The items our builder writes must have exactly the structure of the reference pack (NL-serversirens):
/// same header masks, same field values, only the hashes differ.
/// </summary>
public class ReferenceStructureTests
{
    private static string RelPath([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here))!, "fixtures", "nl-serversirens", "data", "serversideaudio_sounds.dat54.rel");

    public sealed class RefFactAttribute : FactAttribute
    {
        public RefFactAttribute()
        {
            if (!File.Exists(RelPath())) Skip = "Referenzdateien fehlen: tests/fetch-fixtures.ps1 ausführen (lädt NL-serversirens nach tests/fixtures/).";
        }
    }

    [RefFact]
    public void GeneratedItems_MatchReferenceItemsByteForByte()
    {
        var rel = RelFile.Read(RelPath());
        foreach (var s in rel.Items.OfType<SimpleSound>())
        {
            var ours = PackBuilder.CreateSimpleSound(s.NameHash, s.ContainerHash, s.WaveHash, s.Header.Get(SoundHeader.BitCategory), 300);
            Assert.Equal(s.ToBytes(), ours.ToBytes());
        }
        foreach (var d in rel.Items.OfType<DirectionalSound>())
        {
            var ours = PackBuilder.CreateDirectionalSound(d.NameHash, d.ChildSound, d.Header.Get(SoundHeader.BitCategory));
            Assert.Equal(d.ToBytes(), ours.ToBytes());
        }
        Assert.Equal(PackBuilder.RelVersion, rel.Version);
        Assert.All(rel.Items.OfType<SoundSet>(), s => Assert.Equal(0xAAAAAAAAu, s.Flags));
    }
}
