using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private readonly Bitmap logo = new(AssetLoader.Open(new Uri("avares://Syllamend.Avalonia/Assets/logo.png")));
    private readonly Timeline timeline = new() { ClipToBounds = true };
    private Button open = null!, saveProject = null!, export = null!, languageButton = null!, wave = null!, fft = null!;
    private Button play = null!, pause = null!, stop = null!, loop = null!, original = null!, clean = null!, delta = null!;
    private Button detect = null!, transcribe = null!, render = null!, cancel = null!, copy = null!, all = null!;
    private TextBlock file = null!, format = null!, clock = null!, length = null!, status = null!, regionCount = null!;
    private TextBlock amount = null!, sourceLabel = null!, renderLabel = null!, rangeInfo = null!;
    private CheckBox level = null!;
    private CheckBox batchBox = null!;
    private bool batch = true;
    private Slider slider = null!;
    private ComboBox channelBox = null!, methodBox = null!, modelBox = null!, languageBox = null!;
    private ListBox lines = null!;
    private Border indicator = null!;
    private bool building;
    private bool compact;

    private void BuildLayout()
    {
        building = true;
        if (timeline.Parent is Panel parent)
            parent.Children.Remove(timeline);
        timeline.Ru = ru;
        ToolTip.SetTip(timeline, T("Drag to select · Wheel to zoom · Shift + wheel to pan · Right-click to fit",
            "Потяните для выделения · Колесо — масштаб · Shift + колесо — прокрутка · Правая кнопка — вся дорожка"));
        var header = Header();
        var tools = Toolbar();
        var bottom = Columns(compact ? "*,314" : "*,360", 1, Transcript(), Cleanup());
        var foot = Footer();
        var body = Rows(compact ? "28,52,50,*,230,30" : "30,58,56,*,267,34", 1,
            MainMenu(), header, tools, timeline, bottom, foot);
        body.Background = Edge;
        if (host.Children.Count == 0)
            host.Children.Add(body);
        else
        {
            body.IsHitTestVisible = !InDialog;
            host.Children[0] = body;
        }
        building = false;
        Refill();
        State();
    }

    private Border Header()
    {
        var logoView = new Image { Source = logo, Width = 34, Height = 34 };
        var brand = Row(9, logoView, Text("Syllamend", 19, Ink, true));
        file = Text("", 14, Ink, true);
        format = Text("", 12, Muted);
        var identity = Rows("20,18", 0, file, format);
        identity.VerticalAlignment = VerticalAlignment.Center;
        wave = Button(T("Waveform", "Волна"), T("Show waveforms", "Показать осциллограммы"), () => View(false), "wave");
        fft = Button(compact ? T("Spectrum", "Спектр") : T("Spectrogram", "Спектрограмма"),
            T("Show time and frequency", "Показать частоты во времени"), () => View(true), "fft");
        open = Button(T("Open", "Открыть"), T("Open audio or a .syllamend session  ·  Ctrl+O",
            "Открыть запись или сессию .syllamend  ·  Ctrl+O"), Open, "open");
        saveProject = Button(compact ? "" : T("Save", "Сохранить"), T(
            "Save session · Ctrl+S\nIncludes full audio, chains, selections and transcripts. Ctrl+Shift+S saves a copy.",
            "Сохранить сессию · Ctrl+S\nВнутри весь звук, цепочки, выделения и тексты. Ctrl+Shift+S — сохранить как."),
            async () => await SaveSession(), "session");
        Avalonia.Automation.AutomationProperties.SetName(saveProject, T("Save session", "Сохранить сессию"));
        export = Button(T("Export", "Экспорт"), T("Export A, B or a selection · Ctrl+E", "Экспорт A, B или выделения · Ctrl+E"),
            Save, "save", true);
        languageButton = Button(ru ? "EN" : "RU", ru ? "Switch to English" : "Переключить на русский", SwitchLanguage);
        var right = Row(compact ? 5 : 8, Group(wave, fft), Divider(), open, saveProject, export, languageButton);
        return Box(Columns("Auto,Auto,*,Auto", compact ? 11 : 18, brand, Divider(), identity, right), HeaderBg, new(17, 0));
    }

    private Border Toolbar()
    {
        play = Button("", T("Play  ·  Space", "Воспроизвести  ·  Пробел"), Play, "play", true);
        play.Width = 43;
        pause = Button("", T("Pause  ·  Space", "Пауза  ·  Пробел"), Pause, "pause");
        stop = Button("", T("Stop  ·  Home", "Стоп  ·  Home"), Stop, "stop");
        loop = Button("", T("Loop selection  ·  L", "Повторять выделение  ·  L"), ToggleRepeat, "loop");
        clock = Text("", compact ? 17 : 20, Ink, true);
        clock.FontFamily = Mono;
        length = Text("", 14, Muted);
        length.FontFamily = Mono;
        length.IsVisible = !compact;
        var player = Row(compact ? 6 : 10, Row(4, play, pause, stop, loop), clock, length);
        channelBox = Combo(Channels(), channel + 1,
            T("Listen, clean and transcribe this channel. Export preserves every channel.",
              "Канал для прослушивания, очистки и распознавания. В экспорт попадут все каналы."), compact ? 122 : 144);
        channelBox.SelectionChanged += (_, _) =>
        {
            if (building || channelBox.SelectedIndex < 0)
                return;
            SwitchSpeechChannel(channelBox.SelectedIndex - 1);
        };
        var zoomOut = Button("", T("Zoom out", "Уменьшить"), () => timeline.Zoom(.5), "minus");
        var zoomIn = Button("", T("Zoom in", "Увеличить"), () => timeline.Zoom(2), "plus");
        var fit = Button("", T("Fit recording · F", "Вся дорожка · F"), () => timeline.Zoom(0), "fit");
        var zoom = Row(3, zoomOut, zoomIn, fit);
        var tools = Row(compact ? 8 : 14, player, Divider(), channelBox, zoom);
        original = Button("", T("Listen to original · 1", "Слушать исходник · 1"), () => Listen(Bus.A));
        clean = Button("", T("Listen to B · 2", "Слушать результат · 2"), () => Listen(Bus.B));
        delta = Button("", T("Listen for lost speech in A − B, before matching levels · 3",
            "Проверьте, не пропали ли слова. Разница A − B до выравнивания · 3"), () => Listen(Bus.Difference));
        foreach (var key in new[] { original, clean, delta })
        {
            key.Width = double.NaN;
            key.Padding = new(compact ? 8 : 13, 0);
        }
        return Box(Columns("*,Auto", 5, tools, Group(original, clean, delta)), PanelBg, new(17, 0));
    }

    private Border Transcript()
    {
        regionCount = Text("", 13, Mint, true);
        sourceLabel = Text("", 12, Muted);
        var title = Columns("Auto,Auto,Auto,*", 9, Icon("text", Mint, 19), Text(T("Transcript", "Расшифровка"), 16, Ink, true),
            regionCount, sourceLabel);
        all = Button(T("Full track", "Вся запись"), T("Clear selection and return to start · Esc",
            "Снять выделение и вернуться в начало · Esc"), ClearSelection);
        copy = Button("", T("Copy all lines and time codes", "Скопировать текст с метками времени"), CopyText, "copy");
        vadButton = Button("", T("Speech threshold and pause length", "Порог речи и длительность паузы"), SpeechOptions, "scan");
        var head = Columns("*,Auto", 5, title, Row(5, vadButton, TranscriptButton(), copy, all));
        lines = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new(0),
            Padding = new(0),
            ItemTemplate = new FuncDataTemplate<Phrase>((item, _) =>
            {
                // A recycled container briefly has no item when loading a new file.
                if (item == null)
                    return new Border();
                var time = Text(Timeline.Time(item.Start), 13, Mint);
                time.FontFamily = Mono;
                bool review = NeedsReview(item);
                var label = string.IsNullOrWhiteSpace(item.Text)
                    ? item.Segments == null ? T("Speech detected", "Обнаружена речь") : T("No speech recognized", "Речь не распознана")
                    : item.Text;
                var content = Text(item.Error ?? (review ? "△  " + label : label),
                    13.5, item.Error != null || review ? Amber : string.IsNullOrWhiteSpace(item.Text) ? Muted : Ink);
                Help(content, review ? ReviewNote(item) : content.Text!);
                var line = Columns("16,78,*", 8, Icon("play", Muted, 13), time, content);
                line.Height = 32;
                line.DoubleTapped += (_, _) => Play();
                line.Children[0].PointerPressed += (_, e) =>
                {
                    Choose(Array.IndexOf(timeline.Phrases, item));
                    Play();
                    e.Handled = true;
                };
                return line;
            })
        };
        lines.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.MinHeightProperty, 30d),
                new Setter(ListBoxItem.PaddingProperty, new Thickness(7, 0)),
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
            }
        });
        lines.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected")
            .Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Tinted) }
        });
        lines.SelectionChanged += (_, _) =>
        {
            if (!building && lines.SelectedIndex >= 0 && timeline.Selected != lines.SelectedIndex)
                Choose(lines.SelectedIndex);
        };
        detect = Button(T("Find speech", "Найти речь"), T("Find speech intervals on the monitored A or B track with Silero",
            "Silero найдёт реплики на прослушиваемой дорожке A или B"), () => Analyze(false), "scan");
        modelBox = Combo(ModelNames,
            model, T("Offline speech recognition", "Локальная модель распознавания"));
        modelBox.SelectionChanged += (_, _) =>
        {
            if (!building && modelBox.SelectedIndex >= 0)
            {
                if (model != modelBox.SelectedIndex) MarkEdited();
                model = modelBox.SelectedIndex;
                if (!SupportsLanguage(Models[model], Languages[language])) language = 0;
                State();
            }
        };
        languageBox = LanguageChoice();
        languageBox.SelectionChanged += (_, _) =>
        {
            if (!building && languageBox.SelectedIndex >= 0 && model < 3)
            {
                if (language != languageBox.SelectedIndex) MarkEdited();
                language = languageBox.SelectedIndex;
            }
        };
        batchBox = new CheckBox
        {
            IsChecked = batch,
            MinWidth = 0,
            Content = T("All", "Все"),
            Foreground = Ink,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        Help(batchBox, T("Checked uses every speech marker on this channel. Uncheck to transcribe only the selected time range.",
            "Включите для всех реплик этого канала. Снимите флажок, чтобы распознать только выделенный интервал."));
        transcribe = Button(T("Transcribe", "Распознать"), "", () =>
        {
            if (batch) Analyze(true);
            else TranscribeSelection();
        }, "text");
        batchBox.IsCheckedChanged += (_, _) =>
        {
            if (batch != (batchBox.IsChecked == true)) MarkEdited();
            batch = batchBox.IsChecked == true;
            State();
        };
        var actions = Columns("Auto,*,Auto,Auto,Auto", compact ? 5 : 7, detect, modelBox, languageBox, batchBox, transcribe);
        return Box(Rows("35,*,36", compact ? 6 : 9, head, lines, actions), PanelBg, new(16, 11, 16, 12));
    }

    private void UpdateTranscription(bool available)
    {
        detect.IsEnabled = batchBox.IsEnabled = available;
        transcribe.IsEnabled = available && (batch || timeline.Range != null);
        string caption = compact ? T("Transcribe", "Распознать") : batch ?
            T("Transcribe all", "Распознать всё") : T("Transcribe selection", "Распознать выделение");
        Style(transcribe, Raised, Ink, caption, compact ? null : "text");
        Help(transcribe, batch
            ? T("Transcribe all speech markers in order. With no markers, find speech first.",
                "Распознать все реплики по порядку. Если меток ещё нет, сначала найти речь.")
            : T("Drag to select an interval or click a phrase first.",
                "Сначала выделите интервал мышью или нажмите на реплику."));
    }

    private Border Cleanup()
    {
        renderLabel = Text("", 12, Muted);
        undo = Button("", T("Undo · Ctrl+Z", "Отменить · Ctrl+Z"), UndoProcessing, "undo");
        redo = Button("", T("Redo · Ctrl+Y", "Повторить · Ctrl+Y"), RedoProcessing, "redo");
        var head = Columns("Auto,*,Auto,Auto", 9, Icon("clean", Mint, 19),
            Text(T("Speech cleanup", "Очистка речи"), 16, Ink, true), renderLabel, Row(3, undo, redo));
        methodBox = FilterChoice(method, n =>
        {
            if (method != n) MarkEdited();
            method = n;
            State();
        });
        settings = Button("", T("Filter settings and 10-second preview", "Настройки фильтра и прослушивание до 10 секунд"),
            EditFilter, "clean");
        enqueue = Button("", T("Append a copy of these settings to the chain", "Добавить копию настроек в цепочку"),
            () => Append(presets[method]), "plus");
        var picker = Columns("*,Auto,Auto", 5, methodBox, settings, enqueue);
        amount = Text("", 14, Mint, true);
        slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Value = Math.Round(mix * 100),
            Height = 38,
            VerticalAlignment = VerticalAlignment.Center
        };
        Help(slider, T("Left blends in more original sound. Right keeps more of the processed track. This affects the whole export. Each filter has its own Strength.",
            "Влево — больше исходного звука. Вправо — больше обработанного. Смесь влияет на весь экспорт. У каждого фильтра есть своя сила обработки."));
        slider.ValueChanged += (_, _) =>
        {
            if (!building)
            {
                if (mix != (float)(slider.Value / 100)) MarkEdited();
                mix = (float)(slider.Value / 100);
                if (eventTrack == Bus.B) InvalidateAnalysis();
                RefreshAudio();
                State();
            }
        };
        level = new CheckBox
        {
            Content = T("Match A/B levels", "Выровнять громкость A/B"),
            IsChecked = match,
            FontSize = 13,
            Foreground = Ink
        };
        ToolTip.SetTip(level, T("Turn down the louder version for monitoring only. Export and Δ are unchanged.",
            "Только для прослушивания. Приглушает более громкую версию. На экспорт и Δ не влияет."));
        level.IsCheckedChanged += (_, _) =>
        {
            if (match != (level.IsChecked == true)) MarkEdited();
            match = level.IsChecked == true;
            RefreshAudio();
        };
        render = Button(T("Apply", "Применить"), T("Apply the selected processor", "Применить выбранный фильтр"), RenderClean, "spark", true);
        chainButton = Button("", T("Build, reorder and run a processing chain · Ctrl+K", "Составить и запустить цепочку · Ctrl+K"), OpenChain, "chain");
        chainButton.Width = double.NaN;
        chainButton.Padding = new(8, 0);
        chainButton.HorizontalAlignment = render.HorizontalAlignment = HorizontalAlignment.Stretch;
        var mixLabel = Columns("*,Auto", 8, Text(T("B mix · full track", "Доля B · вся запись"), 13, Muted), amount);
        var actions = Columns("*,*", 7, chainButton, render);
        return Box(Rows("34,38,*,36,33,38", 2, head, picker, mixLabel, slider, level, actions),
            PanelBg, new(15, 11, 15, 11));
    }

    private Border Footer()
    {
        indicator = new Border { Width = 7, Height = 7, CornerRadius = new(4), Background = Mint };
        status = Text("", 12, Muted);
        rangeInfo = Text("", 12, Muted);
        rangeInfo.FontFamily = Mono;
        cancel = Button(T("Cancel", "Отмена"), T("Cancel current job", "Остановить обработку"), () => job?.Cancel(), "close");
        cancel.Height = 27;
        backupLabel = Text("", 12, Muted);
        UpdateBackupLabel();
        var foot = Columns("Auto,*,Auto,Auto,Auto", 10, indicator, status, backupLabel, cancel, rangeInfo);
        return Box(foot, CanvasBg, new(18, 0));
    }
}
