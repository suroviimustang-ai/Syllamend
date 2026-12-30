using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Opt-in integration test. The only model writes go to a fresh, disposable store.
    private async Task CheckDownload(string folder)
    {
        const string setting = "SYLLAMEND_MODEL_HOME";
        string? previousHome = Environment.GetEnvironmentVariable(setting);
        DirectoryInfo? temp = null;
        try
        {
            Directory.CreateDirectory(folder);
            using var log = new StreamWriter(Path.Combine(folder, "download-check.txt")) { AutoFlush = true };
            try
            {
                string[] models = (Environment.GetEnvironmentVariable("SYLLAMEND_QA_MODELS") ?? "DeepFilterNet3")
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                Checks.Require(models.Length > 0 && models.All(id => id is "DeepFilterNet3" or "vosk-en" or
                    "wespeaker-resnet34" or "squim-objective" or "whisper-base"), "Unsupported QA selection");
                temp = Directory.CreateTempSubdirectory("Syllamend-download-");
                Environment.SetEnvironmentVariable(setting, temp.FullName);
                foreach (string id in models.Distinct())
                {
                    // An empty managed revision shadows any bundled copy. This exercises the
                    // actual download and repair flow without moving the user's model files.
                    string modelFolder = Path.Combine(temp.FullName, id);
                    string revision = "revision-" + Guid.NewGuid().ToString("N");
                    string placeholder = Directory.CreateDirectory(Path.Combine(modelFolder, revision)).FullName;
                    File.WriteAllText(Path.Combine(modelFolder, "current.json"), JsonSerializer.Serialize(new { revision }));
                    log.WriteLine($"Testing {id} in an empty model store");
                    var state = await engine.Inspect(CancellationToken.None);
                    var entry = state.Models.Single(m => m.Id == id);
                    Checks.Require(state.Directory == temp.FullName && entry.Path == placeholder && !entry.Installed,
                        "Isolation failed. No installation attempted.");
                    await CheckModelButton(id, modelFolder, placeholder, log);
                    await CheckModelInference(id, log);
                }
                Checks.Require(!temp.EnumerateDirectories(".install-*").Any(), "Leaked staging directory");
                log.WriteLine("PASS");
            }
            catch (Exception ex)
            {
                log.WriteLine(ex);
                ExitCode = 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            ExitCode = 1;
        }
        finally
        {
            Environment.SetEnvironmentVariable(setting, previousHome);
            try { temp?.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine(ex);
                ExitCode = 1;
            }
            closeConfirmed = true;
            Close();
        }
    }

    private async Task WaitForModelTask(bool expectError = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        while (Busy)
        {
            if (timeout.IsCancellationRequested)
                job?.Cancel();
            await Task.Delay(120);
        }
        timeout.Token.ThrowIfCancellationRequested();
        Checks.Require(error == expectError, expectError ? "Expected a download error" : message);
        await Task.Delay(140);
    }

    private async Task CheckModelButton(string id, string root, string placeholder, TextWriter log)
    {
        Button ActionButton() => host.Children[^1].GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetAutomationId(b) == $"model-{id}");
        ManageModels();
        await WaitForModelTask();
        var install = ActionButton();
        Checks.Require(install.IsEnabled && AutomationProperties.GetName(install) == "Install", "Missing Install button");
        install.BringIntoView();
        var cache = Path.Combine(Path.GetDirectoryName(root)!, ".downloads");
        if (Environment.GetEnvironmentVariable("SYLLAMEND_QA_RETRY") == "1" && !Directory.Exists(cache))
        {
            // Exercise recovery from an unavailable download cache in the isolated profile.
            using (File.Open(cache, FileMode.CreateNew, FileAccess.Write)) { }
            try
            {
                install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, install));
                await WaitForModelTask(expectError: true);
            }
            finally { File.Delete(cache); }
            var retry = host.Children[^1].GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Retry");
            log.WriteLine("Temporary cache unavailable · error shown · Retry clicked");
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, retry));
        }
        else
            install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, install));
        await WaitForModelTask();
        var ready = ActionButton();
        int recognizer = RecognizerIndex(id);
        string expected = recognizer < 0 ? "Ready" : "Selected";
        Checks.Require(!ready.IsEnabled && AutomationProperties.GetName(ready) == expected, "Inventory was not refreshed");
        if (recognizer >= 0)
            Checks.Require(model == recognizer && modelBox.SelectedIndex == recognizer, "Recognizer was not activated");
        var current = engine.Inventory!.Single(m => m.Id == id);
        Checks.Require(current.Installed && current.Path != placeholder && Path.GetDirectoryName(current.Path) == root,
            "New model revision was not activated");
        log.WriteLine($"Install → {expected} · {current.Name} · {current.Source}");
        long total = 0;
        foreach (var file in new DirectoryInfo(current.Path).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            using var input = file.OpenRead();
            total += input.Length;
            log.WriteLine($"{file.Name} · {input.Length} bytes · {Convert.ToHexString(await SHA256.HashDataAsync(input))}");
        }
        Checks.Require(total == current.Bytes, "Unexpected model size");
        if (id == "vosk-en")
            Checks.Require(HasVoskModel(current.Path), "Downloaded Vosk graph rejected");
        Dismiss();
    }

    private async Task CheckModelInference(string id, TextWriter log)
    {
        string sample = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "demo", "Voice in noise.wav"));
        await LoadRecording(sample);
        Checks.Require(!error && audio != null, "Demo load failed. " + message);
        if (id == "DeepFilterNet3")
        {
            methodBox.SelectedIndex = 0;
            render.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, render));
            await WaitForModelTask();
            var input = audio!.Source;
            Checks.Require(audio.Processed is { } result && result.Frames == input.Frames &&
                !result.Samples.SequenceEqual(input.Samples), "No cleanup result");
            log.WriteLine($"Apply · {input.Frames} frames processed");
            return;
        }
        if (id is "vosk-en" or "whisper-base")
        {
            modelBox.SelectedIndex = id == "vosk-en" ? 3 : 1;
            SelectRange(3.4, 6.1, -1);
            TranscribeSelection();
            await WaitForModelTask();
            Checks.Require(timeline.Phrases.Any(p => p.Text.Length > 0), "No transcription");
            log.WriteLine("Transcribe selection · " + TranscriptText());
            return;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        if (id == "wespeaker-resnet34")
        {
            var hits = await engine.FindVoice(audio!, 0, -1, Interval.Range(audio!.Source, (3.48, 6.1)), timeout.Token);
            Checks.Require(hits.Matches.Length + hits.Alternatives.Length > 0, "No voice matches");
            log.WriteLine($"WeSpeaker · {hits.Matches.Length} matches · {hits.Alternatives.Length} alternatives");
        }
        else
        {
            var quality = await engine.Assess(audio!, 0, -1, Interval.Range(audio!.Source, null), timeout.Token);
            Checks.Require(quality.Channels[0].Medians[0] != null, "Missing SQUIM estimate");
            log.WriteLine($"SQUIM · {quality.Channels[0].Medians[0]}");
        }
    }
}
