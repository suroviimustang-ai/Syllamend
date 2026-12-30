using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private static byte[] SessionDigest(string location)
    {
        using var file = File.OpenRead(location);
        return SHA256.HashData(file);
    }

    private async Task RoundTripSession()
    {
        var directory = Directory.CreateTempSubdirectory("Syllamend-");
        try
        {
            string fileName = Path.Combine(directory.FullName, "Тест сессии.syllamend");
            Require(await WriteSession(fileName), "Saving session · " + lastError);
            byte[] expected = SessionDigest(fileName);
            await OpenInput(fileName);
            Require(!error && !Unsaved, "Reopen session · " + lastError);
            Require(await SaveSession(), "Resave session · " + lastError);
            Require(SessionDigest(fileName).SequenceEqual(expected), "Session round trip changed the file");
        }
        finally { directory.Delete(true); }
    }

    private async Task CheckSessionSave(string folder, Func<string, Task> shot)
    {
        // Use a real stereo render, ASR run and channel edits from the main UI check.
        Require(audio?.Processed != null && channel == -1 && HasRun, "Missing stereo session fixture");
        var source = audio!.Source;
        var profile = new Interval(0, source.Rate / 4).Extract(audio, 0, -1);
        noiseSample = new(profile, 0, Bus.A);
        methodBox.SelectedIndex = 1;
        presets[method] = presets[method].With("strength", 54) with { Profile = noiseSample };
        Append(presets[method]);
        Append(new Stage(Filters.Get("dsp"), false).With("hum_frequency", 59.9));
        Append(new Stage(Filters.Get("speech_eq")).With("clarity", 2.1));
        selectedStep = 1;
        outcome = Outcome.Text;
        vadThreshold = .39;
        vadSilence = 475;
        batchBox.IsChecked = false;
        level.IsChecked = false;
        transport.Repeat = true;
        timeline.SetAutoScale(true);
        timeline.Zoom(1.4);
        Seek(From + .075);
        // Capture an earlier B as the undo target and keep both processed versions.
        await RunSteps([chain[2]], true, true, Outcome.Audio);
        Require(!error && past.FirstOrDefault()?.Audio?.Processed != null, "Second processed audio · " + message);
        slider.Value = 72;
        chainFromB = true;
        chainSelection = false;
        var document = Path.Combine(folder, "Stereo-session.syllamend");
        Require(await WriteSession(document) && !Unsaved, "Save stereo session · " + lastError);
        await shot("session-ru");
        var digest = SessionDigest(document);
        var before = audio;
        Append(new Stage(Filters.Get("rnnoise")));
        Require(Unsaved && Title?.StartsWith('*') == true, "Unsaved edits");
        var pending = OpenInput(document);
        Require(InDialog, "Missing unsaved changes prompt");
        await shot("session-confirm-ru");
        Dismiss();
        await pending;
        Require(Unsaved && audio == before && chain.Count == 4, "Cancel lost changes");
        pending = OpenInput(document);
        ClickSessionButton("Не сохранять");
        await pending;
        Require(!Unsaved && !error && chain.Count == 3 && audio != before, "Discard and open · " + lastError);
        Require(await SaveSession() && SessionDigest(document).SequenceEqual(digest), "Resave differs");
        OpenChain();
        await shot("session-chain-ru");
        Dismiss();
    }

    private void ClickSessionButton(string name)
    {
        var button = host.Children[^1].GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }

    // A second desktop process reopens the session written by --capture.
    private async Task CheckReopenedSession(string folder)
    {
        Directory.CreateDirectory(folder);
        string report = Path.Combine(folder, "session-check.txt");
        var temp = Directory.CreateTempSubdirectory("Syllamend-session-");
        using var log = new StreamWriter(report) { AutoFlush = true };
        try
        {
            SessionFileChecks.Run(temp.FullName);
            log.WriteLine("Container, bit-exact samples, size limits, invalid values, checksum, replacement and cancellation passed");
            string sample = Path.Combine(folder, "Stereo-session.syllamend");
            string fileName = Path.Combine(temp.FullName, "Стерео тест.syllamend");
            File.Copy(sample, fileName);
            await OpenInput(fileName);
            Require(!error && !Unsaved && sessionPath == fileName, "Open session · " + lastError);
            Require(audio?.Source.Channels == 2 && audio.Processed != null && past.FirstOrDefault()?.Audio?.Processed != null &&
                chain.Count == 3 && chain.Active.Length == 2 && !chain[1].Enabled && chain[1]["hum_frequency"] == 59.9 &&
                selectedStep == 1 && outcome == Outcome.Text && chainFromB && !chainSelection &&
                vadThreshold == .39 && vadSilence == 475 && methodBox.SelectedIndex == 1 &&
                noiseSample != null && chain[0].Profile == noiseSample && presets[method].Profile == noiseSample &&
                !batch && !match && transport.Repeat && timeline.AutoScale && bus == Bus.B && mix == .72f &&
                timeline.Selected == 0 && timeline.Position == From + .075 && HasRun && model == 3 &&
                !transport.Playing && saveProject.IsEnabled, "Restored state");
            Require(await SaveSession() && SessionDigest(sample).SequenceEqual(SessionDigest(fileName)),
                "Second process did not reproduce the saved file byte for byte");
            log.WriteLine("Stereo session reopened in a new process with identical metadata and PCM including previous B");
            var (data, clips) = CaptureWorkspace();
            Require(clips.Length == 4, "Deduplicate shared noise profiles");
            var current = audio;
            var malformed = Path.Combine(temp.FullName, "Invalid.syllamend");
            async Task Reject(SavedWorkspace invalid)
            {
                SessionFile.Write(malformed, JsonSerializer.SerializeToUtf8Bytes(invalid, SessionJson), clips, default);
                await OpenInput(malformed);
                Require(error && current == audio && sessionPath == fileName && !Unsaved, "Invalid session replaced the open one");
            }
            await Reject(data with { Version = 3 });
            await Reject(data with { Current = data.Current with { Channel = 2 } });
            await Reject(data with { Current = data.Current with { Processed = 2 } });
            await Reject(data with { Filters = data.Filters with { Method = "missing" } });
            await Reject(data with { View = data.View with { Duration = 0 } });
            await Reject(data with { View = data.View with { DisplayGain = 17 } });
            await Reject(data with { Model = "base", Language = "yue" });
            await Reject(data with { Speech = [] });
            log.WriteLine("Eight invalid metadata cases rejected without replacing the open session");

            var offline = data with { SourcePath = Path.Combine(temp.FullName, "Missing.wav") };
            SessionFile.Write(fileName, JsonSerializer.SerializeToUtf8Bytes(offline, SessionJson), clips, default);
            await OpenInput(fileName);
            Require(!error && !File.Exists(path) && HasRun && audio != current, "Session depends on original file");
            channelBox.SelectedIndex = 1;
            Require(channel == 0 && EditorText.Contains("Заметка") && HasRun && transcriptHistory.Count > 0 &&
                timeline.Range == (.25, 4) && timeline.Selected == 0, "Left notes, history and range");
            channelBox.SelectedIndex = 2;
            Require(channel == 1 && !HasDraft && !HasRun && timeline.Range == null, "Right channel separation");
            channelBox.SelectedIndex = 0;
            var prior = past[0];
            int undoCount = past.Count;
            UndoProcessing();
            Require(audio == prior.Audio && mix == prior.Mix && timeline.Phrases.SequenceEqual(prior.Speech!.Rows),
                "Restored undo snapshot");
            log.WriteLine("Missing source file, per-channel notes, transcript history, selections and undo passed");
            var confirm = ConfirmReplacement();
            ClickSessionButton("Save session");
            Require(await confirm && !Unsaved, "Save from prompt");
            await OpenInput(fileName);
            Require(!error && past.Count == undoCount - 1 && future.Count == 1 &&
                audio!.Method == prior.Audio!.Method, "Reopen after saving from prompt");
            SelectRange(.25, 2.5, -1);
            Require(Unsaved, "Selecting a new interval should flag an edit");
            Close();
            Require(InDialog && confirming, "Closing skipped the save prompt");
            ClickSessionButton("Cancel");
            await Task.Yield();
            Require(!confirming && !InDialog && IsVisible && Unsaved, "Cancel closing kept the active session");
            log.WriteLine("Close with an unsaved selection, cancel and continue editing passed");
            await RunSteps(chain.Active, true, true, Outcome.Audio);
            Require(!error && audio!.Method == "FX × 2" && Unsaved, "Run restored filters · " + message);
            log.WriteLine("Save from prompt and process again with the restored noise profile passed");
            await LoadRecording(Path.Combine(AppContext.BaseDirectory, "..", "demo", "Voice in noise.wav"));
            Require(!error && audio?.Processed == null, "Unprocessed source");
            await RoundTripSession();
            log.WriteLine("Mono source without B, speech or undo passed");
            log.WriteLine("PASS");
        }
        catch (Exception ex)
        {
            log.WriteLine(ex);
            ExitCode = 1;
        }
        finally
        {
            temp.Delete(true);
            closeConfirmed = true;
            Close();
        }
    }
}
