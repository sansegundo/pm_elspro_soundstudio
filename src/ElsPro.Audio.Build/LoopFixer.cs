namespace ElsPro.Audio.Build;

/// <summary>
/// Makes a loop seamless without touching the source WAV: the end of the sound is cross-faded into its
/// beginning. Before fading, the cut at the end is moved by up to <see cref="MaxTrimMs"/> to the position
/// where the end matches the beginning best (same phase), so tonal sounds do not lose volume in the fade.
/// </summary>
/// <remarks>
/// Result: <c>s[N .. e-N)</c> followed by the fade from <c>s[e-N .. e)</c> into <c>s[0 .. N)</c>.
/// The fade ends on (almost) <c>s[N-1]</c>, and the loop restarts with <c>s[N]</c>, so the seam is a
/// step that already existed in the original. The sound becomes <c>n - e + N</c> samples shorter.
/// </remarks>
public static class LoopFixer
{
    /// <summary>Fade length that the "fix" button sets.</summary>
    public const int DefaultFadeMs = 30;

    /// <summary>Upper limit for the fade length in the project file.</summary>
    public const int MaxFadeMs = 2000;

    /// <summary>How far the end cut may move to find the best matching phase (covers periods down to 40 Hz).</summary>
    public const int MaxTrimMs = 25;

    /// <summary>Applies the cross-fade; returns <paramref name="s"/> unchanged for <paramref name="fadeMs"/> ≤ 0 or very short sounds.</summary>
    public static short[] Apply(short[] s, int sampleRate, int fadeMs)
    {
        int n = s.Length;
        if (fadeMs <= 0 || n < 16) return s;
        int fade = Math.Min((int)((long)fadeMs * sampleRate / 1000), n / 4);
        if (fade < 2) return s;
        int maxTrim = Math.Min(MaxTrimMs * sampleRate / 1000, n / 4);

        int end = BestEnd(s, fade, maxTrim);
        var o = new short[end - fade];
        int body = end - 2 * fade;
        Array.Copy(s, fade, o, 0, body);
        for (int j = 0; j < fade; j++)
        {
            double w = 0.5 - 0.5 * Math.Cos(Math.PI * (j + 0.5) / fade); // raised cosine 0 → 1
            double v = s[end - fade + j] * (1 - w) + s[j] * w;
            o[body + j] = (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);
        }
        return o;
    }

    /// <summary>End position in [n-maxTrim, n] whose last <paramref name="fade"/> samples correlate best with the first ones.</summary>
    private static int BestEnd(short[] s, int fade, int maxTrim)
    {
        int n = s.Length;
        double headEnergy = 0;
        for (int i = 0; i < fade; i++) headEnergy += (double)s[i] * s[i];

        int best = n;
        double bestScore = double.NegativeInfinity;
        for (int end = n; end >= n - maxTrim; end--)
        {
            int start = end - fade;
            double dot = 0, tailEnergy = 0;
            for (int i = 0; i < fade; i++)
            {
                double t = s[start + i];
                dot += t * s[i];
                tailEnergy += t * t;
            }
            double denom = Math.Sqrt(headEnergy * tailEnergy);
            double score = denom < 1e-9 ? 1.0 : dot / denom; // silence fades cleanly anyway
            if (score > bestScore + 1e-9) { bestScore = score; best = end; } // ties: keep the longer sound
        }
        return best;
    }
}
