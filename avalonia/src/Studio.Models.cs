using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private sealed class ModelNeeded(string id, string message) : InvalidOperationException(message)
    {
        public string Id { get; } = id;
    }

    private async Task RequireModel(string id, CancellationToken token)
    {
        if (engine.Inventory == null)
            await engine.Inspect(token);
        var entry = engine.Inventory?.FirstOrDefault(m => m.Id == id);
        if (entry?.Installed == true)
            return;
        throw new ModelNeeded(id, T($"Install {entry?.Name ?? id} in Models before starting.",
            $"Установите {entry?.Name ?? id} в разделе «Модели» перед запуском."));
    }

    private async Task CheckRecognizer(CancellationToken token)
    {
        if (model == 5)
        {
            if (!HasVoskModel(engine.CustomVosk))
                throw new ModelNeeded("vosk-custom", T("Choose a Vosk folder under Models.", "Выберите папку Vosk в разделе «Модели»."));
            return;
        }
        await RequireModel(RecognizerId(model), token);
    }

    private void ManageModels() => RefreshModels(null);

    private void OfferModel(ModelNeeded missing)
    {
        var openModels = Button(T("Open Models", "Открыть модели"), T("Review the model before installing",
            "Посмотреть описание и размер модели перед установкой"), () =>
        {
            Dismiss();
            RefreshModels(null, missing.Id);
        }, "open", true);
        var note = Note(T("Your settings are unchanged. After connecting the model, run the task again.",
            "Настройки сохранены. После подключения модели повторите запуск."));
        Sheet(Rows("36,Auto,*,36", 10, DialogTitle("scan", T("Model required", "Требуется модель")),
            Note(missing.Message, Amber), note, openModels), 520, 224);
    }

    private async void RefreshModels(string? downloaded, string? requested = null)
    {
        if (Busy)
            return;
        await Job(T("Checking local models…", "Проверяю локальные модели…"), async token =>
        {
            var state = await engine.Inspect(token);
            token.ThrowIfCancellationRequested();
            if (downloaded != null && state.Models.Any(m => m.Id == downloaded && m.Installed))
            {
                int index = RecognizerIndex(downloaded);
                if (index >= 0)
                    (chainRecognizer ?? modelBox).SelectedIndex = index;
            }
            ShowInventory(state, requested);
            Tell("");
        });
    }

    private void ShowInventory(Reply state, string? requested = null)
    {
        var rows = new StackPanel { Spacing = 5 };
        var location = Text(state.Directory ?? "", 12, Muted);
        void Report(string text)
        {
            location.Text = text;
            Help(location, text);
        }
        Report(state.Directory ?? "");
        var info = Note(T("Install verifies files and selects a downloaded recognizer. After importing ZIP packs, choose Use on the model you want. Source opens a website.",
            "При установке файлы проверяются, а скачанная модель распознавания выбирается автоматически. После импорта ZIP нажмите «Выбрать». «Источник» открывает сайт."));
        var selectors = new List<(Button Button, int Index)>();
        void RefreshSelectors()
        {
            foreach (var (button, index) in selectors)
            {
                bool current = model == index;
                string label = current ? T("Selected", "Выбрана") : T("Use", "Выбрать");
                Style(button, current ? Tinted : Raised, current ? Mint : Ink, label);
                AutomationProperties.SetName(button, label);
                button.IsEnabled = !current;
            }
        }
        foreach (var entry in state.Models.OrderByDescending(entry => entry.Id == requested))
        {
            var title = Text(entry.Name, 13, Ink, true);
            Help(title, entry.Source + "\n" + entry.Path);
            var size = Text($"{entry.Bytes / 1048576d:0.#} {T("MiB", "МиБ")}", 12, Muted);
            int index = RecognizerIndex(entry.Id);
            Button use;
            if (!entry.Installed)
                use = Button(T("Install", "Установить"), entry.Source, () => InstallModels(entry.Id, null), primary: true);
            else if (index >= 0)
            {
                use = Button(T("Use", "Выбрать"), T("Select for speech recognition", "Выбрать для распознавания речи"), () =>
                {
                    (chainRecognizer ?? modelBox).SelectedIndex = index;
                    RefreshSelectors();
                    Report(T("Recognition · ", "Распознавание · ") + entry.Name);
                });
                selectors.Add((use, index));
            }
            else
            {
                use = Button(T("Ready", "Готово"), entry.Path, () => { });
                use.IsEnabled = false;
            }
            use.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetAutomationId(use, $"model-{entry.Id}");
            var source = ModelSourceButton(entry, Report);
            var copy = Button("", T("Copy model source", "Скопировать ссылку на источник") + "\n" + entry.Source,
                async () =>
                {
                    try
                    {
                        if (Clipboard != null)
                        {
                            await Clipboard.SetTextAsync(entry.Source);
                            Report(T("Copied · ", "Скопировано · ") + entry.Source);
                        }
                        else Report(T("Clipboard unavailable.", "Буфер обмена недоступен."));
                    }
                    catch (Exception ex) { Report(ex.Message); }
                }, "copy");
            var folder = ModelFolderButton(state.Directory, entry, Report);
            var details = Rows("Auto,Auto", 0, title, Text(ModelPurpose(entry.Id), 11, Muted));
            var line = Columns("*,94,Auto,Auto,Auto,122", 8, details, size, source, copy, folder, use);
            rows.Children.Add(Box(line, entry.Id == requested ? Tinted : CanvasBg, new(11, 4), 6));
        }
        RefreshSelectors();
        var zip = Button(T("Import ZIP", "Импорт ZIP"), T("Import offline Syllamend model packs", "Проверить и подключить локальные пакеты Syllamend"),
            async () =>
            {
                try
                {
                    var selected = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = T("Import up to six model packs", "Импорт до шести пакетов моделей"),
                        FileTypeFilter = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }],
                        AllowMultiple = true
                    });
                    string[] paths = selected.Select(x => x.TryGetLocalPath()).OfType<string>().ToArray();
                    if (paths.Length > 6)
                        Report(T("Choose up to six ZIP files at once.", "Выберите до шести ZIP за один раз."));
                    else if (paths.Length > 0)
                        InstallModels(null, paths);
                }
                catch (Exception ex) { Report(ex.Message); }
            }, "open");
        var custom = Button(T("Vosk folder…", "Папка Vosk…"), engine.CustomVosk ??
            T("Select an extracted Vosk model", "Выбрать распакованную модель Vosk"), async () =>
            {
                try
                {
                    var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    {
                        Title = T("Select Vosk model folder", "Выберите папку модели Vosk")
                    });
                    if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } directory)
                        return;
                    if (!HasVoskModel(directory))
                    {
                        Report(T("Model incomplete. Check the files in am, conf and graph.",
                            "Модель неполная. Проверьте файлы в папках am, conf и graph."));
                        return;
                    }
                    engine.CustomVosk = directory;
                    (chainRecognizer ?? modelBox).SelectedIndex = 5;
                    RefreshSelectors();
                    SavePreferences();
                    Report(directory);
                }
                catch (Exception ex) { Report(ex.Message); }
            }, "open");
        if (requested == "vosk-custom") custom.Background = Tinted;
        var downloads = ModelFolderButton(state.Directory, null, Report);
        var footer = Columns("Auto,*,Auto,Auto", 9, downloads, location, custom, zip);
        Sheet(Rows("36,Auto,*,38", 10, DialogTitle("save", T("Local models", "Локальные модели")), info,
            new ScrollViewer { Content = rows }, footer), 850, 660);
    }

    private static bool HasVoskModel(string? directory)
    {
        if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory))
            return false;
        bool Has(string file) => File.Exists(Path.Combine(directory, file));
        // Vosk distributes either one combined graph or two separate graphs.
        return Has("am/final.mdl") && Has("conf/model.conf") && Has("conf/mfcc.conf") &&
            (Has("graph/HCLG.fst") || (Has("graph/HCLr.fst") && Has("graph/Gr.fst")));
    }

    private async void InstallModels(string? id, string[]? paths)
    {
        if (Busy)
            return;
        var name = engine.Inventory?.FirstOrDefault(m => m.Id == id)?.Name ?? id;
        var title = name == null ? T("Installing models…", "Установка моделей…")
            : T($"Installing {name}…", $"Установка {name}…");
        var label = Note(title);
        var bar = new ProgressBar { IsIndeterminate = true, Height = 6, Foreground = Mint };
        var action = Button(T("Cancel", "Отмена"), T("Stop the current installation", "Прервать установку"), () => job?.Cancel());
        Sheet(Rows("*,12,36", 12, label, bar, action), 540, 170);
        bool installed = false;
        await Job(title, async token =>
        {
            var progress = new Progress<Download>(value =>
            {
                label.Text = value.Phase switch
                {
                    "checking" => T("Checking files…", "Проверка файлов…"),
                    "downloading" => $"{name}   ·   {value.Downloaded / 1048576d:0.0} / {value.Total / 1048576d:0.0} {T("MiB", "МиБ")}",
                    _ => title
                };
                bar.IsIndeterminate = value.Total <= 0;
                bar.Value = 100d * value.Downloaded / Math.Max(1, value.Total);
            });
            await engine.Install(id, paths, progress, token);
            token.ThrowIfCancellationRequested();
            installed = true;
            Tell(T("Model installed", "Модель подключена"));
        });
        if (closing)
            return;
        Dismiss();
        if (error && id != null)
        {
            // Keep the original report and inventory visible until the user explicitly retries.
            var reason = new ScrollViewer { Content = Note(message, Amber) };
            var retry = Button(T("Retry", "Повторить"), T("Retry using the download cache", "Продолжить загрузку из кэша"), () =>
            {
                Dismiss();
                InstallModels(id, null);
            }, "undo", true);
            var help = Note(T("Retry reuses cached files when available. You can also import an offline ZIP pack.",
                "При повторной попытке программа использует файлы из кэша. Можно также импортировать готовый ZIP."));
            Sheet(Rows("36,*,Auto", 12, DialogTitle("save", T("Installation failed", "Ошибка установки")),
                reason, Columns("*,Auto", 12, help, retry)), 580, 258);
            return;
        }
        Dismiss();
        if (error)
        {
            Sheet(Rows("36,*", 12, DialogTitle("save", T("Installation failed", "Ошибка установки")), Note(message, Amber)), 520, 210);
            return;
        }
        // A ZIP import may contain several recognizers. Keep the current choice for imports.
        RefreshModels(installed ? id : null);
    }
}
