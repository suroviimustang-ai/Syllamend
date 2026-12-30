using System.Text;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private sealed class SpeechDraft
    {
        public string? Body { get; set; }
        public Phrase[] Latest { get; set; } = [];
        public List<TranscriptVersion> History { get; } = [];
    }

    private sealed record ChannelView(Phrase[] Rows, string Source, (double Start, double End)? Range,
        int Selected, double Position, SpeechDraft Draft);

    private readonly Dictionary<int, ChannelView> speechViews = [];
    private SpeechDraft draft = new();
    private string EditorText => draft.Body ?? TranscriptText();
    private bool HasDraft => draft.Body == null
        ? timeline.Phrases.Any(p => !string.IsNullOrWhiteSpace(p.Text))
        : !string.IsNullOrWhiteSpace(draft.Body);
    private bool HasRun => draft.Latest.Length > 0;

    private void SwitchSpeechChannel(int next)
    {
        if (Busy || audio == null || next == channel || next < -1 || next >= audio.Source.Channels)
            return;
        bool resume = transport.Playing;
        Pause();
        speechViews[channel] = new(timeline.Phrases, textSource, timeline.Range, timeline.Selected,
            timeline.Position, draft);
        channel = next;
        if (!speechViews.Remove(next, out var view))
            view = new([], "", timeline.Range, -1, timeline.Position, new SpeechDraft());
        draft = view.Draft;
        timeline.Phrases = view.Rows;
        textSource = view.Source;
        timeline.Range = view.Range;
        timeline.Selected = view.Selected;
        RefreshAudio();
        Refill();
        Seek(view.Position);
        State();
        if (resume)
            Play();
    }

    private void DetectSelection()
    {
        if (timeline.Range != null && bus != Bus.Difference)
            _ = RunSteps([], bus == Bus.B, true, Outcome.Speech);
    }

    private static bool NeedsReview(Phrase row) => row.Segments?.Any(s => s.NeedsReview) == true;

    private string ReviewNote(Phrase row)
    {
        string Explain(string key) => key switch
        {
            "low_word_confidence" => T("Uncertain words", "Есть неуверенно распознанные слова"),
            "low_model_score" => T("Low model score", "Низкая оценка модели"),
            "possible_non_speech" => T("Possibly not speech", "Возможно, это не речь"),
            "implausible_text_rate" => T("Too much text for the interval", "Слишком много текста для этого отрезка"),
            "high_compression" or "repetition" or "repeated_segments" => T("Possible repetition", "Возможные повторы"),
            _ => T("Review by ear", "Проверьте на слух")
        };
        var text = new StringBuilder(T("Listen before accepting these words.", "Прослушайте фрагмент перед исправлением."));
        foreach (var segment in row.Segments ?? [])
        {
            if (!segment.NeedsReview) continue;
            text.AppendLine().Append(Timeline.Time(segment.Start)).Append("  ")
                .Append(string.Join(", ", (segment.ReviewReasons ?? []).Select(Explain).Distinct()));
            if (!string.IsNullOrWhiteSpace(segment.CandidateText))
                text.AppendLine().Append(T("Unverified suggestion · ", "Непроверенный вариант · ")).Append(segment.CandidateText);
        }
        return text.ToString();
    }

    private void AppendRun(string origin, Phrase[] completed)
    {
        if (completed.Length == 0)
            return;
        var lines = new StringBuilder(draft.Body ?? "");
        if (lines.Length > 0)
            lines.AppendLine().AppendLine();
        lines.Append(T("Transcription", "Распознавание")).Append(" · ").AppendLine(origin);
        foreach (var row in completed)
        {
            string text = row.Error != null ? T("[Failed] ", "[Ошибка] ") + row.Error :
                string.IsNullOrWhiteSpace(row.Text) ? T("[No speech recognized]", "[Речь не распознана]") : row.Text;
            lines.AppendLine().Append(Timeline.Time(row.Start)).Append(" – ").AppendLine(Timeline.Time(row.End)).AppendLine(text);
        }
        draft.Body = lines.ToString();
        var captions = completed.Where(p => p.Error == null && !string.IsNullOrWhiteSpace(p.Text)).ToArray();
        if (captions.Length > 0)
            draft.Latest = captions;
    }

    private Button transcriptEditor = null!;

    private Button TranscriptButton()
    {
        return transcriptEditor = Button("", T("Transcript editor · Notes and all recognition runs on this channel",
            "Редактор расшифровок · Заметки и все запуски распознавания на этом канале"), EditTranscript, "text");
    }

    private void EditTranscript()
    {
        if (Busy || audio == null)
            return;
        string title = T("Transcript editor", "Редактор расшифровок");
        var field = new TextBox
        {
            Text = EditorText,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Background = CanvasBg,
            Foreground = Ink,
            CornerRadius = new(6),
            Padding = new(12),
            FontSize = 14
        };
        TextCommands(field);
        AutomationProperties.SetName(field, title);
        var append = Button(T("Append markers", "Добавить реплики"), T(
            "Append the current marker texts and timestamps to these notes.",
            "Добавить текст текущих реплик с метками времени в конец заметок."), () =>
        {
            field.Text = (string.IsNullOrEmpty(field.Text) ? "" : field.Text + Environment.NewLine + Environment.NewLine)
                + TranscriptText();
            field.CaretIndex = field.Text?.Length ?? 0;
            field.Focus();
        }, "plus");
        append.IsEnabled = timeline.Phrases.Any(p => !string.IsNullOrWhiteSpace(p.Text));
        var save = Button(T("Save TXT", "Сохранить TXT"), T("Export the entire editor contents", "Сохранить весь текст редактора"),
            () => { Dismiss(); SaveText("draft"); }, "save");
        save.IsEnabled = HasDraft;
        string initial = EditorText;
        var owner = draft;
        bool recorded = false;
        void SyncDraft()
        {
            if (draft != owner) return;
            var edited = field.Text ?? "";
            save.IsEnabled = !string.IsNullOrWhiteSpace(edited);
            if (edited == (draft.Body ?? initial)) return;
            if (!recorded) Remember(SnapshotNow(Change.Notes));
            recorded = true;
            draft.Body = edited;
            MarkEdited();
        }
        void OnEdit(object? sender, TextChangedEventArgs args) => SyncDraft();
        field.TextChanged += OnEdit;
        var subs = Button(T("Latest run · SRT", "Последний запуск · SRT"), T("Export the latest run with recognized speech, using original time codes.",
            "Сохранить субтитры последнего успешного распознавания с исходными метками времени."), () =>
        {
            Dismiss();
            SaveText("latest");
        }, "save");
        subs.IsEnabled = HasRun;
        var done = Button(T("Done", "Готово"), T("Keep changes for this recording", "Оставить изменения для текущей записи"),
            Dismiss, primary: true);
        var note = Note(T("New runs append here. Click Done, then save the session with Ctrl+S to keep notes for every channel. Edit a marker to change subtitles.",
            "Новые результаты добавляются в конец. Нажмите «Готово», затем Ctrl+S, чтобы сохранить заметки всех каналов в сессии. Для правки субтитров измените текст метки."));
        var tools = Columns("Auto,*,Auto,Auto,Auto", 8, append, new Border(), subs, save, done);
        var heading = DialogTitle("text", title, Text(Channels()[channel + 1], 13, Mint));
        Sheet(Rows("36,Auto,*,36", 12, heading, note, field, tools), 780, 535, () =>
        {
            field.TextChanged -= OnEdit;
            SyncDraft();
        });
        field.CaretIndex = field.Text?.Length ?? 0;
        field.Focus();
    }

    private void CheckTranscriptWidth()
    {
        Checks.Require(modelBox.Bounds.Width >= 140 && batchBox.Bounds.Width >= 36 &&
            transcribe.Bounds.Width >= 90 && transcribe.Parent is Grid parent &&
            transcribe.Bounds.Right <= parent.Bounds.Width + 1, "Compact transcript controls");
        var range = timeline.Range;
        int selected = timeline.Selected;
        double position = timeline.Position;
        batchBox.IsChecked = false;
        ClearSelection();
        Checks.Require(!transcribe.IsEnabled, "Selection required in single-fragment mode");
        Choose(0);
        Checks.Require(transcribe.IsEnabled, "Transcribe selected phrase");
        batchBox.IsChecked = true;
        SelectRange(range?.Start ?? 0, range?.End ?? 0, selected);
        Seek(position);
    }

    private void CheckTranscriptFeatures()
    {
        var original = timeline.Phrases;
        var body = EditorText;
        var range = timeline.Range;
        int index = timeline.Selected;
        Checks.Require(channel == -1 && audio?.Source.Channels == 2 && original.Length > 0 && HasRun, "Stereo transcript");
        channelBox.SelectedIndex = 1;
        Checks.Require(channel == 0 && timeline.Phrases.Length == 0 && !HasDraft && !HasRun, "Separate left transcript");
        var row = new Phrase(.25, 4, "one two three", Segments:
            [new(.3, .9, "one"), new(1.4, 2.1, "two"), new(3, 3.8, "three")]);
        var cut = new Interval(100, 300).Merge([row], [], 100);
        Checks.Require(cut.Length == 2 && cut[0].Text == "one" && cut[1].Text == "three", "Captions outside edit");
        var vad = new Phrase(.028, 2.756);
        var exact = Interval.FramesOf(vad, 22050);
        var spoken = new Phrase(exact.First / 22050d, exact.Last / 22050d, "test");
        Checks.Require(exact.Merge([vad], [spoken], 22050).Single() == spoken, "No sub-sample markers");
        SetPhrases([row], "L");
        Choose(0);
        draft.Body = "Заметка";
        AppendRun("L", [row]);
        AppendRun("L", [new Phrase(5, 6, Error: "failed")]);
        Checks.Require(EditorText.StartsWith("Заметка", StringComparison.Ordinal) && EditorText.Contains("failed") &&
            Subtitles(draft.Latest).Contains("00:00:03,000 --> 00:00:03,800"), "Append, errors and timed subtitles");
        using var markers = JsonDocument.Parse(Markers());
        Checks.Require(markers.RootElement.GetProperty("speech_channel").GetInt32() == 1 &&
            markers.RootElement.GetProperty("regions")[0].GetProperty("text").GetString() == row.Text, "Marker JSON");
        SetPhrases([], "");
        channelBox.SelectedIndex = 2;
        Checks.Require(channel == 1 && !HasDraft && timeline.Phrases.Length == 0, "Separate right transcript");
        ClearSelection();
        UndoProcessing();
        Checks.Require(channel == 0 && timeline.Phrases.Single() == row && timeline.Selected == 0 &&
            timeline.Range == (row.Start, row.End) && EditorText.Contains("Заметка") && HasRun,
            "Undo speech processing across channels");
        Checks.Require(future.Count == 1, "Redo history after restoring markers");
        channelBox.SelectedIndex = 2;
        Checks.Require(timeline.Range == null && timeline.Phrases.Length == 0, "Undo changed the other channel");
        channelBox.SelectedIndex = 0;
        Checks.Require(timeline.Selected == index && timeline.Range == range && timeline.Phrases == original &&
            EditorText == body, "Restore stereo view");
    }
}
