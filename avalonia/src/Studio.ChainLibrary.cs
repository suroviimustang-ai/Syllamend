using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Presets travel between recordings. They never contain PCM or references to a
    // session, its noise profiles, the original file, or a machine's model paths.
    private sealed record ChainPreset(int Version, string Name, SavedStage[] Steps, bool AutomaticProfile,
        Outcome Outcome, double Threshold, int Silence, string Model, string Language);

    private sealed record LibraryEntry(string File, byte[] Bytes, ChainPreset Preset, Stage[] Steps);
    private string? testLibrary;
    private string? LibraryFolder => testLibrary ?? (preferenceFile == null ? null :
        Path.Combine(Path.GetDirectoryName(preferenceFile)!, "Chains"));

    private ChainPreset CapturePreset(string name)
    {
        var steps = Enumerable.Range(0, chain.Count).Select(i => chain[i]).ToArray();
        return new(1, name, steps.Select(step => EncodeStage(step, null)).ToArray(),
            steps.Any(step => step.Profile != null), outcome, vadThreshold, vadSilence, Models[model], Languages[language]);
    }

    private static bool ValidPresetName(string? name) => !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 64 && name == name.Trim() && !name.Any(char.IsControl);

    private static Stage[] DecodePreset(ChainPreset preset)
    {
        if (preset.Version != 1 || !ValidPresetName(preset.Name) || preset.Steps.Length > ProcessingChain.Limit ||
            preset.Steps.Length == 0 && preset.Outcome == Outcome.Audio || !Enum.IsDefined(preset.Outcome) ||
            !Models.Contains(preset.Model) || !SupportsLanguage(preset.Model, preset.Language))
            throw new InvalidDataException("Invalid chain preset.");
        ValidateParameter(Filters.Threshold, preset.Threshold);
        ValidateParameter(Filters.Silence, preset.Silence);
        return preset.Steps.Select(step => DecodeStage(step, null)).ToArray();
    }

    private static LibraryEntry ReadPreset(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length is 0 or > 131072)
            throw new InvalidDataException("Invalid chain size.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        var preset = JsonSerializer.Deserialize<ChainPreset>(bytes, SessionJson)
            ?? throw new InvalidDataException("Empty chain.");
        return new(file, bytes, preset, DecodePreset(preset));
    }

    private static LibraryEntry[] ReadLibrary(string folder, out int skipped)
    {
        skipped = 0;
        if (!Directory.Exists(folder))
            return [];
        var entries = new List<LibraryEntry>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out _))
                continue;
            try { entries.Add(ReadPreset(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                skipped++;
            }
        }
        return entries.OrderBy(e => e.Preset.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private string? ChangeLibrary(string folder, LibraryEntry? existing, ChainPreset? replacement)
    {
        Directory.CreateDirectory(folder);
        // A second editor may be using the same library. Refuse stale writes.
        using var gate = new FileStream(Path.Combine(folder, ".lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        if (existing != null && !ReadPreset(existing.File).Bytes.SequenceEqual(existing.Bytes))
            throw new IOException(T("Library changed. Reopen My chains.", "Библиотека изменилась. Откройте её снова."));
        if (replacement == null)
        {
            File.Delete(existing!.File);
            return null;
        }
        if (!ValidPresetName(replacement.Name))
            throw new IOException(T("Enter a name of up to 64 characters.", "Введите название до 64 символов."));
        if (ReadLibrary(folder, out _).Any(e => e.File != existing?.File &&
                StringComparer.OrdinalIgnoreCase.Equals(e.Preset.Name, replacement.Name)))
            throw new IOException(T("That name is taken. Choose another or use Update.", "Название занято. Выберите другое или нажмите «Обновить»."));
        DecodePreset(replacement);
        string target = existing?.File ?? Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, replacement, SessionJson);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, existing != null);
            return target;
        }
        finally { File.Delete(temp); }
    }

    private void ApplyPreset(LibraryEntry entry, bool append)
    {
        var preset = entry.Preset;
        if (entry.Steps.Length + (append ? chain.Count : 0) > ProcessingChain.Limit ||
            append && entry.Steps.Length == 0)
            return;
        RememberChain();
        if (!append)
        {
            chain.Clear();
            vadThreshold = preset.Threshold;
            vadSilence = preset.Silence;
            outcome = preset.Outcome;
            model = Array.IndexOf(Models, preset.Model);
            language = Array.IndexOf(Languages, preset.Language);
            building = true;
            try { modelBox.SelectedIndex = model; }
            finally { building = false; }
        }
        selectedStep = chain.Count;
        chain.Add(entry.Steps);
        MarkEdited();
        // Recreate the chain controls so Run sees the new recognizer and outcome.
        Dismiss();
        Dismiss();
        OpenChain();
    }

    private void OpenChainLibrary()
    {
        var folder = LibraryFolder;
        var heading = DialogTitle("chain", T("My chains", "Мои цепочки"));
        string placeholder = T("New chain name", "Название новой цепочки");
        var name = new TextBox
        {
            PlaceholderText = placeholder,
            MaxLength = 64,
            Background = CanvasBg,
            Foreground = Ink,
            CornerRadius = new(6)
        };
        AutomationProperties.SetName(name, placeholder);
        var summary = Note(T("Save the current steps, speech settings and final action. Audio and noise samples stay in the session.",
            "Сохраняются этапы, параметры речи и итоговое действие. Звук и образцы шума остаются в сессии."));
        if (Enumerable.Range(0, chain.Count).Any(i => chain[i].Profile != null))
            summary = Note(T("The saved chain will estimate noise automatically. The captured sample stays in this session.",
                "В сохранённой цепочке шум оценивается автоматически. Образец шума останется в этой сессии."), Amber);
        bool canSave = chain.Count > 0 || outcome != Outcome.Audio;
        var entries = Array.Empty<LibraryEntry>();
        var pick = Combo([], -1, T("Saved chains on this computer", "Сохранённые цепочки на этом компьютере"));
        LibraryEntry? Selected() => pick.SelectedIndex >= 0 && pick.SelectedIndex < entries.Length
            ? entries[pick.SelectedIndex] : null;
        var preview = new StackPanel { Spacing = 7 };
        var details = new ScrollViewer { Content = preview };
        var status = Note("", Mint);
        void Notice(string text, bool warning = false)
        {
            status.Text = text;
            status.Foreground = warning ? Amber : Mint;
            Help(status, text);
        }

        Action<string?, string?> refresh = null!;
        var save = Button(T("Save current", "Сохранить текущую"), T("Save the open chain under a new name",
            "Сохранить открытую цепочку под новым названием"), () => Commit(null, CapturePreset(name.Text?.Trim() ?? "")), "session");
        save.IsEnabled = canSave && folder != null;
        var rename = Button(T("Rename", "Переименовать"), T("Give the saved chain another name", "Сменить название в библиотеке"),
            () => Confirm(LibraryAction.Rename));
        var update = Button(T("Update", "Обновить"), T("Overwrite this saved chain with the steps currently open in the editor",
            "Записать текущие настройки редактора вместо выбранной цепочки в библиотеке"), () => Confirm(LibraryAction.Update));
        var delete = Button(T("Delete", "Удалить"), T("Delete only this library entry", "Удалить только выбранную запись библиотеки"),
            () => Confirm(LibraryAction.Delete), "remove");
        var append = Button(T("Append steps", "Добавить этапы"), T("Append filters, keeping your current speech settings and final action",
            "Добавить фильтры в конец, сохранив текущие настройки речи и итоговое действие"), () =>
        {
            if (Selected() is { } entry) ApplyPreset(entry, true);
        }, "plus");
        var load = Button(T("Load chain", "Загрузить цепочку"), T("Replace the editor steps and speech settings. This leaves the current audio unchanged.",
            "Заменить этапы и настройки речи в редакторе. Звук останется без изменений."), () =>
        {
            if (Selected() is { } entry) ApplyPreset(entry, false);
        }, "chain", true);

        void Display()
        {
            var selected = Selected();
            rename.IsEnabled = delete.IsEnabled = load.IsEnabled = selected != null;
            update.IsEnabled = canSave && selected != null;
            append.IsEnabled = selected != null && selected.Steps.Length > 0 &&
                selected.Steps.Length + chain.Count <= ProcessingChain.Limit;
            details.Offset = default;
            preview.Children.Clear();
            if (selected == null)
            {
                preview.Children.Add(Note(T("Save a chain here, then use it on other recordings.",
                    "Сохраните здесь цепочку, чтобы применять её к другим записям.")));
                return;
            }
            var preset = selected.Preset;
            if (preset.AutomaticProfile)
                preview.Children.Add(Note(T("Automatic noise estimation. Capture a fresh sample if needed.",
                    "Автоматическая оценка шума. При необходимости захватите новый образец."), Amber));
            for (int i = 0; i < selected.Steps.Length; i++)
            {
                var stage = selected.Steps[i];
                var title = Text($"{i + 1:00}    {stage.Filter.Name.In(ru)}", 13, stage.Enabled ? Ink : Muted);
                var level = Text(stage.Enabled ? stage.Summary(ru) : T("Bypassed", "Пропущен"), 13, stage.Active ? Mint : Muted);
                preview.Children.Add(Columns("*,Auto", 8, title, level));
            }
            string result = preset.Outcome == Outcome.Audio ? T("Audio only", "Только звук") :
                $"Silero   ·   {preset.Threshold:0.00}   ·   {preset.Silence} {T("ms", "мс")}";
            if (preset.Outcome == Outcome.Text)
            {
                int recognizer = Array.IndexOf(Models, preset.Model);
                result += "    →    " + ModelNames[recognizer] +
                    (recognizer < 3 ? " · " + preset.Language.ToUpperInvariant() : "");
            }
            preview.Children.Add(Note(result, Mint));
            if (chain.Count + selected.Steps.Length > ProcessingChain.Limit)
                preview.Children.Add(Note(T("Appending would exceed 32 steps.", "При добавлении получится больше 32 этапов."), Amber));
        }

        void Refresh(string? selected = null, string? message = null)
        {
            try
            {
                if (folder == null)
                    throw new IOException(T("No user folder available.", "Папка пользователя недоступна."));
                entries = ReadLibrary(folder, out int skipped);
                pick.ItemsSource = entries.Length > 0 ? entries.Select(e => e.Preset.Name).ToArray() :
                    new[] { T("No chains saved yet", "Пока нет сохранённых цепочек") };
                pick.IsEnabled = entries.Length != 0;
                pick.SelectedIndex = Math.Max(0, Array.FindIndex(entries, e => e.File == selected));
                if (skipped > 0)
                    Notice(T($"Skipped unreadable presets · {skipped}", $"Пропущено повреждённых цепочек · {skipped}"), true);
                else
                    Notice(message ?? (canSave ? T("Load replaces the editor settings. Append adds filters only.",
                        "Загрузка заменит настройки в редакторе. Добавление перенесёт только фильтры.") :
                        T("Add a step or choose a speech task to save a new chain.", "Чтобы сохранить новую цепочку, добавьте этап или задачу поиска речи.")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                entries = [];
                pick.IsEnabled = false;
                Notice(ex.Message, true);
            }
            Display();
        }

        void Commit(LibraryEntry? existing, ChainPreset? preset)
        {
            if (folder == null) return;
            try
            {
                var selected = ChangeLibrary(folder, existing, preset);
                if (existing == null) name.Text = "";
                refresh(selected, preset == null ? T("Chain deleted", "Цепочка удалена") :
                    T("Saved · ", "Сохранено · ") + preset.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                Notice(T("Could not update the library. ", "Не удалось изменить библиотеку. ") + ex.Message, true);
            }
        }

        void Confirm(LibraryAction action)
        {
            if (Selected() is not { } selected) return;
            var preset = selected.Preset;
            var title = action switch
            {
                LibraryAction.Rename => T("Rename chain", "Переименовать цепочку"),
                LibraryAction.Update => T("Overwrite saved chain?", "Перезаписать цепочку?"),
                _ => T("Delete saved chain?", "Удалить сохранённую цепочку?")
            };
            var edit = new TextBox { Text = preset.Name, MaxLength = 64, Foreground = Ink, Background = CanvasBg };
            Control prompt = action == LibraryAction.Rename ? edit : Note(action == LibraryAction.Update
                ? T($"Replace “{preset.Name}” with the current editor settings?", $"Заменить «{preset.Name}» текущими настройками редактора?")
                : T($"Remove “{preset.Name}” from My chains?", $"Удалить «{preset.Name}» из библиотеки?"), Ink);
            var cancel = Button(T("Cancel", "Отмена"), T("Keep saved version", "Оставить сохранённый вариант"), Dismiss);
            var accept = Button(action == LibraryAction.Delete ? T("Delete", "Удалить") : T("Save", "Сохранить"), title, () =>
            {
                Dismiss();
                Commit(selected, action switch
                {
                    LibraryAction.Rename => preset with { Name = edit.Text?.Trim() ?? "" },
                    LibraryAction.Update => CapturePreset(preset.Name),
                    _ => null
                });
            }, primary: true);
            Sheet(Rows("36,*,36", 12, DialogTitle("chain", title), prompt, Row(8, cancel, accept)), 535, 204);
            if (action == LibraryAction.Rename) { edit.Focus(); edit.SelectAll(); }
        }

        refresh = Refresh;
        pick.SelectionChanged += (_, _) => Display();
        Refresh();
        var top = Columns("*,Auto", 8, name, save);
        var selector = Columns("*,Auto,Auto,Auto", 6, pick, rename, update, delete);
        var bottom = Columns("*,Auto,Auto", 8, new Border(), append, load);
        Sheet(Rows("36,38,36,1,36,*,38,36", 9, heading, summary, top, new Border { Background = Edge },
            selector, Box(details, HeaderBg, new(14, 12), 8), status, bottom), 720, 490);
    }

    private enum LibraryAction { Rename, Update, Delete }
}
