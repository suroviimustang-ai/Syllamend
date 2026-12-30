using System.Diagnostics;
using Avalonia.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SyllamendStudio;

internal sealed record MonitorMix(SessionAudio Audio, Bus Bus, int Channel, float Mix, bool Match)
{
    private readonly (float A, float B) gains = Match ? Audio.Gains(Channel, Mix) : (1, 1);

    public float Read(int index)
    {
        float a = Audio.Source.Samples[index];
        return Bus switch
        {
            Bus.A => a * gains.A,
            Bus.B => Audio.Sample(index, Mix) * gains.B,
            _ => a - Audio.Sample(index, Mix)
        };
    }
}

// Only this immutable monitor snapshot crosses the audio-thread boundary.
// Processing, live comparisons and channel changes never tear down playback.
internal sealed class PreviewStream(MonitorMix mix, int first, int end, int position) : ISampleProvider
{
    public volatile MonitorMix Current = mix;
    public volatile bool Repeat;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mix.Audio.Source.Rate, 2);

    public int Read(float[] buffer, int offset, int count)
    {
        var state = Current;
        int channels = state.Audio.Source.Channels;
        int used = 0;
        while (used + 2 <= count)
        {
            if (position >= end)
            {
                if (!Repeat || end <= first)
                    break;
                position = first;
            }
            int i = position++ * channels;
            if (state.Channel >= 0 || channels == 1)
            {
                float v = state.Read(i + Math.Max(0, state.Channel));
                buffer[offset + used++] = v;
                buffer[offset + used++] = v;
            }
            else
            {
                float l = 0, r = 0;
                for (int ch = 0; ch < channels; ch += 2)
                {
                    l += state.Read(i + ch);
                    if (ch + 1 < channels)
                        r += state.Read(i + ch + 1);
                }
                buffer[offset + used++] = l / ((channels + 1) / 2);
                buffer[offset + used++] = r / (channels / 2);
            }
        }
        return used;
    }
}

internal sealed class Transport : IDisposable
{
    private WaveOutEvent? device;
    private PreviewStream? stream;
    private readonly Stopwatch time = new();
    private double start, end, anchor;
    private bool repeat;
    public event Action<Exception?>? Finished;
    public bool Playing => time.IsRunning;
    public bool Repeat
    {
        get => repeat;
        set
        {
            anchor = Position;
            if (Playing)
                time.Restart();
            if (stream != null)
                stream.Repeat = value;
            repeat = value;
        }
    }

    public double Position
    {
        get
        {
            double t = anchor + time.Elapsed.TotalSeconds;
            return repeat && end > start && t >= end ? start + (t - start) % (end - start) : Math.Min(end, t);
        }
    }

    public void Update(MonitorMix mix)
    {
        if (stream != null)
            stream.Current = mix;
    }

    public void Play(MonitorMix mix, double from, double to, double at)
    {
        Dispose();
        var clip = mix.Audio.Source;
        int first = Math.Clamp((int)Math.Round(from * clip.Rate), 0, clip.Frames - 1);
        int last = Math.Clamp((int)Math.Round(to * clip.Rate), first + 1, clip.Frames);
        int pos = (int)Math.Round(at * clip.Rate);
        if (pos < first || pos >= last)
            pos = first;
        start = from;
        end = to;
        anchor = (double)pos / clip.Rate;
        stream = new PreviewStream(mix, first, last, pos) { Repeat = Repeat };
        var player = new WaveOutEvent { DesiredLatency = 80, NumberOfBuffers = 3 };
        device = player;
        try
        {
            ISampleProvider preview = clip.Rate == 48000 ? stream : new WdlResamplingSampleProvider(stream, 48000);
            player.Init(new SampleToWaveProvider16(preview));
            player.PlaybackStopped += (_, e) => Dispatcher.UIThread.Post(() =>
            {
                if (device != player)
                    return;
                Dispose();
                Finished?.Invoke(e.Exception);
            });
            player.Play();
            time.Restart();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        time.Reset();
        var output = device;
        device = null;
        stream = null;
        output?.Dispose();
    }
}
