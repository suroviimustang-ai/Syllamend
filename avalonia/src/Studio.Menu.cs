using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private readonly List<(Control Item, Func<bool> Enabled)> actions = [];

    private void EnableDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            e.DragEffects = !Busy && !InDialog && e.DataTransfer.TryGetFiles()?.Any() == true
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(this, async (_, e) =>
        {
            e.Handled = true;
            if (!Busy && !InDialog && e.DataTransfer.TryGetFiles()?.FirstOrDefault() is IStorageFile item &&
                item.TryGetLocalPath() is { } input)
                await OpenInput(input);
        });
    }

    private Control MainMenu()
    {
        actions.Clear();
        bool Idle() => !Busy;
        bool Loaded() => audio != null;
        bool Ready() => Loaded() && Idle();
        bool Active() => Ready() && bus != Bus.Difference;
        bool Marked() => Ready() && timeline.Selected >= 0;
        bool Selected() => Active() && timeline.Range != null;
        bool HasText() => Ready() && timeline.Phrases.Any(p => !string.IsNullOrWhiteSpace(p.Text));
        MenuItem Item(string caption, Action run, Func<bool>? enabled = null, string? shortcut = null)
        {
            var item = new MenuItem { Header = caption, FontSize = 13 };
            if (shortcut != null)
                item.InputGesture = KeyGesture.Parse(shortcut);
            item.Click += (_, _) => run();
            if (enabled != null)
                actions.Add((item, enabled));
            return item;
        }

        static MenuItem GroupMenu(string name, params Control[] items) => new()
        {
            Header = name,
            FontSize = 13,
            Padding = new(8, 3),
            ItemsSource = items,
            Foreground = Muted
        };
        var menu = new Menu { Background = CanvasBg, VerticalAlignment = VerticalAlignment.Center };
        var autoScale = new MenuItem
        {
            Header = T("Auto scale waveforms", "Автомасштабирование осциллограмм"),
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = timeline.AutoScale,
            FontSize = 13
        };
        Help(autoScale, T("Fit each visible lane to its own peak. Turn off to compare levels on a shared scale. Audio stays unchanged.",
            "По высоте каждой дорожки. Выключите для сравнения амплитуд в едином масштабе. Громкость звука не меняется."));
        autoScale.Click += (_, _) =>
        {
            timeline.SetAutoScale(autoScale.IsChecked);
            View(false);
            SavePreferences();
        };
        menu.Items.Add(GroupMenu(T("File", "Файл"),
            Item(T("Open audio or session…", "Открыть запись или сессию…"), Open, Idle, "Ctrl+O"),
            Item(T("Open session…", "Открыть сессию…"), () => PickInput(true), Idle, "Ctrl+Shift+O"),
            Item(T("Save session", "Сохранить сессию"), async () => await SaveSession(), Ready, "Ctrl+S"),
            Item(T("Save session as…", "Сохранить сессию как…"), async () => await SaveSession(true), Ready, "Ctrl+Shift+S"),
            Item(T("Autosave and recovery…", "Автосохранение и восстановление…"), () => RecoveryPanel(), Idle),
            new Separator(),
            Item(T("Export audio…", "Экспорт звука…"), Save, Ready, "Ctrl+E"),
            new Separator(),
            Item(T("Save transcript · TXT", "Сохранить текст · TXT"), () => SaveText("txt"), HasText),
            Item(T("Save subtitles · SRT", "Сохранить субтитры · SRT"), () => SaveText("srt"), HasText),
            Item(T("Save markers · JSON", "Сохранить метки · JSON"), () => SaveText("json"), Ready),
            new Separator(),
            Item(T("Save transcript editor · TXT", "Сохранить текст редактора · TXT"), () => SaveText("draft"), () => Ready() && HasDraft),
            Item(T("Save latest run · SRT", "Сохранить последний запуск · SRT"), () => SaveText("latest"), () => Ready() && HasRun),
            new Separator(), Item(T("Exit", "Выход"), Close, null, "Ctrl+Q")));
        menu.Items.Add(GroupMenu(T("Edit", "Правка"),
            Item(T("Undo", "Отменить"), UndoProcessing, () => past.Count > 0 && Idle(), "Ctrl+Z"),
            Item(T("Redo", "Повторить"), RedoProcessing, () => future.Count > 0 && Idle(), "Ctrl+Y"),
            Item(T("Transcript editor…", "Редактор расшифровок…"), EditTranscript, Ready),
            Item(T("Find in transcript…", "Поиск по расшифровке…"), FindTranscript,
                () => Ready() && timeline.Phrases.Length > 0, "Ctrl+F"),
            Item(T("Edit selected phrase…", "Изменить текст реплики…"), () => PhraseEditor(false), Marked),
            Item(T("Add speech marker…", "Добавить метку речи…"), () => PhraseEditor(true), Selected),
            Item(T("Remove speech marker", "Удалить метку речи"), DeletePhrase, Marked),
            Item(T("Copy transcript", "Копировать расшифровку"), CopyText, HasText),
            Item(T("Transcript history…", "История расшифровок…"), ShowHistory, () => Ready() && transcriptHistory.Count > 0),
            Item(T("Clear selection", "Снять выделение"), ClearSelection, Loaded, "Escape")));
        menu.Items.Add(GroupMenu(T("View", "Вид"),
            Item(T("Waveform", "Осциллограмма"), () => View(false)),
            Item(T("Spectrogram", "Спектрограмма"), () => View(true)),
            autoScale,
            Item(T("Taller waveforms · Alt + wheel up", "Выше · Alt + колесо вверх"), () => timeline.AdjustGain(1),
                () => Loaded() && !spectrum && timeline.DisplayGain < Timeline.MaximumGain),
            Item(T("Shorter waveforms · Alt + wheel down", "Ниже · Alt + колесо вниз"), () => timeline.AdjustGain(-1),
                () => Loaded() && !spectrum && timeline.DisplayGain > Timeline.MinimumGain),
            Item(T("Reset vertical zoom", "Сброс масштаба по высоте"), () => timeline.SetGain(1), Loaded, "Alt+0"),
            new Separator(),
            Item(T("Zoom in", "Увеличить"), () => timeline.Zoom(2), Loaded),
            Item(T("Zoom out", "Уменьшить"), () => timeline.Zoom(.5), Loaded),
            Item(T("Fit selection", "Показать выделение"), timeline.ShowSelection, () => timeline.Range != null, "Z"),
            Item(T("Fit recording", "Вся дорожка"), () => timeline.Zoom(0), Loaded, "F"),
            Item(ru ? "English" : "Русский", SwitchLanguage, Idle)));
        menu.Items.Add(GroupMenu(T("Process", "Обработка"),
            Item(T("Processing chain…", "Цепочка обработки…"), OpenChain, Ready, "Ctrl+K"),
            Item(T("Filter settings…", "Настройки фильтра…"), EditFilter, Ready),
            Item(T("Apply filter", "Применить фильтр"), RenderClean, () => render.IsEnabled),
            Item(T("Normalize…", "Нормализация…"), () => { methodBox.SelectedIndex = 10; EditFilter(); }, Ready),
            new Separator(),
            Item(T("Speech settings…", "Параметры поиска речи…"), SpeechOptions, Idle),
            Item(T("Find speech", "Найти речь"), () => Analyze(false), Active),
            Item(T("Find speech in selection", "Найти речь в выделении"), DetectSelection, Selected),
            Item(T("Transcribe selection", "Распознать выделение"), TranscribeSelection, Selected),
            Item(T("Transcribe all", "Распознать всё"), () => Analyze(true), Active),
            Item(T("Find similar voice…", "Найти похожий голос…"), FindVoice, Active),
            Item(T("Find sound events…", "Найти звуки…"), EventsDialog, Active),
            Item(T("Sound search results…", "Результаты поиска звуков…"), ShowEvents,
                () => Ready() && timeline.Events.Length > 0),
            Item(T("Speech intelligibility…", "Разборчивость речи…"), AssessSpeech, Ready),
            new Separator(), Item(T("Models…", "Модели…"), ManageModels, Idle),
            Item(T("Cancel task", "Отменить задачу"), () => job?.Cancel(), () => Busy)));
        menu.Items.Add(GroupMenu(T("Help", "Справка"),
            Item(T("About Syllamend…", "О программе…"), About),
            Item(T("Project on GitHub", "Проект на GitHub"), OpenProject),
            Item(T("Open example", "Открыть пример"), async () => { if (await ConfirmReplacement()) await Demo(); }, Idle)));

        Button Link(string name, string tip, Action click, Func<bool> enabled)
        {
            var item = Button(name, tip, click);
            item.Height = 26;
            item.Padding = new(8, 0);
            item.Background = Brushes.Transparent;
            item.Foreground = Muted;
            item.FontSize = 12;
            actions.Add((item, enabled));
            return item;
        }
        var voice = Link(T("Similar voice", "Похожий голос"), T("Select at least one second of one speaker, then search",
            "Выделите от одной секунды речи одного человека и запустите поиск"), FindVoice, Active);
        var sounds = Link(T("Sound search", "Поиск звуков"), T("Find events by description with FlexSED", "Поиск событий по описанию через FlexSED"), EventsDialog, Active);
        var scores = Link(T("Intelligibility", "Разборчивость"), T("Compare estimates on A and B using SQUIM", "Сравнить оценки SQUIM на A и B"), AssessSpeech, Ready);
        var models = Link(T("Models", "Модели"), T("View and install local models", "Просмотр и установка моделей"), ManageModels, Idle);
        return Box(Columns("*,Auto", 4, menu, Row(3, voice, sounds, scores, Divider(), models)), CanvasBg, new(9, 0));
    }

    private const string ProjectUrl = "https://github.com/suroviimustang-ai/Syllamend";

    private async void OpenProject()
    {
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri(ProjectUrl)))
                Tell(T("Open in a browser · ", "Откройте в браузере · ") + ProjectUrl, true);
        }
        catch (Exception e) { Failure(e); }
    }

    private void About()
    {
        var description = Note(T("Syllamend 0.6 · Avalonia for Windows. Processing and speech recognition use the local engine.",
            "Syllamend 0.6 · Avalonia для Windows. Обработка и распознавание выполняются локально."));
        var guide = Note(T("Drag on a waveform to select an interval. Use Ctrl+K to build a chain. Choose an input and output, then preview or run.\n\nSpace    Play or pause\n1 / 2 / 3    Original, processed, removed\nL    Repeat     Z    Fit selection     F    Fit track\nCtrl+S    Save session     Ctrl+E    Export audio\nCtrl+Shift+S    Save as     Ctrl+Z / Ctrl+Y    Undo / redo",
            "Потяните по осциллограмме для выделения. По Ctrl+K откройте цепочку, выберите вход и результат. Прослушайте фрагмент или запустите обработку.\n\nПробел    Пуск или пауза\n1 / 2 / 3    Исходник, обработка, разница\nL    Повтор     Z    Выделение     F    Вся запись\nCtrl+S    Сохранить сессию     Ctrl+E    Экспорт звука\nCtrl+Shift+S    Сохранить как     Ctrl+Z / Ctrl+Y    Отмена / повтор"), Ink);
        guide.Text += T("\nCtrl+F    Find in transcript     Alt + wheel    Vertical zoom",
            "\nCtrl+F    Поиск по тексту     Alt + колесо    Масштаб по высоте");
        var credits = Note("MatSoftAI · GPL-3.0-only\n" +
            T("Dependencies and models have separate licenses.", "У библиотек и моделей отдельные лицензии."));
        Sheet(Rows("36,Auto,*,Auto", 12, DialogTitle("wave", "Syllamend"), description,
            new ScrollViewer { Content = guide },
            Columns("*,Auto", 8, credits, Button("GitHub", ProjectUrl, OpenProject))), 585, 407);
    }
}
