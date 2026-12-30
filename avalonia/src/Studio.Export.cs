using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private void Save()
    {
        if (Busy || audio == null)
            return;
        var source = Combo(audio.Processed == null ? [T("A · Original", "A · Исходник")] :
            [T("A · Original", "A · Исходник"), T("B · Processed", "B · Обработка")], audio.Processed == null || bus == Bus.A ? 0 : 1,
            T("B uses the current mix. Listening level matching has no effect on export.",
                "B сохраняется с текущей долей обработки. Выравнивание при прослушивании на экспорт не влияет."));
        string full = T("Full recording", "Вся запись");
        var part = Combo(timeline.Range == null ? [full] :
            [full, T($"Selection · {To - From:0.00} s", $"Выделение · {To - From:0.00} с")], timeline.Range == null ? 0 : 1,
            T("Keep the full recording or just the selected time", "Вся запись или только выделенный интервал"));
        var format = Combo(["WAV · PCM 24-bit", "FLAC · PCM 24-bit", "OGG · Vorbis"], 0,
            T("WAV and FLAC are lossless. OGG saves space with lossy compression.",
                "WAV и FLAC сохраняют звук без сжатия с потерями. OGG компактнее, но с потерями."));
        var note = Note(T("All original channels are exported, even if you are listening to just one.",
            "Сохраняются все каналы, даже если прослушивается только один."));
        var go = Button(T("Choose file…", "Выбрать файл…"), T("Choose a new name", "Укажите новое имя"), async () =>
        {
            float value = source.SelectedIndex == 0 ? 0 : mix;
            bool cut = part.SelectedIndex == 1;
            var scope = Interval.Range(audio.Source, cut ? timeline.Range : null);
            var extension = new[] { "wav", "flac", "ogg" }[format.SelectedIndex];
            Dismiss();
            try
            {
                string suffix = (value == 0 ? "-original" : "-clean") + (cut ? "-clip" : "");
                var output = await SavePath(extension, suffix);
                if (output == null)
                    return;
                await Job(T("Saving…", "Сохраняю…"), async token =>
                {
                    await engine.Export(audio, value, path, output, token, scope);
                    Tell(T("Saved · ", "Сохранено · ") + output);
                });
            }
            catch (Exception e) { Failure(e); }
        }, "save", true);
        Sheet(Rows("36,36,36,*,36", 10, DialogTitle("save", T("Export audio", "Экспорт звука")),
            Columns("*,*", 8, source, part), format, note, go), 550, 265);
    }

    private async Task<string?> SavePath(string extension, string suffix)
    {
        var selected = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = T("Export", "Экспорт") + " · " + extension.ToUpperInvariant(),
            SuggestedFileName = Path.GetFileNameWithoutExtension(path) + suffix + "." + extension,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }]
        });
        string? target = selected?.TryGetLocalPath();
        if (target == null)
            return null;
        if (Path.GetFullPath(target).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            throw new IOException(T("Choose a different file name.", "Выберите другое имя файла."));
        if (!Path.GetExtension(target).Equals("." + extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException(T($"Choose a .{extension} file.", $"Укажите файл .{extension}."));
        return target;
    }

    private static string Subtitles(IEnumerable<Phrase> rows)
    {
        static string At(double seconds)
        {
            var t = TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
            return FormattableString.Invariant($"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
        }
        var parts = rows.SelectMany(p => p.Segments is { Length: > 0 } ? p.Segments : [new Segment(p.Start, p.End, p.Text)])
            .Where(s => !string.IsNullOrWhiteSpace(s.Text) && Math.Round(s.End * 1000) > Math.Round(s.Start * 1000))
            .OrderBy(s => s.Start);
        static string Lines(string text) => string.Join("\n", text.ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return string.Join("\n\n", parts.Select((s, i) =>
            $"{i + 1}\n{At(s.Start)} --> {At(s.End)}\n{Lines(s.Text)}")) + "\n";
    }

    private const int HistoryLimit = 12;
    private sealed record TranscriptVersion(DateTime Saved, Phrase[] Rows, string Source);
    private List<TranscriptVersion> transcriptHistory => draft.History;

    private void ShowHistory()
    {
        if (Busy || transcriptHistory.Count == 0)
            return;
        string title = T("Transcript history", "История расшифровок");
        string label = T("Phrases", "Реплик");
        var versions = Combo(transcriptHistory.Select((v, i) =>
            $"{i + 1:00}    ·    {v.Saved:HH:mm:ss}    ·    {label}  {v.Rows.Length}    {v.Source}").ToArray(),
            0, T("Earlier versions of this recording, newest first", "Версии для этой записи, начиная с самой новой"));
        var field = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Background = CanvasBg,
            Foreground = Ink,
            CornerRadius = new(6),
            Padding = new(10)
        };
        TextCommands(field);
        void Display()
        {
            if (versions.SelectedIndex < 0)
                return;
            var rows = transcriptHistory[versions.SelectedIndex].Rows;
            field.Text = string.Join(Environment.NewLine + Environment.NewLine, rows.Select(p =>
                $"{Timeline.Time(p.Start)} – {Timeline.Time(p.End)}   {p.Text}"));
            field.CaretIndex = 0;
        }
        versions.SelectionChanged += (_, _) => Display();
        Display();
        var restore = Button(T("Restore", "Восстановить"), T("Restore these markers and text", "Вернуть метки и текст выбранной версии"), () =>
        {
            if (versions.SelectedIndex < 0)
                return;
            var version = transcriptHistory[versions.SelectedIndex];
            Dismiss();
            SetPhrases(version.Rows, version.Source);
            Tell(T("Restored speech markers and text", "Метки речи и текст восстановлены"));
        }, "undo", true);
        var note = Note(T("Restoring only changes markers and text. History clears when you open another recording.",
            "Восстанавливаются только метки и текст. При открытии другой записи история очищается."));
        Sheet(Rows("36,36,*,Auto", 12, DialogTitle("text", title), versions, field,
            Columns("*,Auto", 12, note, restore)), 690, 459);
    }

    private string TranscriptText() => string.Join(Environment.NewLine, timeline.Phrases.Where(p => !string.IsNullOrWhiteSpace(p.Text))
        .Select(p => $"{Timeline.Time(p.Start)} – {Timeline.Time(p.End)}   {p.Text}"));

    private string Markers()
    {
        return JsonSerializer.Serialize(new
        {
            schema = "voxloom.regions.v1",
            source = path,
            rate = audio!.Source.Rate,
            frames = audio.Source.Frames,
            speech_channel = channel + 1,
            regions = timeline.Phrases.Select(p => new { p.Start, p.End, p.Text }),
            events = timeline.Events.Select(e => new
            {
                e.Start,
                e.End,
                e.Label,
                e.Channel,
                e.Score,
                e.Color,
                track = eventTrack == Bus.B ? "result" : "original"
            }),
            event_analysis = (object?)eventAnalysis ?? new { }
        }, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
        });
    }

    private async void SaveText(string format)
    {
        if (Busy || audio == null)
            return;
        try
        {
            var (extension, suffix) = format switch
            {
                "json" => ("json", "-markers"),
                "draft" => ("txt", "-notes"),
                "latest" => ("srt", "-latest"),
                _ => (format, "-transcript")
            };
            var target = await SavePath(extension, suffix);
            if (target == null)
                return;
            await Job(T("Saving…", "Сохраняю…"), async token =>
            {
                string temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
                try
                {
                    string content = format switch
                    {
                        "srt" => Subtitles(timeline.Phrases),
                        "latest" => Subtitles(draft.Latest),
                        "draft" => EditorText,
                        "json" => Markers(),
                        _ => TranscriptText()
                    };
                    await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), token);
                    token.ThrowIfCancellationRequested();
                    File.Move(temp, target, true);
                    Tell(T("Saved · ", "Сохранено · ") + target);
                }
                finally { File.Delete(temp); }
            });
        }
        catch (Exception e) { Failure(e); }
    }

    private void PhraseEditor(bool add)
    {
        int index = timeline.Selected;
        if (audio == null || Busy || (add ? timeline.Range == null : index < 0))
            return;
        var row = add ? new Phrase(From, To) : timeline.Phrases[index];
        if (add && timeline.Phrases.Any(p => p.Start < row.End && p.End > row.Start))
        {
            Tell(T("This interval overlaps a marker. Edit it or select an unmarked gap.",
                "Интервал пересекается с меткой. Измените её или выделите свободный участок."), true);
            return;
        }
        var field = new TextBox
        {
            Text = row.Text,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Background = CanvasBg,
            Foreground = Ink,
            CornerRadius = new(6),
            Padding = new(10)
        };
        TextCommands(field);
        var save = Button(T("Save", "Сохранить"), T("Keep this phrase with its time interval", "Сохранить реплику и её интервал"), () =>
        {
            var text = field.Text?.Trim() ?? "";
            var updated = row.Text == text ? row : row with { Text = text, Error = null, Segments = null };
            var rows = timeline.Phrases.ToList();
            if (add) rows.Add(updated); else rows[index] = updated;
            var ordered = rows.OrderBy(p => p.Start).ToArray();
            Dismiss();
            SetPhrases(ordered, textSource);
            Choose(Array.IndexOf(ordered, updated));
        }, primary: true);
        var title = DialogTitle("text", T("Speech marker", "Метка речи"),
            Text($"{Timeline.Time(row.Start)} – {Timeline.Time(row.End)}", 13, Mint));
        pendingEditor = () => (field.Text ?? "") != row.Text;
        if (NeedsReview(row))
            Sheet(Rows("36,110,*,36", 12, title, new ScrollViewer { Content = Note(ReviewNote(row), Amber) }, field, save), 625, 395,
                () => pendingEditor = null);
        else
            Sheet(Rows("36,*,36", 12, title, field, save), 625, 260, () => pendingEditor = null);
        field.Focus();
    }

    private void DeletePhrase()
    {
        int index = timeline.Selected;
        if (index < 0 || Busy)
            return;
        SetPhrases(timeline.Phrases.Where((_, i) => i != index).ToArray(), textSource);
        ClearSelection();
    }

    private async void TranscribeSelection()
    {
        if (audio == null || Busy || timeline.Range == null || bus == Bus.Difference)
            return;
        var scope = Interval.Range(audio.Source, timeline.Range);
        var row = new Phrase((double)scope.First / audio.Source.Rate, (double)scope.Last / audio.Source.Rate);
        var session = audio;
        float value = bus == Bus.A ? 0 : mix;
        await Job(T("Transcribing selection…", "Распознаю выделение…"), async token =>
        {
            await Recognize(session, value, channel, true, scope, false, token, [row]);
        });
    }
}
