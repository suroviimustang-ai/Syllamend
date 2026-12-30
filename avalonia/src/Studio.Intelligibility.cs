using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private void AssessSpeech()
    {
        if (audio == null || Busy)
            return;
        var recording = audio;
        var full = T("Full recording", "Вся запись");
        var selection = T($"Selection · {To - From:0.00} s", $"Выделение · {To - From:0.00} с");
        var which = Combo(timeline.Range == null ? [full] : [full, selection], timeline.Range == null ? 0 : 1,
            T("Choose the interval assessed by SQUIM.", "Выберите интервал для оценки SQUIM."));
        var note = Note(T("SQUIM estimates speech clarity on A and, when available, the current B mix. It samples up to six excerpts per channel, each 1–4 seconds long.",
            "SQUIM оценивает разборчивость на A и, если доступна, на B с текущей долей обработки. Для каждого канала выбирается до шести фрагментов по 1–4 секунды."));
        var hint = Text("", 12, Amber);
        Interval Scope() => Interval.Range(recording.Source, which.SelectedIndex == 1 ? timeline.Range : null);
        var go = Button(T("Assess speech", "Оценить речь"), T("Run SQUIM locally", "Запустить локальную модель SQUIM"), async () =>
        {
            var range = Scope();
            int ch = channel;
            float blend = mix;
            Dismiss();
            await Job(T("Estimating intelligibility…", "Оцениваю разборчивость…"), async token =>
            {
                await RequireModel("squim-objective", token);
                var stats = await engine.Assess(recording, blend, ch, range, token);
                token.ThrowIfCancellationRequested();
                ShowIntelligibility(recording, stats.Channels, ch, range, blend);
                Tell("");
            });
        }, "scan", true);
        void CheckDuration()
        {
            go.IsEnabled = Scope().Count >= recording.Source.Rate;
            hint.Text = go.IsEnabled ? "" : T("Choose an interval with at least one second of speech.",
                "Выберите интервал с речью длиной хотя бы одну секунду.");
        }
        which.SelectionChanged += (_, _) => CheckDuration();
        CheckDuration();
        Sheet(Rows("36,*,36,20,36", 8, DialogTitle("scan", T("Intelligibility", "Разборчивость речи")),
            note, which, hint, go), 550, 270);
    }

    private static string ScoreChange(double? a, double? b) =>
        b - a is double delta ? delta.ToString("+0.000;−0.000;0.000") : "—";

    private void ShowIntelligibility(SessionAudio recording, Quality[] reports, int ch, Interval range, float blend)
    {
        bool paired = recording.Processed != null;
        int sides = paired ? 2 : 1;
        if (reports.Length != (ch < 0 ? recording.Source.Channels : 1) ||
            reports.Any(r => r.Medians.Length != sides || r.Excerpts.Any(e => e.Scores.Length != sides)))
            throw new InvalidDataException(T("Incomplete SQUIM report.", "Неполный отчёт SQUIM."));

        Pause();
        var player = new Transport();
        var active = Text("", 12, Mint, true);
        var stop = Button(T("Stop", "Стоп"), T("Stop the excerpt", "Остановить фрагмент"), player.Dispose, "stop");
        stop.IsEnabled = false;
        void Finished(Exception? failure)
        {
            active.Text = failure?.Message ?? "";
            active.Foreground = failure == null ? Mint : Amber;
            stop.IsEnabled = false;
        }
        stop.Click += (_, _) => Finished(null);
        player.Finished += Finished;
        var scroll = new StackPanel { Spacing = 2 };
        string columns = paired ? "*,96,98,104,158" : "*,108,118";
        Control Header(string label)
        {
            var text = Text(label, 12, Muted, true);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            return text;
        }
        var time = Text(T("Excerpt", "Фрагмент"), 12, Muted, true);
        var a = Header(T("A · Original", "A · Исходник"));
        var listen = Header(T("Review", "Проверка"));
        var heading = paired
            ? Columns(columns, 8, time, a, Header(T("B · Mix", "B · Микс")), Header(T("Change B − A", "Разница B − A")), listen)
            : Columns(columns, 8, time, a, listen);
        Control Number(string label, IBrush brush, bool bold)
        {
            var text = Text(label, 14, brush, bold);
            text.FontFamily = Mono;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            return text;
        }
        Control Values(TextBlock label, double?[] scores, Control? actions = null)
        {
            bool summary = actions == null;
            Control Value(double? score) => Number(score?.ToString("0.000") ?? "—", score == null ? Muted : Ink, summary);
            var tools = actions ?? new Border();
            if (!paired)
                return Columns(columns, 8, label, Value(scores[0]), tools);
            var change = ScoreChange(scores[0], scores[1]);
            var tint = change[0] switch { '+' => Mint, '−' => Amber, _ => Muted };
            return Columns(columns, 8, label, Value(scores[0]), Value(scores[1]), Number(change, tint, true), tools);
        }

        // The worker returns times relative to its input slice, including for a single solo channel.
        double offset = (double)range.First / recording.Source.Rate;
        double limit = (double)range.Last / recording.Source.Rate;
        for (int i = 0; i < reports.Length; i++)
        {
            int lane = recording.Source.Channels == 1 ? -1 : ch < 0 ? i : ch;
            string name = recording.Source.Channels switch
            {
                1 => T("Mono", "Моно"),
                2 => lane == 0 ? T("L · Left", "L · Левый") : T("R · Right", "R · Правый"),
                _ => T($"Channel {lane + 1}", $"Канал {lane + 1}")
            };
            var report = reports[i];
            int count = report.Excerpts.Length;
            string description = count == 0 ? T("Too little speech", "Недостаточно речи") :
                T($"Median · n = {count}", $"Медиана · n = {count}");
            var summary = Text($"{name}    ·    {description}", 13, count == 0 ? Amber : Mint, true);
            Help(summary, T("n is the number of sampled excerpts. A median requires a score for every excerpt on that track.",
                "n — число фрагментов. Медиана рассчитывается, если на этой дорожке оценены все фрагменты."));
            scroll.Children.Add(Box(Values(summary, report.Medians), HeaderBg, new(12, 9), 5));
            foreach (var sample in report.Excerpts)
            {
                double start = offset + sample.Start;
                double end = Math.Min(limit, offset + sample.End);
                var label = Text($"{Timeline.Time(start)} – {Timeline.Time(end)}", 13);
                label.FontFamily = Mono;
                Bus listened = bus == Bus.B && paired ? Bus.B : Bus.A;
                void Audition(Bus target)
                {
                    try
                    {
                        player.Play(new MonitorMix(recording, target, lane, blend, match), start, end, start);
                        listened = target;
                        active.Foreground = Mint;
                        active.Text = $"{target}   ·   {name}   ·   {label.Text}";
                        stop.IsEnabled = true;
                    }
                    catch (Exception e) { Finished(e); }
                }
                void Select()
                {
                    Dismiss();
                    channelBox.SelectedIndex = lane + 1;
                    Listen(listened);
                    SelectRange(start, end, -1);
                }
                var playA = Button("A", T("Play original excerpt", "Слушать фрагмент исходника"), () => Audition(Bus.A), "play");
                var playB = Button("B", T("Play processed excerpt", "Слушать фрагмент обработки"), () => Audition(Bus.B), "play");
                playB.IsVisible = paired;
                var select = Button("", T("Select excerpt on the timeline", "Выделить фрагмент на дорожке"), Select, "wave");
                var controls = Row(5, playA, playB, select);
                controls.HorizontalAlignment = HorizontalAlignment.Center;
                var row = Box(Values(label, sample.Scores, controls), CanvasBg, new(12, 3), 5);
                label.DoubleTapped += (_, _) => Select();
                scroll.Children.Add(row);
            }
        }
        var title = DialogTitle("scan", T("Speech intelligibility · SQUIM", "Разборчивость речи · SQUIM"),
            Text(paired ? T($"B mix · {blend:P0}", $"Доля B · {blend:P0}") : "A", 13, Mint));
        var guide = Note(T("Estimated STOI ranges from 0 to 1. Higher scores suggest clearer speech. This is not the percentage of words understood. A dash means there was too little speech for a score.",
            "Прогноз STOI от 0 до 1. Чем выше оценка, тем разборчивее может быть речь. Это не процент понятых слов. Прочерк означает, что для оценки не хватило речи."));
        bool empty = reports.All(r => r.Excerpts.Length == 0);
        if (empty)
        {
            active.Foreground = Amber;
            active.Text = T("Try a longer passage or another channel.", "Попробуйте более длинный фрагмент или другой канал.");
            stop.IsVisible = false;
        }
        var table = new ScrollViewer { Content = scroll, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Sheet(Rows("36,Auto,24,*,36", 10, title, guide, Box(heading, PanelBg, new(12, 0)), table,
            Columns("*,Auto", 10, active, stop)), paired ? 820 : 660, 510, player.Dispose);
    }
}
