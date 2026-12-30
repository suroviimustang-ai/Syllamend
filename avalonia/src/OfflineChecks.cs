using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal static class OfflineChecks
{
    // Never read external model stores, mutate the shipped demo or use the source checkout.
    public static async Task<int> Run(string output, bool compact = false)
    {
        Directory.CreateDirectory(output);
        using var log = new StreamWriter(Path.Combine(output, compact ? "compact-check.txt" : "offline-check.txt"))
        {
            AutoFlush = true
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var token = timeout.Token;
        var temp = Directory.CreateTempSubdirectory("Syllamend-offline-");
        try
        {
            Require(Engine.Bundled, "No bundled worker");
            var engine = new Engine { ModelHome = Path.Combine(temp.FullName, "models") };
            var state = await engine.Inspect(token);
            string models = Path.Combine(Engine.Root, "models") + Path.DirectorySeparatorChar;
            log.WriteLine($"Packaged worker · {Engine.WorkerPath}");
            var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "demo", "Voice in noise.wav"));
            if (compact)
            {
                Require(state.Models.Length == 10 && state.Models.All(m => !m.Installed),
                    "Compact build must expose ten optional packs without installing them");
                Require(!Directory.Exists(models) || !Directory.EnumerateFiles(models, "*", SearchOption.AllDirectories).Any(),
                    "Unexpected model files in compact build");
                Checks.Monitoring();
                var original = await engine.Load(file, token);
                var detected = await engine.Detect(new SessionAudio(original), 0, -1, token);
                Require(detected.Length > 0, "Bundled Silero VAD");
                log.WriteLine($"Silero VAD · {detected.Length} regions");
                foreach (string method in new[] { "spectral", "rnnoise" })
                {
                    var processed = await engine.Clean(original, -1, method, token);
                    Require(processed.Processed is { } clip && clip.Frames == original.Frames &&
                        !original.Samples.SequenceEqual(clip.Samples), method);
                    log.WriteLine($"{method} · {original.Frames} frames");
                }
                log.WriteLine("PASS");
                return 0;
            }
            Require(state.Models.Length == 10 && state.Models.All(m => m.Installed &&
                Path.GetFullPath(m.Path).StartsWith(models, StringComparison.OrdinalIgnoreCase)),
                "All ten packs must be ready in the bundled model directory");
            log.WriteLine("Offline model directory verified · 10/10");
            var input = await engine.Load(file, token);
            var session = await engine.Clean(input, -1, "deepfilter", token);
            Require(session.Processed != null && !input.Samples.SequenceEqual(session.Processed.Samples), "No cleanup");
            var speech = await engine.Detect(session, .9f, -1, token);
            Require(speech.Length >= 2, "Silero VAD");
            log.WriteLine($"DeepFilterNet3 · {input.Frames} frames · Silero VAD · {speech.Length} regions");
            var region = speech[1] with { Text = "" };
            foreach (var (id, name, lang) in new[] {
                ("whisper-base", "base", "en"), ("whisper-small", "small", "en"),
                ("whisper-large-v3-turbo", "large-v3-turbo", "en"),
                ("vosk-en", "vosk-small-en-us-0.15", "en"),
                ("vosk-ru", "vosk-model-small-ru-0.22", "ru") })
            {
                var rows = await engine.Transcribe(session, .9f, -1, [region], name, lang, token);
                Require(rows.Length == 1 && rows[0].Error == null, $"Inference failed · {id} · {rows.FirstOrDefault()?.Error}");
                if (lang == "en") Require(!string.IsNullOrWhiteSpace(rows[0].Text), $"No text · {id}");
                log.WriteLine($"{id} · inference OK on English fixture · {rows[0].Text.Length} characters");
            }
            var selection = Interval.Range(input, (3.48, 6.10));
            var voice = await engine.FindVoice(session, 1, -1, selection, token);
            Require(voice.Matches.Length + voice.Alternatives.Length > 0, "WeSpeaker");
            log.WriteLine($"WeSpeaker · {voice.Matches.Length} matches");
            var quality = await engine.Assess(session, .9f, -1, Interval.Range(input, null), token);
            Require(quality.Channels[0].Medians is [not null, not null], "SQUIM");
            log.WriteLine("SQUIM · " + string.Join(", ", quality.Channels[0].Medians));
            var queries = await engine.Translate("речь, шум", token);
            Require(queries.ModelQueries.Length == 2, "Offline translation");
            log.WriteLine("Offline translation · " + string.Join(", ", queries.ModelQueries));
            var hits = await engine.Events(session, 0, -1, queries.Queries, queries.ModelQueries, .2, token, selection);
            Require(hits.FrameRate > 0 && hits.Curves != null && hits.ScoreKind != null &&
                hits.Events.All(e => e.Start >= 3.479 && e.End <= 6.101), "FlexSED selection");
            log.WriteLine($"FlexSED and CLAP · {hits.Events.Length} events in the selection");
            foreach (var extension in new[] { "wav", "flac", "ogg" })
            {
                var path = Path.Combine(temp.FullName, "Проверка экспорта." + extension);
                await engine.Export(session, .9f, file, path, token, selection);
                var decoded = await engine.Load(path, token);
                Require(decoded.Rate == input.Rate && decoded.Channels == input.Channels &&
                    decoded.Frames == selection.Count, $"Export {extension}");
                log.WriteLine($"Export and decode {extension} · {decoded.Frames} frames");
            }
            log.WriteLine("PASS");
            return 0;
        }
        catch (Exception e)
        {
            log.WriteLine(e);
            return 1;
        }
        finally { temp.Delete(recursive: true); }
    }
}
