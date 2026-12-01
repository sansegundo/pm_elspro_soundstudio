namespace ElsPro.Audio.Build;

/// <summary>
/// Checks whether a sound loops cleanly. At the seam (last sample → first sample) neither the step nor the
/// change of slope may be clearly larger than anywhere near the seam; otherwise the loop point clicks.
/// </summary>
public static class LoopAnalyzer
{
    public sealed record LoopCheck(bool Clicks, double Jump, double LocalMaxStep, string Message);

    /// <summary>Jumps below this (full scale = 1.0) never count as a click.</summary>
    public const double MinClickJump = 0.02;

    /// <summary>Samples on each side of the seam used as comparison.</summary>
    public const int Window = 512;

    public static LoopCheck Analyze(ReadOnlySpan<short> s)
    {
        var f = new float[s.Length];
        for (int i = 0; i < s.Length; i++) f[i] = s[i] / 32768f;
        return Analyze(f);
    }

    public static LoopCheck Analyze(ReadOnlySpan<float> s)
    {
        int n = s.Length;
        if (n < 8) return new LoopCheck(false, 0, 0, "zu kurz für eine Prüfung");
        int w = Math.Max(3, Math.Min(Window, n / 4));

        double maxStep = 0, maxCurve = 0;
        void Scan(ReadOnlySpan<float> x, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                if (i >= 1) maxStep = Math.Max(maxStep, Math.Abs(x[i] - x[i - 1]));
                if (i >= 2) maxCurve = Math.Max(maxCurve, Math.Abs(x[i] - 2 * x[i - 1] + x[i - 2]));
            }
        }
        Scan(s, 0, w);
        Scan(s, n - w, n);

        double jump = Math.Abs(s[0] - s[n - 1]);
        double kink = Math.Abs(s[0] - 2 * s[n - 1] + s[n - 2]);

        bool clicks = jump > Math.Max(MinClickJump, 1.5 * maxStep)
                      || kink > Math.Max(MinClickJump, 2.0 * maxCurve);
        string msg = clicks
            ? $"Schleife klickt vermutlich: Sprung am Übergang {jump:P1}, sonst höchstens {maxStep:P1}. Loop-Überblendung setzen (\"Beheben\") oder Schnitt auf Nulldurchgang/gleiche Phase legen."
            : $"Übergang sauber (Sprung {jump:P1}, sonst bis {maxStep:P1}).";
        return new LoopCheck(clicks, jump, maxStep, msg);
    }
}
