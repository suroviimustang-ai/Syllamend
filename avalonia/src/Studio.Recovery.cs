using Avalonia.Controls;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private static readonly int[] BackupIntervals = [0, 30, 60, 180, 300];
    private readonly DispatcherTimer recoveryTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string? recoveryFolder;
    private RecoveryStore? recovery;
    private int backupSeconds = 60;
    private long protectedRevision = -1, nextBackup;
    private DateTime? backupTime;
    private string? backupError;
    private TextBlock backupLabel = null!;
    private Task? backupWrite;
    private CancellationTokenSource? backupCancellation;

    private void StartRecovery()
    {
        if (preferenceFile == null) return;
        recoveryFolder = Path.Combine(Path.GetDirectoryName(preferenceFile)!, "Recovery");
        recoveryTimer.Tick += async (_, _) => await BackupIfDue();
        recoveryTimer.Start();
    }

    private void SetBackupInterval(int value)
    {
        backupSeconds = BackupIntervals.Contains(value) ? value : 60;
        nextBackup = 0;
        ScheduleBackup();
        SavePreferences();
        UpdateBackupLabel();
    }

    private void ScheduleBackup()
    {
        if (nextBackup == 0 && backupSeconds > 0 && Unsaved)
            nextBackup = Environment.TickCount64 + backupSeconds * 1000L;
    }

    private void UpdateBackupLabel()
    {
        if (backupLabel == null) return;
        backupLabel.Text = backupWrite != null ? T("Backing up…", "Автосохранение…") :
            backupError != null ? T("Backup failed", "Сбой автосохранения") :
            backupTime is { } time ? T($"Backup  {time:HH:mm}", $"Копия  {time:HH:mm}") : "";
        backupLabel.IsVisible = backupLabel.Text.Length > 0;
        backupLabel.Foreground = backupError == null ? Muted : Amber;
        Help(backupLabel, backupError ?? T("Local recovery copy. Use Ctrl+S to save the session.",
            "Локальная копия для восстановления. Чтобы сохранить сессию, нажмите Ctrl+S."));
    }

    private async Task BackupIfDue(bool force = false)
    {
        if (recoveryFolder == null || audio == null || !Unsaved || backupWrite != null ||
            !force && (backupSeconds == 0 || protectedRevision == revision ||
            nextBackup == 0 || Environment.TickCount64 < nextBackup))
            return;
        var captured = revision;
        var store = recovery ??= new RecoveryStore(recoveryFolder, DocumentName);
        using var pending = new CancellationTokenSource();
        backupCancellation = pending;
        var token = pending.Token;
        try
        {
            // Capture UI-owned state first. All expensive work runs on the worker.
            var (data, clips) = CaptureWorkspace();
            backupWrite = Task.Run(() =>
            {
                var file = EncodeSession(data, clips, token);
                store.Write(file.Manifest, file.Clips, token);
            }, token);
            UpdateBackupLabel();
            await backupWrite;
            if (recovery != store) return;
            protectedRevision = captured;
            backupTime = DateTime.Now;
            backupError = null;
            if (force) Tell(T("Recovery copy saved. Ctrl+S saves the project.", "Копия для восстановления готова. Ctrl+S сохранит проект."));
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (recovery != store) return;
            backupError = T("Automatic backup failed. Save the session with Ctrl+S. ",
                "Не удалось создать копию. Сохраните сессию по Ctrl+S. ") + ex.Message;
            if (!Busy) Tell(backupError, true);
        }
        finally
        {
            if (backupCancellation == pending)
            {
                backupWrite = null;
                backupCancellation = null;
                nextBackup = 0;
                ScheduleBackup();
                UpdateBackupLabel();
            }
        }
    }

    private void ReleaseRecovery(bool clear = true)
    {
        // Wait only for the background writer, never for its UI continuation.
        // The writer checks cancellation at each 1 MiB block.
        var owner = recovery;
        recovery = null;
        backupCancellation?.Cancel();
        try { backupWrite?.GetAwaiter().GetResult(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceInformation(ex.Message); }
        backupCancellation = null;
        backupWrite = null;
        nextBackup = 0;
        protectedRevision = -1;
        backupTime = null;
        backupError = null;
        try { if (clear) owner?.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            backupError = T("Couldn't remove the previous recovery copy. ", "Не удалось удалить прежнюю копию. ") + ex.Message;
        }
        finally { owner?.Dispose(); }
        UpdateBackupLabel();
    }

    private bool ManagedRecoveryPath(string fileName)
    {
        if (recoveryFolder == null) return false;
        var relative = Path.GetRelativePath(recoveryFolder, Path.GetFullPath(fileName));
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private async Task Recover(RecoveryCandidate item)
    {
        if (Busy || !await ConfirmReplacement()) return;
        await Job(T("Checking recovery copy…", "Проверяю резервную копию…"), async token =>
        {
            RecoveryStore? claim = null;
            try
            {
                claim = RecoveryStore.Claim(item);
                var loaded = await Task.Run(() => ReadWorkspace(item.FilePath, token), token);
                token.ThrowIfCancellationRequested();
                RestoreWorkspace(null, loaded);
                recovery = claim;
                claim = null;
                MarkEdited();
                protectedRevision = revision;
                backupTime = item.ModifiedUtc.ToLocalTime();
                UpdateBackupLabel();
                Tell(T("Recovered a separate copy. Press Ctrl+S to choose where to save it.",
                    "Открыта восстановленная копия. Нажмите Ctrl+S и выберите файл для сохранения."));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new IOException(T("Could not restore the copy. ", "Не удалось восстановить копию. ") + ex.Message, ex);
            }
            finally { claim?.Dispose(); }
        });
    }

    private void RecoveryPanel(bool startup = false)
    {
        if (Busy || InDialog) return;
        if (recoveryFolder == null)
        {
            if (!startup) Tell(T("No local data folder.", "Нет доступа к папке приложения."), true);
            return;
        }
        RecoveryCandidate[] items;
        try { items = RecoveryStore.Find(recoveryFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Failure(ex);
            return;
        }
        if (startup && items.Length == 0) return;
        string[] options = [T("Off", "Выкл."), T("30 seconds", "30 секунд"), T("1 minute", "1 минута"),
            T("3 minutes", "3 минуты"), T("5 minutes", "5 минут")];
        var frequency = Combo(options, Array.IndexOf(BackupIntervals, backupSeconds),
            T("Only changed sessions are backed up. Off keeps existing copies.",
                "Копия обновляется при изменениях. Отключение сохраняет уже созданные копии."), 148);
        frequency.SelectionChanged += (_, _) =>
        {
            if (frequency.SelectedIndex >= 0) SetBackupInterval(BackupIntervals[frequency.SelectedIndex]);
        };
        var now = Button(T("Back up now", "Создать копию"), T("Keep a recovery copy of unsaved edits",
            "Защитить несохранённые изменения"), async () => { Dismiss(); await BackupIfDue(true); }, "session");
        now.IsEnabled = Unsaved && backupWrite == null;
        var optionsRow = Columns("*,Auto,Auto", 8, Text(T("Autosave", "Автосохранение"), 14, Ink, true), frequency, now);
        var entries = new StackPanel { Spacing = 7 };
        foreach (var item in items)
        {
            var name = string.IsNullOrWhiteSpace(item.DisplayName) ? T("Untitled", "Без названия") : item.DisplayName;
            var title = Text(name, 14, Ink, true);
            Help(title, name);
            string stamp = item.ModifiedUtc.ToLocalTime().ToString(ru ? "dd.MM.yyyy HH:mm" : "yyyy-MM-dd HH:mm");
            var time = Text($"{stamp}  ·  {item.Bytes / 1048576d:0.0} {T("MiB", "МиБ")}", 12, Muted);
            var openCopy = Button(T("Recover", "Восстановить"), T("Open a separate copy", "Открыть как отдельную копию"),
                async () => { Dismiss(); await Recover(item); }, "open", true);
            var remove = Button("", T("Discard recovery copy", "Удалить резервную копию"), () =>
            {
                var confirm = Button(T("Delete copy", "Удалить копию"), T("Delete only this copy", "Удалить только эту копию"), () =>
                {
                    try
                    {
                        RecoveryStore.Discard(item);
                        Dismiss();
                        Dismiss();
                        RecoveryPanel();
                    }
                    catch (Exception ex) { Dismiss(); Dismiss(); Failure(ex); }
                });
                Sheet(Rows("36,*,36", 10, DialogTitle("remove", T("Delete this backup?", "Удалить эту копию?")),
                    Note(name + "  ·  " + stamp, Amber),
                    Columns("Auto,*,Auto", 8, Button(T("Cancel", "Отмена"), "Esc", Dismiss), new Border(), confirm)), 450, 175);
            }, "remove");
            entries.Children.Add(Box(Columns("*,Auto,Auto", 8, Rows("23,20", 0, title, time), openCopy, remove),
                HeaderBg, new(12, 7), 8));
        }
        if (items.Length == 0)
            entries.Children.Add(Box(Note(T("No interrupted sessions found.", "Нет прерванных сессий.")), HeaderBg, new(14), 7));
        var info = Note(T("A local copy includes audio and text. Closing normally or saving the session removes its backup. Recovery opens a separate copy.",
            "Локальная копия содержит звук и текст. При обычном закрытии или сохранении сессии она удаляется. Восстановление откроет отдельную копию."));
        var done = Button(T("Close", "Закрыть"), T("Keep copies for later", "Оставить копии на потом"), Dismiss);
        var location = Text(recoveryFolder, 12, Muted);
        Help(location, recoveryFolder);
        var titleBar = DialogTitle("session", startup ? T("Recover interrupted work", "Восстановление после сбоя") :
            T("Autosave and recovery", "Автосохранение и восстановление"));
        Sheet(Rows("36,Auto,38,*,36", 12, titleBar, info, optionsRow, new ScrollViewer { Content = entries },
            Columns("*,Auto", 10, location, done)), 650, 330 + Math.Clamp(items.Length - 1, 0, 3) * 64);
    }
}
