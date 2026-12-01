using System.IO;
using NAudio.Wave;

namespace ElsPro.SoundStudio;

/// <summary>Plays converted 16-bit mono samples, optionally as an endless loop (NAudio WaveOutEvent).</summary>
public sealed class PreviewPlayer : IDisposable
{
    private WaveOutEvent? _out;

    public void Play(short[] samples, int sampleRate, bool loop)
    {
        Stop();
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        var stream = new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(sampleRate, 16, 1));
        _out = new WaveOutEvent();
        _out.Init(loop ? new LoopStream(stream) : stream);
        _out.Play();
    }

    public void Stop()
    {
        if (_out == null) return;
        _out.Stop();
        _out.Dispose();
        _out = null;
    }

    public void Dispose() => Stop();

    /// <summary>Restarts the source at its end, so the loop seam can be heard as in the game.</summary>
    private sealed class LoopStream : WaveStream
    {
        private readonly WaveStream _src;
        public LoopStream(WaveStream src) => _src = src;
        public override WaveFormat WaveFormat => _src.WaveFormat;
        public override long Length => long.MaxValue / 2;
        public override long Position { get => _src.Position; set => _src.Position = value; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = _src.Read(buffer, offset + total, count - total);
                if (n == 0)
                {
                    if (_src.Length == 0) break;
                    _src.Position = 0;
                }
                total += n;
            }
            return total;
        }
    }
}
