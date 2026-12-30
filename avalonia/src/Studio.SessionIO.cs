using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private const string SessionExtension = ".syllamend";
    private string? sessionPath;
    private long revision, savedRevision;
    private bool confirming, closeConfirmed, choosingFile;
    private bool Unsaved => revision != savedRevision;
    private string DocumentName => Path.GetFileName(sessionPath ?? path);
    private FilePickerFileType SessionType => new(T("Syllamend session", "Сессия Syllamend"))
    {
        Patterns = ["*" + SessionExtension]
    };

    private void UpdateTitle()
    {
        Title = (Unsaved ? "* " : "") + (audio != null ? DocumentName + "   ·   " : "") +
            "Syllamend  ·  Avalonia Preview";
    }

    private void MarkEdited()
    {
        if (audio == null || building)
            return;
        revision++;
        ScheduleBackup();
        UpdateTitle();
    }

    private void SetSessionPath(string? value)
    {
        ReleaseRecovery();
        sessionPath = value;
        savedRevision = revision;
        UpdateTitle();
    }

    private async Task OpenInput(string input)
    {
        if (ManagedRecoveryPath(input))
        {
            Tell(T("Use File → Autosave and recovery to open a backup.", "Откройте копию через «Файл → Автосохранение и восстановление»."), true);
            return;
        }
        if (Busy || confirming || !await ConfirmReplacement())
            return;
        if (Path.GetExtension(input).Equals(SessionExtension, StringComparison.OrdinalIgnoreCase))
            await OpenSession(input);
        else
            await LoadRecording(input);
    }

    private async Task OpenSession(string input)
    {
        await Job(T("Checking session…", "Проверяю сессию…"), async token =>
        {
            var location = Path.GetFullPath(input);
            LoadedWorkspace loaded;
            try
            {
                loaded = await Task.Run(() => ReadWorkspace(location, token), token);
            }
            catch (InsufficientMemoryException ex)
            {
                throw new IOException(T("Not enough memory. Save your current work and reopen this session in a fresh window.",
                    "Не хватает памяти. Сохраните текущую работу и откройте сессию после перезапуска программы."), ex);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or EndOfStreamException or NotSupportedException)
            {
                throw new InvalidDataException(T("Cannot open this session. It is damaged or uses an unsupported format.",
                    "Не удалось открыть сессию. Файл повреждён или сохранён в неподдерживаемом формате."), ex);
            }
            token.ThrowIfCancellationRequested();
            RestoreWorkspace(location, loaded);
            Tell(T("Session restored · ", "Сессия восстановлена · ") + location);
            lastFolder = Path.GetDirectoryName(location);
            SavePreferences();
        });
    }

    private async Task<bool> SaveSession(bool saveAs = false)
    {
        if (Busy || audio == null || choosingFile)
            return false;
        string? target = sessionPath;
        if (saveAs || target == null)
        {
            choosingFile = true;
            try
            {
                var fileName = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = T("Save session with audio", "Сохранить сессию со звуком"),
                    SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + SessionExtension,
                    DefaultExtension = SessionExtension[1..],
                    ShowOverwritePrompt = true,
                    FileTypeChoices = [SessionType],
                    SuggestedStartLocation = await StartFolder(sessionPath == null ? lastFolder : Path.GetDirectoryName(sessionPath))
                });
                target = fileName?.TryGetLocalPath();
                if (target == null)
                    return false;
            }
            catch (Exception ex)
            {
                Failure(ex);
                return false;
            }
            finally { choosingFile = false; }
        }
        return await WriteSession(target);
    }

    private async Task<bool> WriteSession(string target)
    {
        bool saved = false;
        await Job(T("Saving session with audio…", "Сохраняю сессию со звуком…"), async token =>
        {
            target = Path.GetFullPath(target);
            if (ManagedRecoveryPath(target) || !Path.GetExtension(target).Equals(SessionExtension, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFullPath(path), target, StringComparison.OrdinalIgnoreCase))
                throw new IOException(T("Choose a new .syllamend file.", "Выберите новый файл .syllamend."));
            long captured = revision;
            var (data, clips) = CaptureWorkspace();
            bool trimmed = await Task.Run(() =>
            {
                var file = EncodeSession(data, clips, token);
                SessionFile.Write(target, file.Manifest, file.Clips, token);
                return file.Trimmed;
            }, token);
            sessionPath = target;
            savedRevision = captured;
            if (!Unsaved) ReleaseRecovery();
            UpdateTitle();
            lastFolder = Path.GetDirectoryName(target);
            saved = true;
            Tell((trimmed ? T("Session saved with shortened edit history · ", "Сессия сохранена с сокращённой историей · ")
                : T("Session saved · ", "Сессия сохранена · ")) + target);
            SavePreferences();
        });
        return saved && !Unsaved;
    }

    private async Task<IStorageFolder?> StartFolder(string? folder)
    {
        if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
        {
            try { return await StorageProvider.TryGetFolderFromPathAsync(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return null;
    }

    private enum SaveChoice { Cancel, Save, Discard }

    private async Task<bool> ConfirmReplacement()
    {
        if (!Unsaved)
            return true;
        if (confirming)
            return false;
        confirming = true;
        try
        {
            Pause();
            var answer = new TaskCompletionSource<SaveChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
            var choice = SaveChoice.Cancel;
            void ChooseAction(SaveChoice value)
            {
                choice = value;
                Dismiss();
            }
            var heading = DialogTitle("session", T("Save changes?", "Сохранить изменения?"));
            var name = Text(DocumentName, 14, Mint, true);
            Help(name, sessionPath ?? path);
            var info = Note(T("The session includes the full audio, processing chain, selections and transcripts. Unsaved changes will be lost.",
                "Сессия включает весь звук, цепочку обработки, выделения и расшифровки. Несохранённые изменения будут потеряны."));
            var cancel = Button(T("Cancel", "Отмена"), T("Continue editing", "Продолжить работу"), Dismiss);
            var discard = Button(T("Discard", "Не сохранять"), T("Continue without saving", "Продолжить без сохранения"),
                () => ChooseAction(SaveChoice.Discard));
            var save = Button(T("Save session", "Сохранить сессию"), T("Save all changes", "Сохранить все изменения"),
                () => ChooseAction(SaveChoice.Save), "session", true);
            Sheet(Rows("36,22,*,36", 10, heading, name, info, Columns("Auto,*,Auto,Auto", 8,
                cancel, new Border(), discard, save)), 545, 225, () => answer.TrySetResult(choice));
            save.Focus();
            var result = await answer.Task;
            return result == SaveChoice.Discard || result == SaveChoice.Save && await SaveSession();
        }
        finally { confirming = false; }
    }

    private async void ConfirmClose()
    {
        if (await ConfirmReplacement())
        {
            closeConfirmed = true;
            Dispatcher.UIThread.Post(Close);
        }
    }
}
