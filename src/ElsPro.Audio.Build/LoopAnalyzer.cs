namespace ElsPro.Audio.Build;

/// <summary>
/// Checks whether a sound loops cleanly: the jump from the last to the first sample must not be much larger
/// than the usual step between neighbouring samples, otherwise the loop point clicks.
/// </summary>
public static class LoopAnalyzer
{
    public sealed record LoopCheck(bool Clicks, double Jump, double TypicalStep, string Message);

    /// <summary>Minimum jump (full scale = 1.0) that counts as a click, regardless of the signal.</summary>
    public const double MinClickJump = 0.02;

    /// <summary>Jump must be this many times larger than the typical step to count as a click.</summary>
    public const double StepFactor = 4.0;

    public static LoopCheck Analyze(ReadOnlySpan<short> s)
    {
        var f = new float[s.Length];
        for (int i = 0; i < s.Length; i++) f[i] = s[i] / 32768f;
        return Analyze(f);
    }

    public static LoopCheck Analyze(ReadOnlySpan<float> s)
    {
        if (s.Length < 4) return new LoopCheck(false, 0, 0, "zu kurz für eine Prüfung");

        // typical step: RMS of neighbour differences (whole signal)
        double sum = 0;
        double maxStep = 0;
        for (int i = 1; i < s.Length; i++)
        {
            double d = s[i] - s[i - 1];
            sum += d * d;
            maxStep = Math.Max(maxStep, Math.Abs(d));
        }
        double typical = Math.Sqrt(sum / (s.Length - 1));

        double jump = Math.Abs(s[0] - s[^1]);
        // also compare the slope across the seam with the slope just before it (kink)
        double slopeBefore = s[^1] - s[^2];
        double slopeAcross = s[0] - s[^1];
        double kink = Math.Abs(slopeAcross - slopeBefore);

        double threshold = Math.Max(MinClickJump, StepFactor * typical);
        bool clicks = jump > threshold || kink > Math.Max(MinClickJump, StepFactor * 2 * typical);
        string msg = clicks
            ? $"Schleife klickt vermutlich: Sprung am Übergang {jump:P1} (üblich {typical:P2}). Schnittpunkt auf Nulldurchgang legen."
            : $"Übergang sauber (Sprung {jump:P2}, üblich {typical:P2}).";
        return new LoopCheck(clicks, jump, typical, msg);
    }
}
