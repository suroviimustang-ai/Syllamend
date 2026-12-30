using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private sealed record TranscriptHit(int Index, Phrase Phrase, string Text, bool Review)
    {
        public static TranscriptHit FromPhrase(Phrase phrase, int index) =>
            new(index, phrase, phrase.Text.ReplaceLineEndings(" "), phrase.Error != null || NeedsReview(phrase));

        public bool Matches(string query, bool onlyReview) => (!onlyReview || Review) &&
            Text.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private Control TranscriptResult(TranscriptHit hit, string query)
    {
        var phrase = hit.Phrase;
        var time = Text($"{Timeline.Time(phrase.Start)} – {Timeline.Time(phrase.End)}", 12, Muted);
        time.FontFamily = Mono;
        var flag = Text(hit.Review ? "△" : "", 14, Amber);
        var label = Text("", 13.5, Ink);
        var text = hit.Text;
        int index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            label.Text = phrase.Error ?? (phrase.Segments == null ? T("Speech detected", "Обнаружена речь") :
                T("No speech recognized", "Речь не распознана"));
            label.Foreground = hit.Review ? Amber : Muted;
        }
        else if (query.Length == 0 || index < 0)
            label.Text = text;
        else
        {
            // Keep a match late in a long paragraph visible even when the row is ellipsized.
            int first = Math.Max(0, index - 20);
            if (first > 0 && char.IsLowSurrogate(text[first])) first--;
            var runs = label.Inlines!;
            runs.Add(new Run((first > 0 ? "…" : "") + text[first..index]));
            runs.Add(new Run(text.Substring(index, query.Length)) { Foreground = Mint, FontWeight = FontWeight.Bold });
            runs.Add(new Run(text[(index + query.Length)..]));
        }
        var result = Columns("168,16,*", 5, time, flag, label);
        result.Height = 34;
        Help(result, phrase.Error ?? (hit.Review ? ReviewNote(phrase) : phrase.Text));
        return result;
    }

    private void FindTranscript()
    {
        if (Busy || audio == null || InDialog || timeline.Phrases.Length == 0)
            return;
        var source = timeline.Phrases.Select(TranscriptHit.FromPhrase).ToArray();
        var monitor = Monitor();
        var player = new Transport();
        var field = new TextBox
        {
            PlaceholderText = T("Word or phrase on this channel", "Слово или фраза на этом канале"),
            Background = CanvasBg,
            Foreground = Ink,
            Padding = new(10, 6),
            CornerRadius = new(6)
        };
        TextCommands(field);
        AutomationProperties.SetName(field, T("Search transcript", "Поиск по расшифровке"));
        Help(field, T("Search marker text on the current channel, ignoring case. Notes and previous runs are excluded.",
            "Поиск по тексту реплик на текущем канале без учёта регистра. Заметки и предыдущие запуски не учитываются."));
        var review = new CheckBox { Content = T("Needs review only", "Только для проверки"), Foreground = Ink };
        Help(review, T("Show uncertain phrases and recognition errors. Clear the query to see all of them.",
            "Показать сомнительные реплики и ошибки распознавания. Очистите строку поиска, чтобы увидеть их все."));
        var count = Text("", 13, Mint, true);
        var status = Text("", 12, Muted);
        string query = "";
        var list = new ListBox
        {
            Background = CanvasBg,
            BorderThickness = new(0),
            ItemTemplate = new FuncDataTemplate<TranscriptHit>((item, _) =>
                item == null ? new Border() : TranscriptResult(item, query))
        };
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(10, 0)),
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
            }
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Tinted) }
        });

        void Jump(TranscriptHit hit)
        {
            Dismiss();
            Choose(hit.Index);
        }
        var go = Button(T("Go to marker", "К реплике"), T("Select the phrase on the timeline · Enter",
            "Выделить реплику на дорожке · Enter"), () =>
        {
            if (list.SelectedItem is TranscriptHit hit) Jump(hit);
        }, "wave", true);
        list.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control { DataContext: TranscriptHit hit }) Jump(hit);
        };
        Button play = null!;
        play = Button(T("Listen", "Слушать"), T("Play or stop the selected phrase · Ctrl+Enter",
            "Слушать или остановить реплику · Ctrl+Enter"), Audition, "play");
        void RefreshTransport(Exception? failure = null)
        {
            player.Dispose();
            Style(play, Raised, Ink, T("Listen", "Слушать"), "play");
            status.Foreground = failure == null ? Muted : Amber;
            status.Text = failure?.Message ?? T("↑ ↓  Move    Ctrl+Enter  Listen    Enter  Go to marker",
                "↑ ↓  Выбор    Ctrl+Enter  Слушать    Enter  К реплике");
        }
        void Audition()
        {
            if (player.Playing)
            {
                RefreshTransport();
                return;
            }
            if (list.SelectedItem is not TranscriptHit hit) return;
            Pause();
            try
            {
                var row = hit.Phrase;
                player.Play(monitor, row.Start, row.End, row.Start);
                Style(play, Raised, Ink, T("Stop", "Стоп"), "stop");
                status.Foreground = Mint;
                status.Text = $"{Timeline.Time(row.Start)}  –  {Timeline.Time(row.End)}";
            }
            catch (Exception e) { RefreshTransport(e); }
        }
        player.Finished += RefreshTransport;
        list.SelectionChanged += (_, _) =>
        {
            RefreshTransport();
            play.IsEnabled = go.IsEnabled = list.SelectedItem != null;
        };
        void Refresh()
        {
            query = field.Text?.Trim() ?? "";
            bool onlyReview = review.IsChecked == true;
            var rows = source.Where(row => row.Matches(query, onlyReview)).ToArray();
            list.ItemsSource = rows;
            list.SelectedIndex = rows.Length > 0 ? 0 : -1;
            if (rows.Length > 0) list.ScrollIntoView(0);
            play.IsEnabled = go.IsEnabled = rows.Length > 0;
            count.Text = rows.Length == 0 ? T("No matches", "Нет совпадений") :
                T($"Phrases · {rows.Length} / {source.Length}", $"Реплики · {rows.Length} / {source.Length}");
            count.Foreground = rows.Length == 0 ? Amber : Mint;
        }
        field.TextChanging += (_, _) => Refresh();
        review.IsCheckedChanged += (_, _) => Refresh();
        Refresh();
        string track = bus == Bus.Difference ? "Δ" : bus.ToString();
        var title = DialogTitle("text", T("Find in transcript", "Поиск по расшифровке"), count);
        var panel = Rows("36,36,*,36", 10, title, Columns("*,Auto", 12, field, review), list,
            Columns("*,Auto", 8, status, Row(8, Text($"{track} · {Channels()[channel + 1]}", 12, Muted), play, go)));
        panel.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
            {
                field.Focus();
                field.SelectAll();
            }
            else if (e.Source is TextBox && e.KeyModifiers == KeyModifiers.None && e.Key is Key.Up or Key.Down && list.ItemCount > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, list.ItemCount - 1);
                list.ScrollIntoView(list.SelectedIndex);
            }
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
                Audition();
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is not Avalonia.Controls.Button &&
                list.SelectedItem is TranscriptHit hit)
                Jump(hit);
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Sheet(panel, 800, 465, player.Dispose);
        field.Focus();
    }
}
