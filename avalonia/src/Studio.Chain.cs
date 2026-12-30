using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private Control? chainLayer;
    private ComboBox? chainRecognizer;
    private Button? undoStep, redoStep;

    private void ChainHistory(bool forward)
    {
        if (Busy || host.Children[^1] != chainLayer ||
            (forward ? future : past).FirstOrDefault()?.Kind != Change.Chain)
            return;
        Dismiss();
        if (forward) RedoProcessing(); else UndoProcessing();
        OpenChain();
    }

    private void UpdateChainHistory()
    {
        if (undoStep != null) undoStep.IsEnabled = past.FirstOrDefault()?.Kind == Change.Chain;
        if (redoStep != null) redoStep.IsEnabled = future.FirstOrDefault()?.Kind == Change.Chain;
    }

    private void EditFilter()
    {
        if (audio == null || Busy)
            return;
        int index = method;
        Stage draft = presets[index];
        var source = bus == Bus.B ? Bus.B : Bus.A;
        var info = Text(source + ChannelName(channel), 13, Mint, true);
        var area = Inspector(() => draft, value => draft = value, () => source);
        var preview = Button(T("Preview", "Послушать"), T("Compare up to ten seconds before applying",
            "Послушать до десяти секунд до и после обработки"), () =>
            Preview([draft], source == Bus.B, timeline.Range != null), "phones");
        var add = Button(T("Add to chain", "В цепочку"), T("Add a copy of this stage and save these settings",
            "Сохранить настройки и добавить копию этапа в цепочку"), () =>
        {
            Dismiss();
            Append(draft);
            presets[index] = draft;
            State();
        }, "plus");
        add.IsEnabled = chain.Count < ProcessingChain.Limit;
        var save = Button(T("Save settings", "Сохранить"), T("Save these settings without rendering",
            "Запомнить параметры, звук пока не изменится"), () =>
        {
            if (presets[index] != draft)
            {
                RememberChain();
                MarkEdited();
            }
            presets[index] = draft;
            Dismiss();
            Tell(T("Settings saved · Apply to process audio", "Настройки сохранены · Нажмите «Применить» для обработки"));
        }, primary: true);
        var head = DialogTitle("clean", T("Filter settings", "Настройки фильтра"), info);
        var bottom = Columns("Auto,*,Auto,Auto", 8, preview, new Border(), add, save);
        int height = draft.Id switch { "spectral" => 454, "dsp" => 450, _ => 260 + 46 * draft.Filter.Controls.Count() };
        pendingEditor = () => draft != presets[index];
        Sheet(Rows("36,*,38", 14, head, Box(area, HeaderBg, new(14, 12), 8), bottom), 590, height, () => pendingEditor = null);
    }

    private void OpenChain()
    {
        if (Busy || audio == null)
            return;
        // Consecutive changes from one slider drag belong to a single undo action.
        string? lastParameter = null;
        long lastTick = 0;
        void RememberEdit(string? parameter = null)
        {
            long tick = Environment.TickCount64;
            if (parameter == null || lastParameter != parameter || tick - lastTick > 800)
                RememberChain();
            lastParameter = parameter;
            lastTick = tick;
        }

        bool hasB = audio.Processed != null;
        var start = Combo(hasB ? [T("A · Original", "A · Исходник"), T("B · Current mix", "B · Результат")] :
            [T("A · Original", "A · Исходник")], hasB && chainFromB ? 1 : 0,
            T("A starts each run from the same source. B applies this chain on top of the current result.",
                "A — повторить с исходной записи. B — наложить цепочку на текущий результат."), 156);
        start.IsEnabled = hasB;
        var whole = T("Full track", "Вся запись");
        var duration = T($"Selection · {To - From:0.00} s", $"Выделение · {To - From:0.00} с");
        var scope = Combo(timeline.Range == null ? [whole] : [whole, duration], timeline.Range != null && chainSelection ? 1 : 0,
            T("Processing and speech detection use this time range. Other edits on B stay intact.",
                "Обработка и поиск речи ограничены этим интервалом. Остальные участки B сохраняются."), 194);
        scope.IsEnabled = timeline.Range != null;
        start.SelectionChanged += (_, _) =>
        {
            if (start.SelectedIndex < 0 || chainFromB == (start.SelectedIndex == 1)) return;
            RememberEdit();
            chainFromB = start.SelectedIndex == 1;
            MarkEdited();
        };
        scope.SelectionChanged += (_, _) =>
        {
            if (scope.SelectedIndex < 0 || chainSelection == (scope.SelectedIndex == 1)) return;
            RememberEdit();
            chainSelection = scope.SelectedIndex == 1;
            MarkEdited();
        };
        var channelHint = Text(Channels()[channel + 1], 13, Mint, true);
        Help(channelHint, T("Choose channels in the main toolbar before opening the chain.",
            "Выберите каналы на панели воспроизведения перед открытием цепочки."));
        var heading = DialogTitle("chain", T("Processing chain", "Цепочка обработки"),
            channelHint, Divider(), Text(T("Start from", "Вход"), 13, Muted), start, scope);

        var list = new StackPanel { Spacing = 5 };
        var scroll = new ScrollViewer { Content = list, Padding = new(0, 0, 5, 0) };
        var inspector = Box(new Border(), HeaderBg, new(14), 9);
        var count = Text("", 12, Muted, true);
        int filter = method;
        Action rebuild = null!;
        var recipe = Combo(Filters.Presets.Select(p => p.In(ru)).ToArray(), 0,
            T("Add three suggested stages. Edit their settings to suit the recording.",
                "Добавит три этапа с начальными настройками. Их можно изменить под запись."));
        var choice = FilterChoice(filter, i => filter = i);
        var addPreset = Button(T("Add preset", "Добавить набор"), T("Append preset after the last stage",
            "Добавить набор после последнего этапа"), () => Add(Filters.Preset(recipe.SelectedIndex)), "plus");
        var add = Button(T("Add step", "Добавить этап"), T("Add a snapshot of the current filter settings",
            "Добавить этап с копией текущих настроек"), () => Add([presets[filter]]), "plus");
        addPreset.HorizontalAlignment = add.HorizontalAlignment = HorizontalAlignment.Stretch;

        var up = Button("", T("Move earlier", "Переместить выше"), () => Move(-1), "up");
        var down = Button("", T("Move later", "Переместить ниже"), () => Move(1), "down");
        var duplicate = Button("", T("Duplicate this step", "Дублировать этап"), () => Add([chain[selectedStep]]), "copy");
        var remove = Button("", T("Remove this step", "Удалить этап"), () =>
        {
            RememberEdit();
            chain.Remove(selectedStep);
            MarkEdited();
            rebuild();
        }, "remove");
        undoStep = Button("", T("Undo chain edit · Ctrl+Z", "Отменить изменение цепочки · Ctrl+Z"),
            () => ChainHistory(false), "undo");
        redoStep = Button("", T("Redo chain edit · Ctrl+Y", "Повторить изменение цепочки · Ctrl+Y"),
            () => ChainHistory(true), "redo");
        var listTools = Columns("*,Auto", 7, count, Row(4, undoStep, redoStep, Divider(), up, down, duplicate, remove));
        UpdateChainHistory();
        var left = Rows("36,36,34,*", 7, Columns("*,158", 7, recipe, addPreset),
            Columns("*,158", 7, choice, add), listTools, scroll);

        var finish = Combo([T("Audio only", "Только звук"), T("Mark speech", "Найти речь"),
            T("Speech + transcript", "Найти речь и распознать")], (int)outcome,
            T("Find speech on the final result. The third option also transcribes every new phrase.",
                "Поиск речи выполняется на итоговом звуке. Третий вариант дополнительно распознаёт каждую найденную реплику."), 224);
        var vad = Button("Silero", T("Adjust speech detection threshold and pause length",
            "Настроить порог речи и паузу между репликами"), SpeechOptions, "scan");
        var asr = Combo(ModelNames, model, T("Offline recognition model", "Модель распознавания"), 162);
        var lang = LanguageChoice();
        var modelsAction = Button(T("Models", "Модели"), T("Install models", "Установка моделей"), ManageModels);
        var after = Row(8, Text(T("After filters", "После фильтров"), 13, Muted, true), finish, vad, asr, lang, modelsAction);
        var hint = Text("", 12, Muted);
        var preview = Button(T("Preview · 10 s", "Послушать · 10 с"),
            T("Hear the enabled filters on a short excerpt. This leaves B and the transcript intact.",
                "Послушать включённые фильтры на коротком отрывке. Дорожка B и текст не изменятся."),
            () => Preview(chain.Active, start.SelectedIndex == 1, scope.SelectedIndex == 1), "phones");
        var run = Button(T("Run chain", "Запустить"), T("Run checked stages from top to bottom. Undo reverses the whole run.",
            "Выполнить отмеченные этапы сверху вниз. Отменить всю обработку можно одним действием."), async () =>
        {
            bool useB = start.SelectedIndex == 1;
            bool partial = scope.SelectedIndex == 1;
            var enabled = chain.Active;
            modelBox.SelectedIndex = asr.SelectedIndex;
            if (asr.SelectedIndex < 3)
                languageBox.SelectedIndex = lang.SelectedIndex;
            Dismiss();
            await RunSteps(enabled, useB, partial, outcome);
        }, "play", true);
        var library = Button(T("My chains", "Мои цепочки"),
            T("Save this chain and reuse it on other recordings.", "Сохраните цепочку для других записей или выберите готовую."),
            OpenChainLibrary, "chain");
        var bottom = Columns("Auto,*,Auto,Auto", 10, library, hint, preview, run);
        finish.SelectionChanged += (_, _) =>
        {
            if (finish.SelectedIndex < 0 || (Outcome)finish.SelectedIndex == outcome) return;
            RememberEdit();
            outcome = (Outcome)finish.SelectedIndex;
            MarkEdited();
            Update();
        };
        asr.SelectionChanged += (_, _) =>
        {
            if (asr.SelectedIndex < 0) return;
            if (model != asr.SelectedIndex) RememberEdit();
            modelBox.SelectedIndex = asr.SelectedIndex;
            SyncLanguages(lang, model, language);
            Update();
        };
        lang.SelectionChanged += (_, _) =>
        {
            if (asr.SelectedIndex < 3 && lang.SelectedIndex >= 0 && language != lang.SelectedIndex)
            {
                RememberEdit();
                languageBox.SelectedIndex = lang.SelectedIndex;
            }
        };

        void Update()
        {
            int enabled = chain.Active.Length;
            count.Text = T($"Enabled  {enabled} / {chain.Count}", $"Включено  {enabled} / {chain.Count}");
            add.IsEnabled = chain.Count < ProcessingChain.Limit;
            addPreset.IsEnabled = chain.Count <= ProcessingChain.Limit - 3;
            up.IsEnabled = selectedStep > 0;
            down.IsEnabled = selectedStep + 1 < chain.Count;
            remove.IsEnabled = chain.Count > 0;
            duplicate.IsEnabled = remove.IsEnabled && add.IsEnabled;
            vad.IsVisible = outcome != Outcome.Audio;
            asr.IsVisible = outcome == Outcome.Text;
            lang.IsVisible = asr.IsVisible && asr.SelectedIndex < 3;
            preview.IsEnabled = enabled > 0;
            run.IsEnabled = enabled > 0 || outcome != Outcome.Audio;
            hint.Text = chain.Count == ProcessingChain.Limit ? T("Maximum of 32 steps.", "Достигнут предел в 32 этапа.") :
                enabled == 0 ? outcome == Outcome.Audio
                    ? T("Add a preset or enable a step.", "Добавьте набор или включите этап.")
                    : T("Analyze the input without filters.", "Анализ входной дорожки без фильтров.") :
                T("Each step processes the output of the one above.", "Каждый этап обрабатывает результат предыдущего.");
        }

        void Add(Stage[] stages)
        {
            if (chain.Count + stages.Length > ProcessingChain.Limit)
                return;
            RememberEdit();
            chain.Add(stages);
            selectedStep = chain.Count - stages.Length;
            MarkEdited();
            rebuild();
        }

        void Move(int delta)
        {
            RememberEdit();
            chain.Move(selectedStep, selectedStep + delta);
            MarkEdited();
            selectedStep += delta;
            rebuild();
        }

        void Rebuild()
        {
            lastParameter = null;
            selectedStep = Math.Clamp(selectedStep, 0, Math.Max(0, chain.Count - 1));
            list.Children.Clear();
            if (chain.Count == 0)
            {
                var note = Note(T("Choose a starter preset above or add one filter at a time. You can use a filter more than once.",
                    "Выберите готовый набор выше или добавляйте фильтры по одному. Один фильтр можно использовать несколько раз."));
                list.Children.Add(Box(note, CanvasBg, new(15), 8));
                var example = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
                example.Children.Add(Text(T("Start with a preset", "Начните с готового набора"), 16, Ink, true));
                for (int i = 0; i < Filters.Presets.Length; i++)
                {
                    int index = i;
                    var demo = Filters.Preset(index);
                    var recipeHint = string.Join(" → ", demo.Select(s => s.Filter.Name.In(ru)));
                    var shortcut = Button(Filters.Presets[i].In(ru), recipeHint, () => Add(Filters.Preset(index)), "plus");
                    shortcut.HorizontalAlignment = HorizontalAlignment.Stretch;
                    shortcut.HorizontalContentAlignment = HorizontalAlignment.Left;
                    var card = Rows("34,Auto", 4, shortcut, Note(recipeHint));
                    example.Children.Add(card);
                }
                inspector.Child = new ScrollViewer { Content = example };
            }
            for (int i = 0; i < chain.Count; i++)
            {
                int row = i;
                var entry = chain[i];
                bool active = row == selectedStep;
                var check = new CheckBox { IsChecked = entry.Enabled, MinWidth = 0, Width = 27, VerticalAlignment = VerticalAlignment.Center };
                Help(check, T("Uncheck to skip this step without removing its settings.", "Снимите флажок, чтобы пропустить этап и сохранить настройки."));
                AutomationProperties.SetName(check, entry.Filter.Name.In(ru));
                var ordinal = Text($"{row + 1:00}", 12, active ? Mint : Muted, true);
                ordinal.FontFamily = Mono;
                var title = Text(entry.Filter.Name.In(ru), 13, Ink, true);
                var detail = Text(entry.Summary(ru), 12, active ? Mint : Muted);
                var select = Button(entry.Filter.Name.In(ru), entry.Filter.Tip.In(ru), () =>
                {
                    selectedStep = row;
                    rebuild();
                });
                select.HorizontalAlignment = HorizontalAlignment.Stretch;
                select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                select.Background = Brushes.Transparent;
                select.Padding = new(0);
                select.Content = Columns("23,*,Auto", 5, ordinal, title, detail);
                select.Opacity = entry.Enabled ? 1 : .45;
                check.IsCheckedChanged += (_, _) =>
                {
                    RememberEdit();
                    chain[row] = chain[row] with { Enabled = check.IsChecked == true };
                    MarkEdited();
                    select.Opacity = chain[row].Enabled ? 1 : .45;
                    Update();
                };
                var item = Box(Columns("Auto,*", 5, check, select), active ? Tinted : CanvasBg, new(11, 4), 6);
                item.BorderBrush = active ? Mint : Edge;
                item.BorderThickness = new(active ? 2 : 0, 0, 0, 0);
                list.Children.Add(item);
                if (active)
                {
                    inspector.Child = Inspector(() => chain[row], value =>
                    {
                        var before = chain[row];
                        var changes = before.Filter.Controls.Where(p => before[p.Key] != value[p.Key]).ToArray();
                        if (changes.Length == 0 && before.Profile == value.Profile)
                            return;
                        RememberEdit(changes.Length == 1 && before.Profile == value.Profile ? $"{row}/{changes[0].Key}" : null);
                        chain[row] = value;
                        MarkEdited();
                        detail.Text = value.Summary(ru);
                        Update();
                    }, () => start.SelectedIndex == 1 ? Bus.B : Bus.A);
                    Dispatcher.UIThread.Post(() => item.BringIntoView(), DispatcherPriority.Loaded);
                }
            }
            Update();
        }

        rebuild = Rebuild;
        rebuild();
        var panels = Columns("46*,54*", 15, left, inspector);
        var line = new Border { Background = Edge };
        Sheet(Rows("36,*,1,36,36", 12, heading, panels, line, after, bottom), 1040, 598, () =>
        {
            chainLayer = null;
            chainRecognizer = null;
            undoStep = redoStep = null;
        });
        chainLayer = host.Children[^1];
        chainRecognizer = asr;
    }
}
