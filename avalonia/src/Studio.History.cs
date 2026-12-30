using Avalonia.Controls;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private const int MaxEdits = 24;
    private const long HistoryAudioBudget = 512L * 1024 * 1024;
    private enum Change { Processing, Speech, Markers, Notes, Chain }
    private sealed record ChainState(SavedFilters Filters, bool FromB, bool Selection, string Model, string Language);
    private sealed record Snapshot(Change Kind, SessionAudio? Audio, Bus Bus, float Mix, bool FromB,
        SavedSpeech? Speech, SavedSearch? Search, ChainState? Settings, Clip[] Profiles);

    // Most recent first. Only immutable references to existing PCM are kept.
    private readonly List<Snapshot> past = [], future = [];
    private Button redo = null!;
    private string Describe(Change kind) => kind switch
    {
        Change.Processing => T("Apply processing", "Обработка звука"),
        Change.Speech => T("Speech analysis", "Распознавание речи"),
        Change.Markers => T("Speech markers", "Метки речи"),
        Change.Notes => T("Transcript notes", "Правка текста"),
        _ => T("Processing chain", "Цепочка обработки")
    };

    private SavedSearch CurrentSearch() => new(queryText, eventThreshold, eventTrack, timeline.Events, eventAnalysis);

    private Snapshot SnapshotNow(Change kind)
    {
        if (kind == Change.Chain)
        {
            List<Clip> clips = [];
            var settings = CaptureFilters(c => { clips.Add(c); return clips.Count - 1; });
            return new(kind, null, Bus.A, 0, false, null, null,
                new(settings, chainFromB, chainSelection, Models[model], Languages[language]), clips.ToArray());
        }
        // The transcript archive is independent of Undo. Keep only the affected
        // channel and its current text, not another copy of all earlier versions.
        var speech = CaptureSpeech().Single(item => item.Channel == channel) with { History = [] };
        bool render = kind == Change.Processing;
        return new(kind, render ? audio : null, bus, mix, chainFromB, speech,
            render ? CurrentSearch() : null, null, []);
    }

    private void ClearEdits()
    {
        past.Clear();
        future.Clear();
    }

    private void RememberChain() => Remember(SnapshotNow(Change.Chain));
    private void Remember(Snapshot before)
    {
        future.Clear();
        past.Insert(0, before);
        TrimHistory();
        UpdateChainHistory();
    }

    private void TrimHistory()
    {
        if (audio == null) return;
        var clips = new HashSet<Clip>(ReferenceEqualityComparer.Instance) { audio.Source };
        if (audio.Processed != null) clips.Add(audio.Processed);
        if (noiseSample != null) clips.Add(noiseSample.Audio);
        foreach (var step in Enumerable.Range(0, chain.Count).Select(i => chain[i]).Concat(presets))
            if (step.Profile != null) clips.Add(step.Profile.Audio);

        long size = 0;
        int kept = 0;
        void Count(Clip clip)
        {
            if (clips.Add(clip)) size += (long)clip.Samples.Length * sizeof(float);
        }
        // Prefer nearby steps in either direction. Keep at least the nearest
        // processed version even for a single recording larger than the budget.
        for (int i = 0; i < Math.Max(past.Count, future.Count); i++)
        {
            foreach (var stack in new[] { past, future })
            {
                if (i >= stack.Count) continue;
                var step = stack[i];
                long prior = size;
                if (step.Audio?.Processed is { } rendered) Count(rendered);
                foreach (var clip in step.Profiles) Count(clip);
                if (kept >= MaxEdits || prior > 0 && size > HistoryAudioBudget && size > prior)
                    stack.RemoveRange(i, stack.Count - i);
                else
                    kept++;
            }
        }
    }

    private void UpdateHistory()
    {
        void Display(Button button, List<Snapshot> stack, string command, string shortcut)
        {
            button.IsEnabled = stack.Count > 0 && !Busy;
            var label = stack.Count == 0 ? command : $"{command} · {Describe(stack[0].Kind)} ({stack.Count})";
            Help(button, $"{label}  ·  {shortcut}");
        }
        Display(undo, past, T("Undo", "Отменить"), "Ctrl+Z");
        Display(redo, future, T("Redo", "Повторить"), "Ctrl+Y");
    }

    private void UndoProcessing() => MoveEdit(past, future);
    private void RedoProcessing() => MoveEdit(future, past);

    private void MoveEdit(List<Snapshot> from, List<Snapshot> to)
    {
        if (Busy || audio == null || from.Count == 0 || InDialog) return;
        var step = from[0];
        transport.Dispose();
        if (step.Speech != null && channel != step.Speech.Channel)
            SwitchSpeechChannel(step.Speech.Channel);
        var inverse = SnapshotNow(step.Kind);
        if (step.Settings is { } settings)
        {
            RestoreFilters(settings.Filters, step.Profiles);
            chainFromB = settings.FromB && audio.Processed != null;
            chainSelection = settings.Selection;
            model = Array.IndexOf(Models, settings.Model);
            language = Array.IndexOf(Languages, settings.Language);
        }
        if (step.Audio is { } result && step.Search is { } search)
        {
            audio = result;
            bus = step.Bus;
            mix = step.Mix;
            chainFromB = step.FromB;
            eventTrack = timeline.EventTrack = search.Track;
            timeline.Events = search.Events;
            eventAnalysis = search.Analysis;
        }
        if (step.Speech is { } saved)
        {
            if (!timeline.Phrases.SequenceEqual(saved.Rows) && timeline.Phrases.Length > 0)
                ArchivePhrases();
            draft.Body = saved.Body;
            draft.Latest = saved.Latest;
            textSource = saved.Source;
            timeline.Phrases = saved.Rows;
            timeline.Selected = saved.Selected;
            timeline.Range = saved.Start is double start && saved.End is double end ? (start, end) : null;
            RefreshAudio();
            timeline.SetPosition(saved.Position, true);
        }
        from.RemoveAt(0);
        to.Insert(0, inverse);
        TrimHistory();
        MarkEdited();
        BuildLayout();
        if (timeline.Selected >= 0) lines.ScrollIntoView(timeline.Selected);
        Tell((from == past ? T("Undone · ", "Отменено · ") : T("Redone · ", "Повторено · ")) + Describe(step.Kind));
    }

    private void ArchivePhrases()
    {
        transcriptHistory.Insert(0, new(DateTime.Now, timeline.Phrases, textSource));
        if (transcriptHistory.Count > HistoryLimit)
            transcriptHistory.RemoveAt(HistoryLimit);
    }
}
