using System.Text.Json;

namespace SyllamendStudio;

internal static class Checks
{
    public static void Monitoring()
    {
        var source = new Clip([.5f, -.25f, .125f, -.5f], 48000, 2);
        var clean = new Clip([.25f, -.125f, .0625f, -.25f], 48000, 2);
        var audio = new SessionAudio(source, clean);
        var stream = new PreviewStream(new MonitorMix(audio, Bus.A, -1, 1, false), 0, 2, 0) { Repeat = true };
        var frame = new float[2];
        void Expect(float left, float right)
        {
            Require(stream.Read(frame, 0, 2) == 2 && frame[0] == left && frame[1] == right, "Monitor routing");
        }
        Expect(.5f, -.25f);
        stream.Current = new MonitorMix(audio, Bus.B, 0, 1, false);
        Expect(.0625f, .0625f);
        stream.Current = new MonitorMix(audio, Bus.Difference, 1, .5f, true);
        Expect(-.0625f, -.0625f);
        stream.Current = new MonitorMix(audio, Bus.A, -1, 1, true);
        Expect(.0625f, -.25f);
        Require(audio.Mix(.5f).Samples[0] == .375f, "Dry/wet blend");
        var view = new View(audio, 1, -1, 0, source.Duration, 2, 100, false, true);
        var scaled = TrackPainter.Draw(view, CancellationToken.None);
        var fixedScale = TrackPainter.Draw(view with { AutoScale = false }, CancellationToken.None);
        Require(!scaled.SequenceEqual(fixedScale) && audio.Mix(.5f).Samples[0] == .375f, "Display scale only");
    }

    public static void Require(bool ok, string message)
    {
        if (!ok)
            throw new InvalidOperationException(message);
    }

    public static async Task<int> Run(string demo)
    {
        string results = Path.Combine(demo, "..", "artifacts");
        Directory.CreateDirectory(results);
        using var log = new StreamWriter(Path.Combine(results, "core-check.txt")) { AutoFlush = true };
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token = limit.Token;
        var engine = new Engine();
        try
        {
            var file = Path.Combine(demo, "Voice in noise.wav");
            var original = await engine.Load(file, token);
            log.WriteLine($"Original: {original.Frames} frames, {original.Rate} Hz");
            var b = await engine.Clean(original, -1, "deepfilter", token);
            Require(!original.Samples.SequenceEqual(b.Processed!.Samples), "Unchanged B");
            var regions = await engine.Detect(b, 0.9f, -1, token);
            Require(regions.Length > 0, "Missing speech");
            var transcript = await engine.Transcribe(b, 0.9f, -1, regions, "small", "en", token);
            foreach (var phrase in transcript)
                log.WriteLine($"{phrase.Start:F3} — {phrase.End:F3}  {phrase.Error ?? phrase.Text}");
            Require(transcript.All(p => p.Error == null), "Demo transcription failed");
            // Cache genuine worker output so the first launch needs no inference.
            Npy.Write(Path.Combine(demo, "source.npy"), original);
            Npy.Write(Path.Combine(demo, "deepfilter.npy"), b.Processed);
            File.WriteAllText(Path.Combine(demo, "transcript.json"), JsonSerializer.Serialize(transcript));

            var path = Path.Combine(demo, "Stereo test.wav");
            var stereo = await engine.Load(path, token);
            var raw = new SessionAudio(stereo);
            Require(stereo.Channels == 2, "Stereo layout");
            var marks = await engine.Detect(raw, 0, -1, token);
            Require(marks.Length == 4, "Expected four phrases");
            foreach (string model in new[] { "small", "vosk-small-en-us-0.15" })
            {
                var lines = await engine.Transcribe(raw, 0, -1, marks, model, "en", token);
                int texts = lines.Count(p => !string.IsNullOrWhiteSpace(p.Text) && p.Error == null);
                log.WriteLine($"{model}: {texts}/{marks.Length} stereo phrases");
                Require(texts == marks.Length, "Stereo regression");
            }

            foreach (var method in new[] { "spectral", "rnnoise", "dsp", "speech_eq" })
            {
                var single = await engine.Clean(stereo, 0, method, token);
                var blended = single.Mix(.9f);
                Require(blended.Select(1).Samples.SequenceEqual(stereo.Select(1).Samples), "Right channel modified");
                Require(!blended.Select(0).Samples.SequenceEqual(stereo.Select(0).Samples), "No effect on left channel");
                log.WriteLine($"{method}: L changed, R unchanged");
                if (method != "spectral")
                    continue;
                string target = Path.Combine(results, "stereo-export.wav");
                await engine.Export(single, .9f, path, target, token);
                var saved = await engine.Load(target, token);
                Require(saved.Frames == stereo.Frames && saved.Channels == 2 && saved.Rate == stereo.Rate,
                    "Export shape mismatch");
                Require(saved.Select(1).Samples.SequenceEqual(stereo.Select(1).Samples), "Export changed R");
                log.WriteLine("Stereo WAV round trip passed");
            }
            try
            {
                await engine.Export(raw, 0, path, path, token);
                throw new InvalidOperationException("Source overwrite accepted");
            }
            catch (IOException) { log.WriteLine("Source overwrite blocked"); }

            using var interrupt = new CancellationTokenSource(300);
            try
            {
                await engine.Clean(stereo, -1, "deepfilter", interrupt.Token);
                throw new InvalidOperationException("Expected cancellation");
            }
            catch (OperationCanceledException) { log.WriteLine("Cancel passed"); }

            log.WriteLine("PASS");
            return 0;
        }
        catch (Exception e)
        {
            log.WriteLine(e);
            return 1;
        }
    }
}
