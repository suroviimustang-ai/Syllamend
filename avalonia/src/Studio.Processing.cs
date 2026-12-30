using Avalonia.Controls;
using Avalonia.Media;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private Button undo = null!, settings = null!, chainButton = null!, enqueue = null!, vadButton = null!;
    private readonly Stage[] presets = Filters.All.Select(filter => new Stage(filter)).ToArray();
    private readonly ProcessingChain chain = new();
    private NoiseSample? noiseSample;
    private double vadThreshold = Filters.Threshold.Default;
    private int vadSilence = (int)Filters.Silence.Default;
    private Outcome outcome;
    private bool chainFromB, chainSelection = true;
    private int selectedStep;

    private void ResetProcessing()
    {
        noiseSample = null;
        ClearEdits();
        speechViews.Clear();
        draft = new SpeechDraft();
        batchBox.IsChecked = true;
        chain.Clear();
        selectedStep = 0;
        outcome = Outcome.Audio;
        chainFromB = false;
        chainSelection = true;
        for (int i = 0; i < presets.Length; i++)
            presets[i] = presets[i] with { Profile = null };
        mix = audio?.Processed == null ? 1 : .9f;
        SyncMix();
    }

    private void SyncMix()
    {
        building = true;
        try { slider.Value = Math.Round(mix * 100); }
        finally { building = false; }
    }

    private void UpdateProcessing(bool available)
    {
        settings.IsEnabled = chainButton.IsEnabled = available && !Busy;
        enqueue.IsEnabled = available && !Busy && chain.Count < ProcessingChain.Limit;
        UpdateHistory();
        vadButton.IsEnabled = !Busy;
        transcriptEditor.IsEnabled = available && !Busy;
        render.IsEnabled = available && !Busy && bus != Bus.Difference && presets[method].Active;
        var input = bus == Bus.B ? "B" : "A";
        var scope = timeline.Range == null ? T("full track", "вся запись") : T("selection", "выделение");
        var current = presets[method];
        string description = $"{current.Filter.Name.In(ru)} · {current.Summary(ru)}";
        string tip = bus == Bus.Difference ? T("Choose A or B first", "Сначала выберите A или B") :
            $"{description}\n{input} → B · {scope}{ChannelName(channel)}";
        Help(render, tip);
        Help(settings, T("Settings and preview", "Настройки и прослушивание") + "\n" + description);
        Style(chainButton, chain.Count == 0 ? Raised : Tinted, chain.Count == 0 ? Ink : Mint,
            T($"Chain · {chain.Count}", $"Цепочка · {chain.Count}"), "chain");
        string action = current.Filter.Normalizes ? T("Normalize", "Нормировать") : T("Apply", "Применить");
        Style(render, Mint, Deep, action, current.Filter.Normalizes && compact ? null : "spark");
    }

    private void Append(Stage stage)
    {
        if (chain.Count >= ProcessingChain.Limit)
            return;
        RememberChain();
        chain.Add(stage);
        selectedStep = chain.Count - 1;
        MarkEdited();
        Tell(T($"Added step {chain.Count} · Open Chain to review and run", $"Добавлен этап {chain.Count} · Откройте «Цепочка» для настройки и запуска"));
        State();
    }

    private void SetPhrases(Phrase[] phrases, string origin, bool remember = true, bool partOfRun = false)
    {
        if (!partOfRun) Remember(SnapshotNow(Change.Markers));
        MarkEdited();
        if (remember && timeline.Phrases.Length > 0 && !timeline.Phrases.SequenceEqual(phrases))
            ArchivePhrases();
        textSource = phrases.Length == 0 ? "" : origin;
        timeline.Phrases = phrases;
        timeline.Selected = -1;
        if (timeline.Range != null && audio != null)
        {
            var selection = Interval.Range(audio.Source, timeline.Range);
            timeline.Selected = Array.FindIndex(phrases, r => Interval.FramesOf(r, audio.Source.Rate) == selection);
        }
        Refill();
        State();
    }

    private async Task RunSteps(Stage[] steps, bool fromB, bool selection, Outcome finish)
    {
        if (Busy || audio == null || (fromB && audio.Processed == null))
            return;
        steps = steps.Where(s => s.Active).ToArray();
        if (steps.Length == 0 && finish == Outcome.Audio)
            return;
        var before = SnapshotNow(steps.Length > 0 ? Change.Processing : Change.Speech);
        var range = Interval.Range(audio.Source, selection ? timeline.Range : null);
        var edit = new Edit(audio, mix, fromB, channel, range);
        await Job(T("Preparing audio…", "Готовлю запись…"), async token =>
        {
            if (steps.Any(s => s.Id == "deepfilter"))
                await RequireModel("DeepFilterNet3", token);
            if (finish == Outcome.Text)
                await CheckRecognizer(token);
            if (steps.Length > 0)
            {
                var input = await Task.Run(edit.Input, token);
                var result = await engine.RenderStages(input, edit.Channel, steps, token, (n, stage) =>
                    Tell(T($"Step {n} / {steps.Length}  ·  ", $"Этап {n} / {steps.Length}  ·  ") +
                         stage.Filter.Name.In(ru) + "  ·  " + stage.Summary(ru)));
                string tag = result.Completed == 1 ? steps[0].Id : $"FX × {result.Completed}";
                var next = await Task.Run(() => edit.Commit(input, result.Audio, tag));
                Remember(before);
                audio = next;
                MarkEdited();
                InvalidateAnalysis();
                // Freeze the old mix into the input exactly once. The new B starts fully wet.
                mix = 1;
                SyncMix();
                Listen(Bus.B);
                if (result.Interrupted is { } stopped)
                {
                    var reason = stopped is OperationCanceledException ? T("Cancelled", "Отменено") : stopped.Message;
                    Tell(T($"Kept {result.Completed} of {steps.Length} stages. Undo restores the previous result.",
                        $"Сохранено этапов {result.Completed} из {steps.Length}. Можно отменить всю цепочку.") + "  ·  " + reason, true);
                    return;
                }
                Tell(result.Note ?? T($"B ready · Steps completed: {result.Completed}. Undo with Ctrl+Z.",
                    $"Дорожка B готова · Этапов выполнено — {result.Completed}. Отмена по Ctrl+Z."));
            }
            else
                Listen(fromB ? Bus.B : Bus.A);
            if (finish == Outcome.Audio)
                return;
            token.ThrowIfCancellationRequested();
            await Recognize(audio, steps.Length > 0 ? 1 : edit.InputMix, edit.Channel, finish == Outcome.Text,
                selection ? range : null, true, token, historyRecorded: steps.Length > 0);
        });
    }

    private async Task Recognize(SessionAudio input, float fraction, int selectedChannel, bool recognize,
        Interval? scope, bool redetect, CancellationToken token, Phrase[]? manual = null, bool historyRecorded = false)
    {
        var before = historyRecorded ? null : SnapshotNow(Change.Speech);
        var prior = timeline.Phrases;
        string origin = (fraction == 0 ? "A" : $"B · {ResultName(input)} {fraction * 100:0}%") + ChannelName(selectedChannel);
        var found = manual ?? prior;
        if (recognize)
            await CheckRecognizer(token);
        // Keep one entry for this entire analysis, regardless of how many progress events arrive.
        bool remember = true;
        void Show(Phrase[] phrases)
        {
            if (remember)
            {
                if (before != null) Remember(before);
                draft.Body ??= TranscriptText();
                if (scope is { } bounds)
                {
                    foreach (var old in prior.Where(p => !string.IsNullOrWhiteSpace(p.Text) &&
                        bounds.CrossesEdge(Interval.FramesOf(p, input.Source.Rate))))
                    {
                        string caption = $"{Timeline.Time(old.Start)} – {Timeline.Time(old.End)}   {old.Text}";
                        if (!draft.Body.Contains(caption, StringComparison.Ordinal))
                            draft.Body += Environment.NewLine + caption;
                    }
                }
            }
            var next = scope is { } range ? range.Merge(prior, phrases, input.Source.Rate) : phrases;
            SetPhrases(next, origin, remember, partOfRun: true);
            remember = false;
        }

        if (redetect || !recognize || found.Length == 0)
        {
            Tell(T("Finding speech · Silero VAD", "Поиск речи · Silero VAD"));
            found = await engine.Detect(input, fraction, selectedChannel, token, scope, vadThreshold, vadSilence);
            token.ThrowIfCancellationRequested();
            Show(found);
        }
        if (found.Length == 0)
        {
            Tell(T("No speech found. Try lowering the speech threshold.", "Речь не найдена. Попробуйте понизить порог речи."), true);
            return;
        }
        if (!recognize)
        {
            Tell(T($"Speech regions  ·  {found.Length}", $"Найдено реплик  ·  {found.Length}"));
            return;
        }
        var title = T("Transcribing", "Распознаю");
        int total = found.Length;
        Tell($"{title}  ·  0 / {total}");
        int completed = 0;
        var partial = (Phrase[])found.Clone();
        var progress = new Progress<Phrase>(row =>
        {
            if (job?.Token != token || completed >= total)
                return;
            partial[completed++] = row;
            Show((Phrase[])partial.Clone());
            Tell($"{title}  ·  {completed} / {total}");
        });
        var heading = $"{origin} · {ModelNames[model]}";
        Phrase[]? recognized = null;
        try
        {
            recognized = await engine.Transcribe(input, fraction, selectedChannel, found, Models[model],
                Languages[model switch { 3 => 1, 4 => 2, _ => language }], token, progress);
            token.ThrowIfCancellationRequested();
            Show(recognized);
        }
        finally
        {
            // Only completed items enter the editor. Keep any partial result after cancellation.
            AppendRun(heading, recognized ?? partial[..completed]);
        }
        int failures = recognized.Count(r => r.Error != null);
        int texts = recognized.Count(r => !string.IsNullOrWhiteSpace(r.Text));
        int flagged = recognized.Count(NeedsReview);
        var languageHint = recognized.Length == 1 && !string.IsNullOrWhiteSpace(recognized[0].Language)
            ? T(" · Language ", " · Язык ") + recognized[0].Language : "";
        var reviewHint = flagged > 0 ? T($" · Listen to review {flagged}", $" · Проверьте на слух {flagged}") : "";
        Tell(failures > 0 ? T($"Could not transcribe {failures} phrases · ", $"Ошибок распознавания — {failures} · ") +
            recognized.First(r => r.Error != null).Error :
            T($"Phrases with text  ·  {texts} / {total}", $"Реплик с текстом  ·  {texts} / {total}") +
            languageHint + reviewHint, failures > 0);
    }
}
