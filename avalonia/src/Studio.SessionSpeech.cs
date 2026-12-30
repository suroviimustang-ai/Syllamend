using System.Text.Json;
using System.Text.Json.Serialization;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // The timeline owns the active view. Other channel views live in speechViews.
    // Persist both with the same schema, using properties for the selection endpoints.
    private sealed record SavedSpeech(
        [property: JsonRequired] int Channel,
        Phrase[] Rows,
        string Source,
        double? Start,
        double? End,
        [property: JsonRequired] int Selected,
        [property: JsonRequired] double Position,
        string? Body,
        Phrase[] Latest,
        TranscriptVersion[] History);

    private SavedSpeech[] CaptureSpeech()
    {
        static SavedSpeech Save(int id, ChannelView view) =>
            new(id, view.Rows, view.Source, view.Range?.Start, view.Range?.End, view.Selected,
                view.Position, view.Draft.Body, view.Draft.Latest, view.Draft.History.ToArray());

        var current = new ChannelView(timeline.Phrases, textSource, timeline.Range, timeline.Selected,
            timeline.Position, draft);
        return speechViews.Select(pair => Save(pair.Key, pair.Value)).Append(Save(channel, current))
            .OrderBy(view => view.Channel).ToArray();
    }

    private static void ValidateSpeechSource(Clip source)
    {
        if (source is not { Rate: > 0, Channels: >= 1 and <= 8, Samples.Length: > 0 } ||
            source.Samples.Length % source.Channels != 0)
            throw new InvalidDataException("Invalid audio for speech markers.");
    }

    private static void ValidatePhrases(Phrase[] phrases, Clip source)
    {
        ValidateSpeechSource(source);
        if (phrases == null || phrases.Length > 10_000)
            throw new InvalidDataException("Invalid number of speech markers.");

        int previousEnd = 0;
        int segments = 0;
        foreach (var row in phrases)
        {
            if (row == null || row.Text is not { Length: <= 1_048_576 } || row.Language?.Length > 128 ||
                row.Error?.Length > 65_536 || !double.IsFinite(row.Start) || !double.IsFinite(row.End) ||
                row.Start < 0 || row.End <= row.Start || row.End > source.Duration)
                throw new InvalidDataException("Invalid speech marker.");

            var span = Interval.FramesOf(row, source.Rate);
            if (span.First < previousEnd)
                throw new InvalidDataException("Speech markers must be in order without overlap.");
            previousEnd = span.Last;

            if (row.Segments == null)
                continue;
            if (row.Segments.Length > 100_000 - segments)
                throw new InvalidDataException("Too many subtitle segments.");
            segments += row.Segments.Length;

            // Whisper and Vosk resample each phrase to 16 kHz. A final partial sample can
            // extend the last caption slightly beyond the phrase. Retain the exact ASR times.
            double tolerance = Math.Max(1d / 16000, 1d / source.Rate);
            double previousStart = row.Start - tolerance;
            foreach (var part in row.Segments)
            {
                if (part == null || part.Text is not { Length: <= 1_048_576 } ||
                    part.CandidateText?.Length > 1_048_576 || part.ReviewReasons?.Length > 32 ||
                    part.ReviewReasons?.Any(r => r is not { Length: > 0 and <= 256 }) == true ||
                    !double.IsFinite(part.Start) || !double.IsFinite(part.End) ||
                    part.Start < 0 || part.Start < previousStart || part.End < part.Start ||
                    part.End > row.End + tolerance)
                    throw new InvalidDataException("Invalid subtitle segment.");
                previousStart = part.Start;
            }
        }
    }

    private static void ValidateSpeech(SavedSpeech[] views, int activeChannel, Clip source)
    {
        ValidateSpeechSource(source);
        if (views == null || views.Length == 0 || views.Length > source.Channels + 1)
            throw new InvalidDataException("Invalid number of speech views.");

        var seen = new HashSet<int>();
        foreach (var view in views)
        {
            if (view == null || view.Channel < -1 || view.Channel >= source.Channels ||
                (source.Channels == 1 && view.Channel != -1) || !seen.Add(view.Channel) ||
                view.Source is not { Length: <= 4096 } || view.Body?.Length > 16_777_216 ||
                !double.IsFinite(view.Position) || view.Position < 0 || view.Position > source.Duration)
                throw new InvalidDataException("Invalid speech channel or playhead.");

            ValidatePhrases(view.Rows, source);
            ValidatePhrases(view.Latest, source);
            if (view.Selected < -1 || view.Selected >= view.Rows.Length)
                throw new InvalidDataException("Invalid selected speech marker.");
            if (view.Start is double start && view.End is double end)
            {
                if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start ||
                    end > source.Duration)
                    throw new InvalidDataException("Invalid speech selection.");
                if (view.Selected >= 0)
                {
                    var selected = Interval.FramesOf(view.Rows[view.Selected], source.Rate);
                    if (selected.First != Math.Round(start * source.Rate) ||
                        selected.Last != Math.Round(end * source.Rate))
                        throw new InvalidDataException("The selection does not match the speech marker.");
                }
            }
            else if (view.Start != null || view.End != null || view.Selected >= 0)
                throw new InvalidDataException("Incomplete speech selection.");

            if (view.History == null || view.History.Length > HistoryLimit)
                throw new InvalidDataException("Invalid transcript history.");
            foreach (var version in view.History)
            {
                if (version == null || version.Saved == default || version.Source is not { Length: <= 4096 })
                    throw new InvalidDataException("Invalid transcript version.");
                ValidatePhrases(version.Rows, source);
            }
        }
        if (!seen.Contains(activeChannel))
            throw new InvalidDataException("The active speech channel is missing.");
    }

    // Call after validation and timeline.Set(..., reset: true) for the restored recording.
    private void RestoreSpeech(SavedSpeech[] views)
    {
        speechViews.Clear();
        foreach (var view in views)
        {
            var restored = new SpeechDraft { Body = view.Body, Latest = view.Latest };
            restored.History.AddRange(view.History);
            (double Start, double End)? range = view.Start is double start && view.End is double end
                ? (start, end) : null;
            if (view.Channel != channel)
            {
                speechViews.Add(view.Channel, new(view.Rows, view.Source, range, view.Selected, view.Position, restored));
                continue;
            }

            draft = restored;
            textSource = view.Source;
            timeline.Phrases = view.Rows;
            timeline.Range = range;
            timeline.Selected = view.Selected;
            timeline.SetPosition(view.Position);
        }
    }

    private void CheckSpeechPersistence()
    {
        var source = audio!.Source;
        var before = CaptureSpeech();
        ValidateSpeech(before, channel, source);
        var options = SessionJson;
        var active = before.Single(v => v.Channel == channel);
        var flagged = new Phrase(0, source.Duration, "Проверить", Language: "ru", Segments:
            [new Segment(0, source.Duration, "Проверить", true, "Вариант", ["low_model_score"])]);
        var sample = active with { Latest = [flagged], Body = "Edited text\nПравка" };
        var expected = before.Select(v => v == active ? sample : v).ToArray();
        var json = JsonSerializer.SerializeToUtf8Bytes(expected, options);
        var parsed = JsonSerializer.Deserialize<SavedSpeech[]>(json, options)!;
        ValidateSpeech(parsed, channel, source);
        try
        {
            RestoreSpeech(parsed);
            Checks.Require(JsonSerializer.SerializeToUtf8Bytes(CaptureSpeech(), options).SequenceEqual(json),
                "Transcript JSON round trip including channel drafts and review flags");
        }
        finally { RestoreSpeech(before); }

        void Reject(params SavedSpeech[] invalid)
        {
            try { ValidateSpeech(invalid, channel, source); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Invalid speech session accepted.");
        }
        Reject(active, active);
        Reject(active with { Position = double.NaN });
        Reject(active with { Selected = active.Rows.Length });
        Reject(active with { Start = 0, End = null });
        Reject(active with { Latest = [flagged with { End = source.Duration + 1 }] });
        Reject(active with { History = [null!] });
    }
}
