using NAudio.Wave;

namespace ElsPro.Audio.Build.Tests;

/// <summary>Generates test WAV files (no third-party sounds needed).</summary>
public static class TestWaves
{
    /// <summary>Mono 16-bit sine sweep that ends exactly where it started (clean loop).</summary>
    public static short[] LoopingSweep(int rate, double seconds, double f0, double f1)
    {
        int n = (int)(rate * seconds);
        var s = new short[n];
        // linear sweep up and back down, phase accumulated and forced to a full number of cycles
        var freq = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / n;
            freq[i] = t < 0.5 ? f0 + (f1 - f0) * 2 * t : f1 - (f1 - f0) * 2 * (t - 0.5);
        }
        double total = freq.Sum() / rate;
        double scale = Math.Round(total) / total;
        double phase = 0;
        for (int i = 0; i < n; i++)
        {
            s[i] = (short)Math.Round(Math.Sin(2 * Math.PI * phase) * 16000);
            phase += freq[i] * scale / rate;
        }
        return s;
    }

    public static void WriteMono16(string path, int rate, short[] samples)
    {
        using var w = new WaveFileWriter(path, new WaveFormat(rate, 16, 1));
        w.WriteSamples(samples, 0, samples.Length);
    }

    /// <summary>Stereo file (different content left/right), 16 bit.</summary>
    public static void WriteStereo(string path, int rate, double seconds, double freq)
    {
        using var w = new WaveFileWriter(path, new WaveFormat(rate, 16, 2));
        int n = (int)(rate * seconds);
        for (int i = 0; i < n; i++)
        {
            float l = (float)(Math.Sin(2 * Math.PI * freq * i / rate) * 0.5);
            float r = (float)(Math.Sin(2 * Math.PI * freq * 1.5 * i / rate) * 0.25);
            w.WriteSample(l);
            w.WriteSample(r);
        }
    }

    /// <summary>Mono with a hard jump at the loop seam (square-ish DC step).</summary>
    public static short[] ClickingLoop(int rate, double seconds)
    {
        int n = (int)(rate * seconds);
        var s = new short[n];
        for (int i = 0; i < n; i++) s[i] = (short)(Math.Sin(2 * Math.PI * 440.3 * i / rate) * 12000 + 8000.0 * i / n);
        return s;
    }
}
