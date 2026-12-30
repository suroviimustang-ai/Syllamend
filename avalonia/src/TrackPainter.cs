using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NAudio.Dsp;

namespace SyllamendStudio;

internal readonly record struct View(SessionAudio Audio, float Mix, int Channel,
    double Start, double Duration, int Width, int Height, bool Spectrum, bool AutoScale, double Gain = 1)
{
    public int Lanes => Channel < 0 ? Audio.Source.Channels : 1;
    public double Ceiling => Math.Min(12000, Audio.Source.Rate / 2d);
}

internal static class TrackPainter
{
    private const int Bits = 10;
    private const int Size = 1 << Bits;
    private static readonly float[] Hann = Enumerable.Range(0, Size)
        .Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)))).ToArray();
    private static readonly int[] Heat = Palette();

    public static WriteableBitmap Bitmap(View view, int[] pixels)
    {
        var result = new WriteableBitmap(new PixelSize(view.Width, view.Height * 2),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = result.Lock();
        for (int y = 0; y < view.Height * 2; y++)
            Marshal.Copy(pixels, y * view.Width, frame.Address + y * frame.RowBytes, view.Width);
        return result;
    }

    private static int[] Palette()
    {
        int[] stops = [0x0a101c, 0x111e39, 0x233e75, 0x664887, 0xb35078, 0xf07058, 0xffb453, 0xffefb3];
        return Enumerable.Range(0, 256).Select(i =>
        {
            double t = (stops.Length - 1) * i / 255d;
            int j = Math.Min(stops.Length - 2, (int)t);
            return Blend(stops[j], stops[j + 1], t - j);
        }).ToArray();
    }

    private static int Blend(int a, int b, double amount)
    {
        int Part(int shift)
        {
            int x = (a >> shift) & 255, y = (b >> shift) & 255;
            return (int)(x + (y - x) * amount) << shift;
        }
        return unchecked((int)0xff000000) | Part(16) | Part(8) | Part(0);
    }

    public static int[] Draw(View view, CancellationToken token, double[]? displayedGains = null)
    {
        if (displayedGains != null)
        {
            if (displayedGains.Length != 2 * view.Lanes)
                throw new ArgumentException("Expected one scale per lane on A and B.", nameof(displayedGains));
            Array.Clear(displayedGains);
        }
        var pixels = new int[view.Width * view.Height * 2];
        Array.Fill(pixels, unchecked((int)0xff0d151f));
        int tracks = view.Audio.Processed == null ? 1 : 2;
        for (int track = 0; track < tracks; track++)
        {
            for (int lane = 0; lane < view.Lanes; lane++)
            {
                int top = track * view.Height + lane * view.Height / view.Lanes;
                int bottom = track * view.Height + (lane + 1) * view.Height / view.Lanes;
                int channel = view.Channel == -1 ? lane : view.Channel;
                if (view.Spectrum)
                    Spectrum(view, pixels, top, bottom, channel, track == 0 ? 0 : view.Mix, token);
                else
                {
                    double gain = Wave(view, pixels, top, bottom, channel, track, token);
                    if (displayedGains != null)
                        displayedGains[track * view.Lanes + lane] = gain;
                }
            }
        }
        return pixels;
    }

    private static double Wave(View v, int[] pixels, int top, int bottom, int ch, int track, CancellationToken token)
    {
        var source = v.Audio.Source;
        double start = v.Start * source.Rate;
        double step = v.Duration * source.Rate / v.Width;
        float mix = track == 0 ? 0 : v.Mix;
        var low = new float[v.Width];
        var high = new float[v.Width];
        float peak = 0;
        for (int x = 0; x < v.Width; x++)
        {
            token.ThrowIfCancellationRequested();
            int i = Math.Clamp((int)(start + x * step), 0, source.Frames - 1);
            int end = Math.Clamp((int)(start + (x + 1) * step), i + 1, source.Frames);
            for (; i < end; i++)
            {
                float a = v.Audio.Sample(i * source.Channels + ch, mix);
                low[x] = Math.Min(low[x], a);
                high[x] = Math.Max(high[x], a);
            }
            peak = Math.Max(peak, Math.Max(high[x], -low[x]));
        }
        int middle = (top + bottom) / 2;
        // The badge and the pixels use the same visible peak, including the current dry/wet blend.
        double gain = v.AutoScale && peak > 0 ? v.Gain / Math.Max(peak, 1e-7f) : v.Gain;
        double scale = (bottom - top) * .46 * gain;
        int center = track == 0 ? 0x6686ac : 0x2fac9f;
        int edge = track == 0 ? 0xc6dcf4 : 0x93ffdf;
        for (int y = top; y < bottom; y++)
        {
            token.ThrowIfCancellationRequested();
            int ink = Blend(center, edge, Math.Sqrt(Math.Abs(y - middle) * 1.9 / (bottom - top)));
            for (int x = 0; x < v.Width; x++)
            {
                if (y >= middle - high[x] * scale && y <= middle - low[x] * scale)
                    pixels[y * v.Width + x] = y == middle ? Blend(ink, 0x0d151f, .33) : ink;
            }
        }
        return gain;
    }

    private static void Spectrum(View v, int[] pixels, int top, int bottom, int ch, float mix, CancellationToken token)
    {
        var source = v.Audio.Source;
        var block = new Complex[Size];
        var levels = new int[Size / 2];
        for (int x = 0; x < v.Width; x++)
        {
            token.ThrowIfCancellationRequested();
            int first = (int)((v.Start + x * v.Duration / v.Width) * source.Rate) - Size / 2;
            for (int j = 0; j < Size; j++)
            {
                int frame = first + j;
                block[j].X = frame < 0 || frame >= source.Frames ? 0 :
                    v.Audio.Sample(frame * source.Channels + ch, mix) * Hann[j];
                block[j].Y = 0;
            }
            FastFourierTransform.FFT(true, Bits, block);
            for (int j = 0; j < levels.Length; j++)
            {
                float re = block[j].X, im = block[j].Y;
                double db = 10 * Math.Log10(re * re + im * im + 1e-12);
                levels[j] = Math.Clamp((int)((db + 92) * 3.5), 0, 255);
            }
            for (int y = top; y < bottom; y++)
            {
                double f = (bottom - y - .5) * v.Ceiling / (bottom - top);
                int bin = Math.Min(levels.Length - 1, (int)(f * Size / source.Rate));
                pixels[y * v.Width + x] = Heat[levels[bin]];
            }
        }
    }
}
