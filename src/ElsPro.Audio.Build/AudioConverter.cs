using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ElsPro.Audio.Build;

/// <summary>Converts WAV files to mono 16-bit PCM at a fixed sample rate (NAudio).</summary>
public static class AudioConverter
{
    public sealed record Result(short[] Samples, int SourceRate, int SourceChannels, int SourceBits, bool Clipped);

    /// <summary>Reads a WAV file as mono float samples at <paramref name="targetRate"/>.</summary>
    public static (float[] Samples, WaveFormat Source) ReadMono(string path, int targetRate)
    {
        using var reader = new WaveFileReader(path);
        var source = reader.WaveFormat;
        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels == 2) sp = new StereoToMonoSampleProvider(sp) { LeftVolume = 0.5f, RightVolume = 0.5f };
        else if (sp.WaveFormat.Channels > 2) sp = new DownmixToMono(sp);
        if (sp.WaveFormat.SampleRate != targetRate) sp = new WdlResamplingSampleProvider(sp, targetRate);

        var all = new List<float>((int)Math.Min(int.MaxValue / 2, reader.SampleCount + 1024));
        var buf = new float[16384];
        int n;
        while ((n = sp.Read(buf, 0, buf.Length)) > 0)
            for (int i = 0; i < n; i++) all.Add(buf[i]);
        return (all.ToArray(), source);
    }

    /// <summary>Reads, converts and applies <paramref name="gainDb"/>; returns 16-bit samples.</summary>
    public static Result Convert(string path, int targetRate, double gainDb)
    {
        var (f, src) = ReadMono(path, targetRate);
        float gain = (float)Math.Pow(10, gainDb / 20.0);
        var s = new short[f.Length];
        bool clipped = false;
        for (int i = 0; i < f.Length; i++)
        {
            double v = Math.Round(f[i] * gain * 32768.0);
            if (v > 32767) { v = 32767; clipped = true; }
            else if (v < -32768) { v = -32768; clipped = true; }
            s[i] = (short)v;
        }
        return new Result(s, src.SampleRate, src.Channels, src.BitsPerSample, clipped);
    }

    /// <summary>Averages any number of channels to mono.</summary>
    private sealed class DownmixToMono : ISampleProvider
    {
        private readonly ISampleProvider _src;
        private readonly int _ch;
        private float[] _buf = Array.Empty<float>();

        public DownmixToMono(ISampleProvider src)
        {
            _src = src;
            _ch = src.WaveFormat.Channels;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int need = count * _ch;
            if (_buf.Length < need) _buf = new float[need];
            int got = _src.Read(_buf, 0, need);
            int frames = got / _ch;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0;
                for (int c = 0; c < _ch; c++) sum += _buf[i * _ch + c];
                buffer[offset + i] = sum / _ch;
            }
            return frames;
        }
    }
}
