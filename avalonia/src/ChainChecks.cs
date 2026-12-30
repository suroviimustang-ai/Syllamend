using System.IO.Compression;
using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal static class ChainChecks
{
    public static async Task<int> Analysis(string demo)
    {
        var output = Directory.CreateDirectory(Path.Combine(demo, "..", "artifacts"));
        using var log = new StreamWriter(Path.Combine(output.FullName, "tools-check.txt")) { AutoFlush = true };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var token = timeout.Token;
        var engine = new Engine();
        try
        {
            var state = await engine.Inspect(token);
            log.WriteLine($"Installed {state.Models.Count(m => m.Installed)}/{state.Models.Length}");
            Require(state.Models.Length > 0 && state.Models.All(m => m.Installed), "Full QA requires all packs.");
            await CheckPack(state.Models.Single(m => m.Id == "DeepFilterNet3"), token);
            log.WriteLine("DeepFilterNet3 ZIP import, activation, damaged pack rejection and staging cleanup passed");
            var source = await engine.Load(Path.Combine(demo, "Voice in noise.wav"), token);
            var session = new SessionAudio(source, Npy.Read(Path.Combine(demo, "deepfilter.npy"), source.Rate));
            var voice = await engine.FindVoice(session, 1, -1, Interval.Range(source, (3.48, 6.1)), token);
            log.WriteLine($"WeSpeaker · {voice.Matches.Length} matches, {voice.Alternatives.Length} alternatives");
            Require(voice.Matches.Length + voice.Alternatives.Length > 0, "No reference hits");
            var quality = await engine.Assess(session, .9f, -1, Interval.Range(source, null), token);
            log.WriteLine($"SQUIM · {quality.Channels[0].Excerpts.Length} excerpts · {string.Join(", ", quality.Channels[0].Medians)}");
            Require(quality.Channels[0].Medians.Length == 2, "Expected A and B");
            var queries = await engine.Translate("речь, шум", token);
            log.WriteLine("Translation · " + string.Join(", ", queries.ModelQueries));
            Require(queries.Queries.Length == 2 && queries.ModelQueries.Length == 2, "Query translation");
            var events = await engine.Events(session, 0, -1, queries.Queries, queries.ModelQueries, .3, token);
            log.WriteLine($"FlexSED · {events.Events.Length} events · {events.FrameRate} Hz");
            Require(events.FrameRate > 0 && events.Curves != null, "Event curves");
            log.WriteLine("PASS");
            return 0;
        }
        catch (Exception e)
        {
            log.WriteLine(e);
            return 1;
        }
    }

    private static async Task CheckPack(OfflineModel model, CancellationToken token)
    {
        var test = Directory.CreateTempSubdirectory("Syllamend-pack-");
        try
        {
            string home = Path.Combine(test.FullName, "models");
            var isolated = new Engine { ModelHome = home };
            Require((await isolated.Inspect(token)).Directory == home, "Isolated model directory");
            string zip = Path.Combine(test.FullName, "sample.zip");
            const string weights = "checkpoints/model_120.ckpt.best";
            void BuildPack(bool damage)
            {
                using var stream = File.Create(zip);
                using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
                using (var manifest = archive.CreateEntry("pack.json").Open())
                    manifest.Write("""{"schema":1,"model":"DeepFilterNet3"}"""u8);
                archive.CreateEntryFromFile(Path.Combine(model.Path, weights), weights, CompressionLevel.NoCompression);
                using var config = archive.CreateEntry("config.ini").Open();
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(
                    File.ReadAllText(Path.Combine(model.Path, "config.ini")).Replace("\r\n", "\n"));
                if (damage) bytes[0] ^= 1;
                config.Write(bytes);
            }
            var reports = new Progress<Download>();
            BuildPack(false);
            await isolated.Install(null, [zip], reports, token);
            var active = (await isolated.Inspect(token)).Models.Single(m => m.Id == model.Id);
            Require(active.Installed && active.Path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal),
                "Pack was not activated in the temporary model store");
            BuildPack(true);
            bool rejected = false;
            try { await isolated.Install(null, [zip], reports, token); }
            catch (InvalidOperationException error) when (error.Message.Contains("checksum", StringComparison.OrdinalIgnoreCase))
            {
                rejected = true;
            }
            Require(rejected && (await isolated.Inspect(token)).Models.Single(m => m.Id == model.Id) == active,
                "A damaged pack must leave the current model intact");
            Require(!Directory.EnumerateDirectories(home, ".install-*").Any(), "Staging directory leaked");
        }
        finally { test.Delete(recursive: true); }
    }

    public static async Task<int> Run(string demo)
    {
        var output = Directory.CreateDirectory(Path.Combine(demo, "..", "artifacts"));
        using var log = new StreamWriter(Path.Combine(output.FullName, "chain-check.txt")) { AutoFlush = true };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var token = timeout.Token;
        var engine = new Engine();
        try
        {
            foreach (var filter in Filters.All)
            {
                foreach (var parameter in filter.Controls)
                {
                    Require(parameter.Tip.En.Length > 20 && parameter.Tip.Ru.Length > 20, "Missing help");
                    _ = new Stage(filter).With(parameter.Key, parameter.Default);
                }
            }
            var queue = new ProcessingChain();
            var hum = new Stage(Filters.Get("dsp"));
            var tuned = hum.With("hum_frequency", 60).With("hum_harmonics", 3).With("low_cut", 0);
            var peak = new Stage(Filters.Get("peak")).With("target", -6);
            queue.Add(hum, tuned);
            queue.Add(Filters.Preset(0));
            queue.Move(0, 1);
            queue.Remove(1);
            Require(hum["hum_frequency"] == 50 && queue[0]["hum_frequency"] == 60 && queue.Count == 4, "Independent settings");
            queue[0] = queue[0] with { Enabled = false };
            Require(queue.Active.Length == 3, "Bypass");
            Require(queue.Add(Enumerable.Repeat(hum, 28).ToArray()) && !queue.Add(peak), "Stage limit");
            log.WriteLine("EN/RU help, snapshots, reorder, bypass, stage cap passed");

            var stereo = await engine.Load(Path.Combine(demo, "Stereo test.wav"), token);
            var original = (float[])stereo.Samples.Clone();
            // Prior edits must differ from A on both sides of the cut, even for silent frames.
            var prior = stereo with { Samples = stereo.Samples.Select(x => x * .75f + .02f).ToArray() };
            var session = new SessionAudio(stereo, prior);
            var edit = new Edit(session, .8f, false, 0, Interval.Range(stereo, (.2, 4.3)));
            var slice = edit.Input();
            var first = await engine.RenderStages(slice, 0, [tuned], token);
            var second = await engine.RenderStages(first.Audio, 0, [peak], token);
            var pass = await engine.RenderStages(slice, 0, [tuned, hum.With("strength", 0), queue[0], peak], token);
            Require(pass.Completed == 2 && second.Audio.Samples.SequenceEqual(pass.Audio.Samples), "Stage sequence");
            Require(Math.Abs(20 * Math.Log10(pass.Audio.Samples.Max(Math.Abs)) + 6) < .001, "Peak level");
            var merged = edit.Commit(slice, pass.Audio, "chain");
            var previous = session.Mix(.8f);
            var b = merged.Processed!;
            Require(previous.Samples[2 * edit.Range.First] != slice.Samples[0], "A and B must differ at the cut");
            Require(b.Select(1).Samples.SequenceEqual(previous.Select(1).Samples), "R changed");
            for (int i = 0; i < stereo.Frames; i++)
            {
                if (i <= edit.Range.First || i >= edit.Range.Last - 1)
                    Require(b.Samples[2 * i] == previous.Samples[2 * i], "Partial edit boundary");
            }
            var next = new Edit(merged, 1, true, 0, edit.Range);
            Require(next.Input().Samples[1500] == pass.Audio.Samples[1500], "B input");
            Require(original.SequenceEqual(stereo.Samples), "A changed");
            log.WriteLine("Two real stages match separate calls, target -6 dBFS, A/B, untouched R and selection edges passed");

            using var abort = new CancellationTokenSource();
            var cancelled = await engine.RenderStages(slice, 0, [tuned, peak], abort.Token,
                (n, _) => { if (n == 2) abort.Cancel(); });
            Require(cancelled.Completed == 1 && cancelled.Interrupted is OperationCanceledException &&
                cancelled.Audio.Samples.SequenceEqual(first.Audio.Samples), "Cancellation checkpoint");
            log.WriteLine("Cancellation preserved the last completed stage");

            var noisy = await engine.Load(Path.Combine(demo, "Voice in noise.wav"), token);
            var sample = new SessionAudio(noisy);
            var profile = new NoiseSample(Interval.Range(noisy, (2.92, 3.34)).Extract(sample, 0, -1), 2.92, Bus.A);
            var gate = new Stage(Filters.Get("spectral"), Profile: profile);
            var auto = await engine.RenderStages(noisy, -1, [gate with { Profile = null }], token);
            var profiled = await engine.RenderStages(noisy, -1, [gate], token);
            Require(!profiled.Audio.Samples.SequenceEqual(auto.Audio.Samples), "Profile ignored");
            log.WriteLine("Noise profile differs from automatic mode");

            foreach (var filter in Filters.All)
            {
                var rendered = await engine.RenderStages(noisy, -1, [new Stage(filter)], token);
                Require(rendered.Completed == 1 && rendered.Audio.Frames == noisy.Frames, filter.Id);
                log.WriteLine($"{filter.Id} · {rendered.Audio.Frames} frames · {rendered.Note ?? "OK"}");
            }

            var region = Interval.Range(stereo, (3.2, 6.5));
            var marks = await engine.Detect(session, 0, 1, token, region);
            Require(marks.Length > 0 && marks.All(p => p.Start >= 3.2 && p.End <= 6.5), "Timestamps");
            var regions = region.Merge([new Phrase(0, 2, "first"), new Phrase(6.6, 8, "last")], marks, stereo.Rate);
            Require(regions.First().Text == "first" && regions.Last().Text == "last", "Marker merge");
            log.WriteLine("Selection offsets and outside markers passed");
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
