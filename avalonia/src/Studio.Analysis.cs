using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private sealed record EventInfo(string Track, double Start, double End, int Channel, double Threshold,
        string[] Queries, string[] ModelQueries, System.Text.Json.JsonElement? Curves, double FrameRate,
        string? Model, string? ScoreKind);
    private EventInfo? eventAnalysis;
    private Bus eventTrack;
    private string queryText = "";
    private double eventThreshold = .5;

    private void InvalidateAnalysis(bool newRecording = false)
    {
        if (!newRecording && eventTrack == Bus.A)
            return;
        eventAnalysis = null;
        eventTrack = timeline.EventTrack = Bus.A;
        timeline.Events = [];
        timeline.InvalidateVisual();
    }

    private sealed record Hit(string Label, double Start, double End, int Channel, string Score,
        Bus Track, bool Alternative = false);

    private void ShowHits(string title, string description, Hit[] items, Hit? reference = null)
    {
        Pause();
        var player = new Transport();
        var statusLine = Text("", 12, Mint);
        void Audition(Hit hit)
        {
            bool useB = hit.Track == Bus.B;
            try
            {
                player.Play(new MonitorMix(audio!, hit.Track, hit.Channel, mix, match),
                    hit.Start, hit.End, hit.Start);
                statusLine.Text = $"{(useB ? "B" : "A")} · {hit.Label} · {Timeline.Time(hit.Start)}";
            }
            catch (Exception e) { statusLine.Text = e.Message; }
        }

        player.Finished += e => statusLine.Text = e?.Message ?? "";
        var list = new ListBox
        {
            Background = CanvasBg,
            BorderThickness = new(0),
            ItemTemplate = new FuncDataTemplate<Hit>((hit, _) =>
            {
                if (hit == null)
                    return new Border();
                var where = Text($"{Timeline.Time(hit.Start)}  –  {Timeline.Time(hit.End)}", 12, Muted);
                where.FontFamily = Mono;
                var score = Text(hit.Score, 13, hit.Alternative ? Amber : Mint, true);
                var title = Text($"{hit.Track}  ·  {hit.Label}{ChannelName(hit.Channel)}", 13, Ink);
                var row = Columns("210,*,Auto", 10, where, title, score);
                row.DoubleTapped += (_, _) => Audition(hit);
                return row;
            }),
        };
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) }
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected")
            .Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Tinted) }
        });
        var stop = Button("", T("Stop", "Стоп"), () => { player.Dispose(); statusLine.Text = ""; }, "stop");
        var playMatch = Button(T("Play", "Слушать"), T("Play the selected result", "Прослушать выбранный результат"),
            () => { if (list.SelectedItem is Hit hit) Audition(hit); }, "play");
        var select = Button(T("Select on timeline", "На дорожку"), T("Select this channel and interval", "Выбрать канал и интервал"),
            () =>
            {
                if (list.SelectedItem is not Hit hit) return;
                Dismiss();
                channelBox.SelectedIndex = audio!.Source.Channels == 1 ? 0 : hit.Channel + 1;
                Listen(hit.Track);
                SelectRange(hit.Start, hit.End, -1);
            }, "wave", true);
        var refPlay = Button(T("Reference", "Образец"), T("Play the reference voice", "Прослушать исходную реплику"),
            () => { if (reference != null) Audition(reference); }, "phones");
        refPlay.IsVisible = reference != null;
        var more = new CheckBox
        {
            Content = T("Include lower scores", "Показать слабые совпадения"),
            Foreground = Ink,
            IsVisible = items.Any(h => h.Alternative)
        };
        Help(more, T("Includes cosine similarities below 0.45. Listen carefully before using them.",
            "Показывает и результаты с косинусным сходством ниже 0,45. Проверьте их на слух."));
        void Refresh()
        {
            var rows = items.Where(h => !h.Alternative || more.IsChecked == true).ToArray();
            list.ItemsSource = rows;
            list.SelectedIndex = rows.Length == 0 ? -1 : 0;
            select.IsEnabled = playMatch.IsEnabled = rows.Length > 0;
            statusLine.Text = rows.Length > 0 ? T($"Results · {rows.Length}", $"Результатов · {rows.Length}") :
                T("No matches above threshold", "Совпадений выше порога нет");
        }
        more.IsCheckedChanged += (_, _) => Refresh();
        Refresh();
        var foot = Columns("*,Auto", 10, statusLine, Row(6, refPlay, stop, playMatch, select));
        Sheet(Rows("36,Auto,*,36", 10, DialogTitle("scan", title, more), Note(description), list, foot),
            790, 475, player.Dispose);
    }

    private async void FindVoice()
    {
        if (audio == null || Busy || bus == Bus.Difference)
            return;
        if (timeline.Range == null || To - From < 1)
        {
            Tell(T("Select at least one second of one voice, preferably 2–5 seconds.", "Выделите хотя бы секунду речи одного человека, лучше 2–5 секунд."), true);
            return;
        }
        var source = audio;
        var sample = Interval.Range(source.Source, timeline.Range);
        int ch = channel, rate = source.Source.Rate;
        var track = bus;
        float amount = track == Bus.A ? 0 : mix;
        await Job(T("Finding similar voices…", "Ищу похожий голос…"), async token =>
        {
            await RequireModel("wespeaker-resnet34", token);
            var reply = await engine.FindVoice(source, amount, ch, sample, token);
            Hit Row(VoiceMatch m, bool weak) => new(T("Voice", "Голос"), (double)m.Start / rate, (double)m.End / rate,
                ch >= 0 ? ch : m.Channel, $"{m.Score:0.000}", track, weak);
            var found = reply.Matches.Select(m => Row(m, false)).Concat(reply.Alternatives.Select(m => Row(m, true))).ToArray();
            var reference = new Hit(T("Reference", "Образец"), (double)sample.First / rate, (double)sample.Last / rate,
                ch >= 0 ? ch : reply.ReferenceChannel, "", track);
            ShowHits(T("Similar voice", "Похожий голос"),
                T("WeSpeaker ranks excerpts by cosine similarity. Compare them with the reference by ear. Similarity cannot establish identity.",
                    "WeSpeaker ранжирует фрагменты по косинусному сходству. Сравните их с образцом на слух. Сходство не устанавливает личность."),
                found, reference);
            Tell("");
        });
    }

    private void SelectEvent(DetectedEvent hit)
    {
        if (Busy || audio == null) return;
        Pause();
        channelBox.SelectedIndex = audio.Source.Channels == 1 ? 0 : hit.Channel;
        Listen(eventTrack);
        SelectRange(hit.Start, hit.End, -1);
        Tell($"{eventTrack} · {hit.Label}{ChannelName(channel)} · {Timeline.Time(hit.Start)} – {Timeline.Time(hit.End)} · {hit.Score:0.000}");
    }

    private void ShowEvents()
    {
        string Label(string name)
        {
            if (eventAnalysis is not { Queries: { } original, ModelQueries: { } translated }) return name;
            int i = Array.IndexOf(original, name);
            return i >= 0 && i < translated.Length && name != translated[i] ? $"{name}  ·  {translated[i]}" : name;
        }
        var hits = timeline.Events.Select(e => new Hit(Label(e.Label), e.Start, e.End, e.Channel - 1, $"{e.Score:0.000}", eventTrack));
        ShowHits(T("Sound events", "Звуковые события"), T("FlexSED scores rank possible matches. Listen to verify each label.",
            "Баллы FlexSED показывают степень совпадения. Проверьте найденные звуки на слух."), hits.ToArray());
    }

    private void EventsDialog()
    {
        if (audio == null || Busy || bus == Bus.Difference)
            return;
        var all = T("Full recording", "Вся запись");
        var selection = T($"Selection · {To - From:0.00} s", $"Выделение · {To - From:0.00} с");
        var scope = Combo(timeline.Range == null ? [all] : [all, selection], timeline.Range == null ? 0 : 1,
            T("Limit search to the selected time. Times are relative to the start of the recording.",
                "Поиск можно ограничить выделением. Время меток отсчитывается от начала записи."));
        var lanes = Combo(Channels(), channel + 1,
            T("Analyze all channels independently or choose one", "Искать на всех каналах по отдельности или выбрать один"));
        lanes.IsEnabled = audio.Source.Channels > 1;
        var field = new TextBox
        {
            Text = queryText,
            PlaceholderText = T("speech, footsteps, dog barking", "речь, шаги, лай собаки"),
            Background = CanvasBg,
            Foreground = Ink,
            CornerRadius = new(6)
        };
        TextCommands(field);
        Help(field, T("Enter up to six sound descriptions separated by commas. Review the offline English translation of Russian requests before searching.",
            "До шести описаний через запятую. Перед поиском можно проверить английский перевод русских запросов."));
        var threshold = Field(new("score", new("Match threshold", "Порог совпадения"), .05, .95, .5, "", .01,
            new("Lower adds weaker matches. Raise to reduce false hits. Scores are not calibrated probabilities.",
                "Понизьте для слабых совпадений. Повысьте, чтобы убрать ложные. Баллы не являются вероятностью.")), eventThreshold, v =>
            {
                if (eventThreshold != v) MarkEdited();
                eventThreshold = v;
            });
        var previous = Button(T("Results", "Результаты"), T("Review previous matches", "Посмотреть предыдущие совпадения"),
            () => { Dismiss(); ShowEvents(); });
        previous.IsEnabled = timeline.Events.Length > 0;
        string[] Queries() => (field.Text ?? "").Split([',', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
        var guidance = Note("");
        var go = Button(T("Search", "Найти"), T("Search this track locally", "Локальный поиск по текущей дорожке"), async () =>
        {
            string request = field.Text?.Trim() ?? "";
            var track = bus;
            var range = Interval.Range(audio.Source, scope.SelectedIndex == 1 ? timeline.Range : null);
            int selectedChannel = lanes.SelectedIndex - 1;
            var queries = Queries();
            Dismiss();
            if (request != queryText) MarkEdited();
            queryText = request;
            if (!queryText.Any(c => c is >= '\u0400' and <= '\u04ff'))
            {
                await SearchEvents(queries, queries, track, range, selectedChannel);
                return;
            }
            await Job(T("Translating offline…", "Перевожу запросы локально…"), async token =>
            {
                await RequireModel("query-ru-en", token);
                var translated = await engine.Translate(queryText, token);
                var rows = new StackPanel { Spacing = 8 };
                var editors = translated.ModelQueries.Select(q => new TextBox { Text = q, Background = CanvasBg, Foreground = Ink }).ToArray();
                for (int i = 0; i < editors.Length; i++)
                    rows.Children.Add(Columns("*,*", 8, Note(translated.Queries[i]), editors[i]));
                var hint = Note("");
                static bool English(string? word) => !string.IsNullOrWhiteSpace(word) && word.Trim().Length <= 240 &&
                    !word.Any(c => c is >= '\u0400' and <= '\u04ff');
                var use = Button(T("Use descriptions", "Использовать описания"), T("Run FlexSED", "Начать поиск"), async () =>
                {
                    var words = editors.Select(b => b.Text?.Trim() ?? "").ToArray();
                    Dismiss();
                    await SearchEvents(translated.Queries, words, track, range, selectedChannel);
                }, "scan", true);
                void ValidateDescriptions()
                {
                    foreach (var editor in editors)
                        editor.BorderBrush = English(editor.Text) ? Edge : Amber;
                    use.IsEnabled = editors.Length > 0 && editors.All(editor => English(editor.Text));
                    hint.Foreground = use.IsEnabled ? Muted : Amber;
                    hint.Text = use.IsEnabled
                        ? T("CLAP uses the English descriptions. The original labels stay on the timeline.",
                            "CLAP использует английские описания. На дорожке останутся исходные названия.")
                        : T("Enter an English description for each sound, up to 240 characters.",
                            "Для каждого звука введите описание на английском, до 240 символов.");
                }
                foreach (var editor in editors)
                {
                    TextCommands(editor);
                    editor.TextChanged += (_, _) => ValidateDescriptions();
                }
                ValidateDescriptions();
                Sheet(Rows("36,Auto,*,36", 12, DialogTitle("text", T("Review English descriptions", "Проверьте английские описания")),
                    hint, new ScrollViewer { Content = rows }, use), 630, 195 + editors.Length * 46);
                Tell("");
            });
        }, "scan", true);
        void ValidateQuery()
        {
            var words = Queries();
            go.IsEnabled = (field.Text?.Length ?? 0) <= 4096 && words.Length is >= 1 and <= 6 &&
                words.All(q => q.Length <= 120);
            guidance.Foreground = go.IsEnabled || string.IsNullOrWhiteSpace(field.Text) ? Muted : Amber;
            guidance.Text = T("Enter 1–6 sounds separated by commas, up to 120 characters each.",
                "Введите от 1 до 6 звуков через запятую, до 120 символов каждый.");
        }
        field.TextChanged += (_, _) => ValidateQuery();
        ValidateQuery();
        Sheet(Rows("36,Auto,38,36,44,36", 10, DialogTitle("scan", T("Sound search · FlexSED", "Поиск звуков · FlexSED")),
            guidance, field, Columns("*,*", 9, scope, lanes), threshold,
            Columns("Auto,*,Auto", 6, previous, new Border(), go)), 580, 340);
        field.Focus();
    }

    private async Task SearchEvents(string[] labels, string[] translated, Bus track, Interval range, int ch)
    {
        if (audio == null || Busy) return;
        float value = track == Bus.A ? 0 : mix;
        await Job(T("Searching sounds · FlexSED…", "Ищу звуки · FlexSED…"), async token =>
        {
            await RequireModel("flexsed", token);
            var response = await engine.Events(audio, value, ch, labels, translated, eventThreshold, token, range);
            eventTrack = track;
            timeline.EventTrack = track;
            timeline.Events = response.Events;
            timeline.InvalidateVisual();
            eventAnalysis = new EventInfo(track == Bus.A ? "original" : "result",
                (double)range.First / audio.Source.Rate, (double)range.Last / audio.Source.Rate,
                ch + 1, eventThreshold, response.Queries, response.ModelQueries, response.Curves,
                response.FrameRate, response.Model, response.ScoreKind);
            MarkEdited();
            Tell(T($"Sound events · {response.Events.Length}", $"Найдено событий · {response.Events.Length}"));
            ShowEvents();
        });
    }
}
