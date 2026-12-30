using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async Task CheckWorkflow(string folder)
    {
        Directory.CreateDirectory(folder);
        var temp = Directory.CreateTempSubdirectory("Syllamend-workflow-");
        using var log = new StreamWriter(Path.Combine(folder, "workflow-check.txt")) { AutoFlush = true };
        async Task Shot(string name)
        {
            await Task.Delay(300);
            await timeline.Ready;
            using var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
            image.Render(this);
            image.Save(Path.Combine(folder, name + ".png"));
        }
        try
        {
            RecoveryStoreChecks.Run(Path.Combine(temp.FullName, "store"));
            log.WriteLine("Recovery store locks, orphan detection and cleanup passed");
            var prior = Path.Combine(folder, "..", "qa05", "Stereo-session.syllamend");
            if (File.Exists(prior))
            {
                await OpenInput(prior);
                Require(!error && audio?.Processed != null && past.Count > 0 && timeline.DisplayGain == 1,
                    "Load the prior 0.5 session with default vertical zoom");
                log.WriteLine("Actual 0.5 session and history loaded with default vertical zoom");
            }
            var legacy = Path.Combine(folder, "..", "qa04", "Stereo-session.syllamend");
            if (File.Exists(legacy))
            {
                await OpenInput(legacy);
                Require(!error && past.Count == 1 && past[0].Audio?.Processed != null, "Load the original 0.4 session");
                UndoProcessing();
                Require(future.Count == 1 && audio?.Processed != null, "Previous version undo");
                log.WriteLine("Actual 0.4 session loaded and its original undo point restored");
            }
            await Demo();
            SwitchLanguage();
            Require(ru && audio?.Processed != null, "Expected demo audio");
            await CheckLibrary(temp.FullName, Shot);
            log.WriteLine("User chain library UI, persist, rename, append, replace, update, limits, invalid recipe and delete passed");
            await Demo();
            var original = audio;
            PhraseEditor(false);
            await Task.Delay(150);
            host.Children[^1].GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn).Text = "Test";
            Close();
            Require(editorWarning && InDialog, "Window close must protect pending speech edits");
            Dismiss();
            Dismiss();
            Require(!editorWarning && pendingEditor == null && !InDialog, "Pending edit cleared");
            Append(new Stage(Filters.Get("dsp")));
            Append(new Stage(Filters.Get("spectral")));
            OpenChain();
            await Task.Delay(140);
            ClickSessionButton("Отменить изменение цепочки · Ctrl+Z");
            Require(InDialog && chain.Count == 1 && redoStep!.IsEnabled, "In-place undo in chain editor");
            await Task.Delay(140);
            ClickSessionButton("Повторить изменение цепочки · Ctrl+Y");
            Require(InDialog && chain.Count == 2 && !redoStep!.IsEnabled, "In-place redo in chain editor");
            Dismiss();
            DeletePhrase();
            int afterDelete = timeline.Phrases.Length;
            UndoProcessing();
            Require(timeline.Phrases.Length == afterDelete + 1 && chain.Count == 2, "Undo marker edit");
            UndoProcessing();
            Require(chain.Count == 1 && future.Count == 2, "Undo chain change");
            RedoProcessing();
            Require(chain.Count == 2 && future.Count == 1 && original == audio, "Redo chain edit");
            await RoundTripSession();
            Require(past.Count == 2 && future.Count == 1, "Persist both history directions");
            RedoProcessing();
            Require(timeline.Phrases.Length == afterDelete && future.Count == 0, "Redo marker after reopen");
            UndoProcessing();
            Append(new Stage(Filters.Get("leveler")));
            Require(future.Count == 0, "A new edit must clear redo");
            for (int i = 0; i < MaxEdits; i++)
                Append(new Stage(Filters.Get("leveler")));
            Require(past.Count == MaxEdits, "Bounded history");
            log.WriteLine("Markers, in-dialog chain undo/redo, redo branch, history limit and both directions across reopen passed");

            await Demo();
            string source = Path.Combine(temp.FullName, "Речь.syllamend");
            Require(await WriteSession(source), "Initialize manual save");
            var manual = SessionDigest(source);
            recoveryFolder = Path.Combine(temp.FullName, "recovery");
            SetBackupInterval(30);
            EditTranscript();
            var editor = host.Children[^1].GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
            editor.Text = "Первый черновик";
            await Task.Delay(120);
            editor.Text += " с правкой";
            await Task.Delay(120);
            Require(Unsaved && past.Count == 1 && EditorText == editor.Text, "Group typing into one step");
            await BackupIfDue();
            Require(recovery == null && nextBackup > Environment.TickCount64, "Honor configured interval");
            nextBackup = 1;
            await BackupIfDue();
            Require(Unsaved && recovery != null && File.Exists(recovery.FilePath) &&
                RecoveryStore.Find(recoveryFolder).Length == 0, "Backup during text entry hidden from other windows");
            string backup = recovery!.FilePath;
            Dismiss();
            ReleaseRecovery(clear: false);
            await Demo();
            Require(RecoveryStore.Find(recoveryFolder).Length == 1, "Abandoned copy");
            RecoveryPanel(startup: true);
            Require(InDialog, "Missing recovery prompt");
            await Shot("recover-ru");
            ClickSessionButton("Восстановить");
            while (Busy) await Task.Delay(50);
            Require(sessionPath == null && Unsaved && !error && EditorText == "Первый черновик с правкой" &&
                File.Exists(backup) && SessionDigest(source).SequenceEqual(manual), "Recovered unsaved working copy");
            Require(!await WriteSession(backup) && File.Exists(backup) && Unsaved, "Managed backup cannot become user save");
            UndoProcessing();
            Require(EditorText != "Первый черновик с правкой" && future.Count == 1, "Undo editor changes");
            RedoProcessing();
            Require(EditorText == "Первый черновик с правкой", "Redo editor changes");
            Require(await WriteSession(Path.Combine(temp.FullName, "Recovered.syllamend")) &&
                !File.Exists(backup) && SessionDigest(source).SequenceEqual(manual), "Remove only the saved recovery copy");
            log.WriteLine("In-editor edits, timed recovery, reopen as unsaved, save elsewhere and protect original passed");

            SetBackupInterval(0);
            Append(new Stage(Filters.Get("leveler")));
            nextBackup = 1;
            await BackupIfDue();
            Require(recovery == null, "Autosave off");
            await BackupIfDue(true);
            Require(recovery != null && File.Exists(recovery.FilePath), "Manual recovery point");
            string active = recovery!.FilePath;
            string invalid = Path.Combine(temp.FullName, "Broken.syllamend");
            File.WriteAllText(invalid, "broken");
            await OpenSession(invalid);
            Require(error && File.Exists(active) && Unsaved, "Keep current recovery after failed open");
            Append(new Stage(Filters.Get("speech_eq")));
            var writing = BackupIfDue(true);
            ReleaseRecovery();
            await writing;
            Require(!File.Exists(active), "Pending worker cannot resurrect discarded backup");
            log.WriteLine("Disabled and forced backup, failed open and in-flight cleanup passed");

            await Demo();
            var before = audio;
            var gain = new Stage(Filters.Get("peak")).With("target", -7);
            await RunSteps([gain], true, false, Outcome.Audio);
            Require(!error && audio != before, "Render first pass");
            var first = audio;
            await RunSteps([gain.With("target", -4)], true, false, Outcome.Audio);
            Require(!error && audio != first, "Render second pass");
            var second = audio;
            UndoProcessing();
            Require(audio == first, "Undo second pass");
            UndoProcessing();
            Require(audio == before, "Undo first pass");
            RedoProcessing();
            Require(audio == first, "Redo first pass");
            RedoProcessing();
            Require(audio == second, "Redo second pass");
            await RoundTripSession();
            Require(past.Count == 2, "Session lost processing history");
            UndoProcessing();
            UndoProcessing();
            Require(audio!.Processed!.Samples.SequenceEqual(before!.Processed!.Samples), "Previous B restored after reopen");
            RedoProcessing();
            RedoProcessing();
            Require(audio!.Processed!.Samples.SequenceEqual(second!.Processed!.Samples), "Redo B restored after reopen");
            log.WriteLine("Two real audio passes, exact undo and redo including after reopening passed");
            log.WriteLine("PASS");
        }
        catch (Exception ex)
        {
            log.WriteLine(ex);
            log.WriteLine(lastError);
            ExitCode = 1;
        }
        finally
        {
            ReleaseRecovery();
            temp.Delete(true);
            closeConfirmed = true;
            Close();
        }
    }
}
