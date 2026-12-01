namespace ElsPro.Audio.Formats;

/// <summary>
/// Bob Jenkins' "one-at-a-time" hash, as used by GTA V for names ("joaat").
/// Input is lower-cased (ASCII) before hashing, like the game does for audio names.
/// </summary>
public static class Joaat
{
    public static uint Hash(string text)
    {
        uint h = 0;
        foreach (char ch in text)
        {
            char c = ch is >= 'A' and <= 'Z' ? (char)(ch + 32) : ch;
            h += (byte)c;
            h += h << 10;
            h ^= h >> 6;
        }
        h += h << 3;
        h ^= h >> 11;
        h += h << 15;
        return h;
    }

    /// <summary>Wave IDs inside an AWC only keep the lower 29 bits of the hash.</summary>
    public static uint WaveId(string name) => Hash(name) & 0x1FFFFFFF;
}
