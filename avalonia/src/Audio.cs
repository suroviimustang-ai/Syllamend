using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace SyllamendStudio;

internal sealed record Clip(float[] Samples, int Rate, int Channels)
{
    public int Frames => Samples.Length / Channels;
    public double Duration => (double)Frames / Rate;

    public Clip Select(int channel)
    {
        if (channel < 0 || Channels == 1)
            return this;
        var mono = new float[Frames];
        for (int i = 0; i < mono.Length; i++)
            mono[i] = Samples[i * Channels + channel];
        return new(mono, Rate, 1);
    }

    public Clip Replace(int channel, Clip clean)
    {
        if (Frames != clean.Frames || Rate != clean.Rate ||
            clean.Channels != (channel < 0 ? Channels : 1))
            throw new InvalidDataException("The processed track does not match the input.");
        if (channel < 0 || Channels == 1)
            return clean;
        var edited = (float[])Samples.Clone();
        for (int i = 0; i < Frames; i++)
            edited[i * Channels + channel] = clean.Samples[i];
        return this with { Samples = edited };
    }
}

internal enum Bus { A, B, Difference }

internal sealed class SessionAudio
{
    public Clip Source { get; }
    public Clip? Processed { get; }
    public string Method { get; }
    public int Target { get; }
    private readonly (double Original, double Cross, double Delta)[] power;

    public SessionAudio(Clip source, Clip? processed = null, string method = "", int target = -1)
    {
        Source = source;
        Processed = processed;
        Target = target;
        Method = method;
        // Store the quadratic RMS of any dry/wet blend for instant audition.
        power = new (double, double, double)[source.Channels + 1];
        if (processed == null)
            return;
        for (int ch = 0; ch < source.Channels; ch++)
        {
            double xx = 0, xd = 0, dd = 0;
            for (int i = ch; i < source.Samples.Length; i += source.Channels)
            {
                double x = source.Samples[i], d = processed.Samples[i] - x;
                xx += x * x;
                xd += x * d;
                dd += d * d;
            }
            power[ch + 1] = (xx, xd, dd);
            power[0].Original += xx;
            power[0].Cross += xd;
            power[0].Delta += dd;
        }
    }

    public (float A, float B) Gains(int channel, float mix)
    {
        var (xx, xd, dd) = power[channel + 1];
        double yy = xx + mix * (2 * xd + mix * dd);
        if (xx <= 1e-12 || yy <= 1e-12)
            return (1, 1);
        double ratio = Math.Sqrt(yy / xx);
        return ((float)Math.Min(1, ratio), (float)Math.Min(1, 1 / ratio));
    }

    public float Sample(int i, float mix)
    {
        float x = Source.Samples[i];
        if (Processed == null || mix == 0)
            return x;
        float y = Processed.Samples[i];
        return mix == 1 ? y : x + mix * (y - x);
    }

    public Clip Mix(float mix)
    {
        if (Processed == null || mix == 0)
            return Source;
        if (mix == 1)
            return Processed;
        var result = new float[Source.Samples.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = Sample(i, mix);
        return Source with { Samples = result };
    }
}

// The worker exchanges C-contiguous little-endian float32 NPY matrices.
internal static partial class Npy
{
    private static readonly byte[] Magic = [0x93, 78, 85, 77, 80, 89, 1, 0];
    [GeneratedRegex(@"'shape': \((\d+), (\d+)\)")]
    private static partial Regex Shape();

    public static Clip Read(string file, int rate)
    {
        using var input = File.OpenRead(file);
        using var reader = new BinaryReader(input);
        if (!reader.ReadBytes(8).SequenceEqual(Magic) || rate is < 8000 or > 384000)
            throw new InvalidDataException("Unexpected audio header.");
        var header = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadUInt16()));
        var match = Shape().Match(header);
        if (!header.Contains("'descr': '<f4'") || !header.Contains("'fortran_order': False") ||
            !match.Success || !int.TryParse(match.Groups[1].Value, out int frames) ||
            !int.TryParse(match.Groups[2].Value, out int channels) || channels is < 1 or > 8 ||
            frames < 1 || (long)frames * channels > 1536L * 1024 * 1024 / 4 ||
            input.Length - input.Position != 4L * frames * channels)
            throw new InvalidDataException("Invalid PCM data from Syllamend.");
        var samples = new float[frames * channels];
        input.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        return new(samples, rate, channels);
    }

    public static void Write(string file, Clip clip)
    {
        using var output = File.Create(file);
        using var writer = new BinaryWriter(output);
        string dict = $"{{'descr': '<f4', 'fortran_order': False, 'shape': ({clip.Frames}, {clip.Channels}), }}";
        int bytes = ((10 + dict.Length + 1 + 63) / 64) * 64 - 10;
        writer.Write(Magic);
        writer.Write((ushort)bytes);
        writer.Write(Encoding.ASCII.GetBytes(dict.PadRight(bytes - 1) + "\n"));
        output.Write(MemoryMarshal.AsBytes(clip.Samples.AsSpan()));
    }
}
