using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private readonly Grid host = new();
    private readonly Stack<Action?> onClose = new();
    private bool InDialog => onClose.Count > 0;
    private Func<bool>? pendingEditor;
    private bool editorWarning;

    private void TextCommands(TextBox field)
    {
        MenuItem ActionItem(string label, string key, Action run)
        {
            var item = new MenuItem { Header = label, InputGesture = KeyGesture.Parse(key) };
            item.Click += (_, _) =>
            {
                field.Focus();
                run();
            };
            return item;
        }

        var undoText = ActionItem(T("Undo", "Отменить"), "Ctrl+Z", field.Undo);
        var redoText = ActionItem(T("Redo", "Повторить"), "Ctrl+Y", field.Redo);
        var cut = ActionItem(T("Cut", "Вырезать"), "Ctrl+X", field.Cut);
        var copyText = ActionItem(T("Copy", "Копировать"), "Ctrl+C", field.Copy);
        var paste = ActionItem(T("Paste", "Вставить"), "Ctrl+V", field.Paste);
        var selectText = ActionItem(T("Select all", "Выделить всё"), "Ctrl+A", field.SelectAll);
        var menu = new ContextMenu();
        menu.ItemsSource = field.IsReadOnly ? new Control[] { copyText, selectText } :
            [undoText, redoText, new Separator(), cut, copyText, paste, new Separator(), selectText];
        menu.Opening += (_, _) =>
        {
            undoText.IsEnabled = field.CanUndo;
            redoText.IsEnabled = field.CanRedo;
            cut.IsEnabled = field.CanCut;
            copyText.IsEnabled = field.CanCopy;
            paste.IsEnabled = field.CanPaste;
            selectText.IsEnabled = !string.IsNullOrEmpty(field.Text);
        };
        field.ContextMenu = menu;
    }

    private void WarnAboutEditor()
    {
        editorWarning = true;
        var discard = Button(T("Discard edit", "Сбросить правку"), T("Discard only this dialog edit",
            "Отменить только изменения в этом окне"), () =>
        {
            while (InDialog) Dismiss();
            Dispatcher.UIThread.Post(Close);
        });
        var keep = Button(T("Keep editing", "Продолжить работу"), T("Return to the open panel", "Вернуться к настройкам"),
            Dismiss, primary: true);
        Sheet(Rows("36,*,36", 10, DialogTitle("session", T("Unconfirmed edit", "Несохранённая правка")),
            Note(T("Confirm the change in the open panel first to include it in the session and backups.",
                "Подтвердите правку в открытом окне, чтобы она попала в сессию и резервные копии.")),
            Columns("Auto,*,Auto", 10, discard, new Border(), keep)), 490, 185, () => editorWarning = false);
    }

    private void Sheet(Control contents, double width, double height, Action? dismissed = null)
    {
        var panel = Box(contents, PanelBg, new(18, 14), 13);
        panel.BorderThickness = new(1);
        panel.BorderBrush = Edge;
        panel.MaxWidth = width;
        panel.MaxHeight = height;
        var layer = Box(panel, Brush.Parse("#bb060a10"), new(12));
        layer.Focusable = true;
        KeyboardNavigation.SetTabNavigation(layer, KeyboardNavigationMode.Cycle);
        host.Children[^1].IsHitTestVisible = false;
        host.Children.Add(layer);
        onClose.Push(dismissed);
        layer.Focus();
    }

    private void Dismiss()
    {
        if (!InDialog)
            return;
        host.Children.RemoveAt(host.Children.Count - 1);
        host.Children[^1].IsHitTestVisible = true;
        host.Children[^1].Focus();
        onClose.Pop()?.Invoke();
        State();
    }

    private Control DialogTitle(string icon, string title, params Control[] tools)
    {
        var close = Button("", T("Close · Esc", "Закрыть · Esc"), () =>
        {
            if (Busy) job?.Cancel();
            else Dismiss();
        }, "close");
        return Columns("Auto,*,Auto", 10, Ui.Icon(icon, Mint, 21), Text(title, 18, Ink, true), Row(8, [.. tools, close]));
    }

    private ComboBox FilterChoice(int index, Action<int> change)
    {
        var options = Filters.All;
        var box = Combo(options.Select(f => f.Name.In(ru)).ToArray(), index, T("Filter", "Фильтр"));
        box.ItemTemplate = new FuncDataTemplate<string>((name, _) =>
        {
            var row = Text(name ?? "");
            var filter = options.FirstOrDefault(x => x.Name.In(ru) == name);
            if (filter != null)
                Help(row, filter.Tip.In(ru));
            return row;
        });
        Help(box, options[index].Tip.In(ru));
        box.SelectionChanged += (_, _) =>
        {
            int selected = box.SelectedIndex;
            if (selected < 0 || building)
                return;
            Help(box, options[selected].Tip.In(ru));
            change(selected);
        };
        return box;
    }

    private Control Field(Parameter spec, double initial, Action<double> changed, bool available = true)
    {
        string label = spec.Title.In(ru);
        var title = Text(label, 13, Ink, true);
        var unit = Text(spec.Suffix(ru), 12, Muted);
        var bar = new Slider
        {
            Minimum = spec.Min,
            Maximum = spec.Max,
            Value = initial,
            TickFrequency = spec.Increment,
            IsSnapToTickEnabled = true,
            SmallChange = spec.Increment,
            LargeChange = (spec.Max - spec.Min) / 10,
            Height = 38,
            VerticalAlignment = VerticalAlignment.Center
        };
        int places = spec.Increment >= 1 ? 0 : spec.Increment >= .1 ? 1 : 2;
        var number = new NumericUpDown
        {
            Minimum = (decimal)spec.Min,
            Maximum = (decimal)spec.Max,
            Increment = (decimal)spec.Increment,
            Value = (decimal)initial,
            ClipValueToMinMax = true,
            NumberFormat = CultureInfo.GetCultureInfo(ru ? "ru-RU" : "en-US").NumberFormat,
            FormatString = $"F{places}",
            Padding = new(6, 3),
            FontSize = 13,
            Background = CanvasBg,
            BorderBrush = Edge,
            Foreground = Mint,
            CornerRadius = new(5),
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center
        };
        bool updating = false;
        bar.ValueChanged += (_, _) =>
        {
            if (updating)
                return;
            updating = true;
            var v = Math.Clamp(Math.Round(bar.Value, places), spec.Min, spec.Max);
            number.Value = (decimal)v;
            changed(v);
            updating = false;
        };
        number.ValueChanged += (_, _) =>
        {
            if (updating || number.Value is not { } raw)
                return;
            updating = true;
            double v = Math.Clamp(Math.Round((double)raw, places), spec.Min, spec.Max);
            bar.Value = v;
            changed(v);
            updating = false;
        };
        number.LostFocus += (_, _) => number.Value = (decimal)bar.Value;
        foreach (var control in new Control[] { title, unit, number, bar })
        {
            Help(control, spec.Tip.In(ru));
            AutomationProperties.SetName(control, label);
        }
        bar.IsEnabled = number.IsEnabled = available;
        if (!available)
            title.Text = T("Treble · skipped", "Верх · пропущен");
        return Columns("140,*,138,34", 7, title, bar, number, unit);
    }

    private void SpeechOptions()
    {
        var fields = new StackPanel { Spacing = 10 };
        fields.Children.Add(DialogTitle("scan", T("Speech detection", "Поиск речи")));
        fields.Children.Add(Note(T("Silero uses these settings for Find speech and for the final step of a chain.",
            "Silero использует эти параметры для поиска речи и последнего этапа цепочки.")));
        double threshold = vadThreshold;
        int pause = vadSilence;
        fields.Children.Add(Field(Filters.Threshold, threshold, n => threshold = n));
        fields.Children.Add(Field(Filters.Silence, pause, n => pause = (int)n));
        var defaults = Button(T("Defaults", "По умолчанию"), T("Restore 0.50 and 350 ms", "Вернуть 0,50 и 350 мс"), () =>
        {
            threshold = Filters.Threshold.Default;
            pause = (int)Filters.Silence.Default;
            fields.Children[2] = Field(Filters.Threshold, threshold, n => threshold = n);
            fields.Children[3] = Field(Filters.Silence, pause, n => pause = (int)n);
        });
        var save = Button(T("Apply", "Применить"), T("Save for this session", "Сохранить на время сеанса"), () =>
        {
            if (threshold != vadThreshold || pause != vadSilence)
            {
                RememberChain();
                MarkEdited();
            }
            vadThreshold = threshold;
            vadSilence = pause;
            Dismiss();
        }, primary: true);
        Sheet(Rows("*,Auto", 6, fields, Columns("Auto,*,Auto", 6, defaults, new Border(), save)), 530, 276);
    }

    private Control Inspector(Func<Stage> get, Action<Stage> put, Func<Bus> input)
    {
        var panel = new StackPanel { Spacing = 10 };
        void Draw()
        {
            panel.Children.Clear();
            var stage = get();
            var filter = stage.Filter;
            var reset = Button("", T("Reset this filter to its defaults", "Сбросить параметры этого фильтра"), () =>
            {
                put(new Stage(filter, get().Enabled));
                Draw();
            }, "undo");
            var name = Text(filter.Name.In(ru), 16, Ink, true);
            Help(name, filter.Tip.In(ru));
            panel.Children.Add(Columns("*,Auto", 8, name, reset));
            panel.Children.Add(Note(filter.Tip.In(ru)));
            var info = Text("", 12, Mint);
            void Harmonics()
            {
                var current = get();
                int count = (int)current["hum_harmonics"];
                var hz = Enumerable.Range(1, count).Select(n => n * current["hum_frequency"])
                    .Where(f => f < audio!.Source.Rate / 2d).ToArray();
                string frequencies = string.Join(" · ", hz.Take(6).Select(f => $"{f:0.#}"));
                info.Text = frequencies + (hz.Length > 6 ? " …" : "") + T(" Hz", " Гц");
                Help(info, T("Notches in Hz", "Частоты подавления в Гц") + "\n" +
                    string.Join(", ", hz.Select(f => $"{f:0.#}")));
            }
            foreach (var field in filter.Controls)
            {
                panel.Children.Add(Field(field, stage[field.Key], value =>
                {
                    put(get().With(field.Key, value));
                    if (stage.Id == "dsp")
                        Harmonics();
                }, field.Key != "treble" || audio!.Source.Rate > 16000));
            }
            if (stage.Id == "dsp")
            {
                Harmonics();
                panel.Children.Add(Box(info, Tinted, new(10, 7), 5));
            }
            if (stage.Id != "spectral")
                return;

            var sample = stage.Profile ?? noiseSample;
            var use = new CheckBox
            {
                Content = T("Use noise profile", "Использовать профиль шума"),
                Foreground = Ink,
                IsEnabled = sample != null,
                IsChecked = stage.Profile != null,
                FontSize = 13
            };
            Help(use, T("Off estimates changing noise automatically. On learns the noise from the captured selection.",
                "Выкл. — автоматическая оценка фона. Вкл. — фильтр использует сохранённый образец шума."));
            use.IsCheckedChanged += (_, _) => put(get() with { Profile = use.IsChecked == true ? sample : null });
            panel.Children.Add(use);
            var selection = Interval.Range(audio!.Source, timeline.Range);
            bool canCapture = timeline.Range != null && selection.Count >= audio.Source.Rate * .1;
            var capture = Button(T("Capture selection", "Взять выделение"), T(
                "Select at least 0.1 seconds of noise without speech first. The profile stays with this stage.",
                "Сначала выделите не менее 0,1 с фона без слов. Этап сохранит свой образец."), async () =>
            {
                var session = audio;
                var source = input();
                float value = source == Bus.B ? mix : 0;
                var owner = host.Children[^1];
                var target = get();
                owner.IsEnabled = false;
                try
                {
                    await Job(T("Capturing noise…", "Копирую образец…"), async token =>
                    {
                        var clip = await Task.Run(() => selection.Extract(session, value, -1), token);
                        if (owner != host.Children[^1] || token.IsCancellationRequested)
                            return;
                        var sample = new NoiseSample(clip, (double)selection.First / clip.Rate, source);
                        put(target with { Profile = sample });
                        noiseSample = sample;
                        MarkEdited();
                        Draw();
                        Tell(T("Noise profile captured", "Профиль шума сохранён"));
                    });
                }
                finally { owner.IsEnabled = true; }
            }, "wave");
            capture.IsEnabled = canCapture;
            var detail = sample == null ? T("No profile yet", "Нет образца") :
                $"{sample.Source}  ·  {Timeline.Time(sample.Start)}  ·  {sample.Audio.Duration:0.00} {T("s", "с")}";
            panel.Children.Add(Columns("Auto,*", 10, capture, Text(detail, 12, Muted)));
            if (!canCapture)
                panel.Children.Add(Note(T("To capture a profile, close this panel and select at least 0.1 s of background without speech.",
                    "Для захвата профиля закройте панель и выделите от 0,1 с фона без речи.")));
        }
        Draw();
        return new ScrollViewer { Content = panel, Padding = new(0, 0, 5, 0) };
    }
}
