namespace SyllamendStudio;

internal sealed partial class Timeline
{
    public static void CheckGain()
    {
        using var timeline = new Timeline();
        timeline.AdjustGain(1);
        Checks.Require(Math.Abs(timeline.DisplayGain - 1.2) < 1e-9, "Waveform zoom step");
        timeline.AdjustGain(-100);
        Checks.Require(timeline.DisplayGain == MinimumGain, "Waveform zoom minimum");
        timeline.AdjustGain(100);
        Checks.Require(timeline.DisplayGain == MaximumGain, "Waveform zoom maximum");
        timeline.SetGain(double.NaN);
        Checks.Require(timeline.DisplayGain == 1, "Invalid display scale");

        var a = new Clip([.5f, .25f, -.5f, .25f, .125f, 0, .125f, 0], 48000, 2);
        var b = new Clip([.25f, .5f, -.25f, .5f, .125f, 0, .125f, 0], 48000, 2);
        var session = new SessionAudio(a, b);
        var full = new View(session, 1, -1, 0, a.Duration, 4, 100, false, true);
        var scales = new double[4];
        var pixels = TrackPainter.Draw(full, CancellationToken.None, scales);
        Checks.Require(scales.SequenceEqual([2d, 4, 4, 2]), "Independent stereo gain badges");
        var smaller = TrackPainter.Draw(full with { Gain = .5 }, CancellationToken.None, scales);
        Checks.Require(scales.SequenceEqual([1d, 2, 2, 1]) && !pixels.SequenceEqual(smaller), "Manual and automatic gain");
        TrackPainter.Draw(full with { AutoScale = false, Gain = 2 }, CancellationToken.None, scales);
        Checks.Require(scales.All(s => s == 2), "Fixed scale across A and B");
        TrackPainter.Draw(full with { Start = a.Duration / 2, Duration = a.Duration / 2 }, CancellationToken.None, scales);
        Checks.Require(scales.SequenceEqual([8d, 1, 8, 1]), "Quiet and silent visible ranges");
        var solo = new double[2];
        TrackPainter.Draw(full with { Channel = 1, Mix = .5f }, CancellationToken.None, solo);
        Checks.Require(solo[0] == 4 && Math.Abs(solo[1] - 1 / .375) < 1e-9, "Audition mix gain");
        TrackPainter.Draw(full with { Audio = new SessionAudio(a) }, CancellationToken.None, scales);
        Checks.Require(scales.SequenceEqual([2d, 4, 0, 0]), "Missing B has no gain badges");
        Checks.Require(a.Samples[0] == .5f && b.Samples[0] == .25f, "Display gain preserves samples");
    }
}
