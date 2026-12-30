namespace SyllamendStudio;

internal enum Outcome { Audio, Speech, Text }

internal readonly record struct Interval(int First, int Last)
{
    public int Count => Last - First;

    public static Interval FramesOf(Phrase row, int rate) =>
        new((int)Math.Round(row.Start * rate), (int)Math.Round(row.End * rate));

    public bool CrossesEdge(Interval other) => other.Last > First && other.First < Last &&
        (other.First < First || other.Last > Last);

    public static Interval Range(Clip source, (double Start, double End)? range)
    {
        if (range == null)
            return new(0, source.Frames);
        int first = Math.Clamp((int)Math.Round(range.Value.Start * source.Rate), 0, source.Frames - 1);
        int last = Math.Clamp((int)Math.Round(range.Value.End * source.Rate), first + 1, source.Frames);
        return new(first, last);
    }

    public Clip Extract(SessionAudio audio, float mix, int channel)
    {
        var src = audio.Source;
        if (First == 0 && Last == src.Frames && (mix == 0 || mix == 1 || channel < 0))
            return audio.Mix(mix).Select(channel);
        int count = channel >= 0 ? 1 : src.Channels;
        var samples = new float[Count * count];
        for (int i = 0; i < Count; i++)
            for (int c = 0; c < count; c++)
                samples[i * count + c] = audio.Sample((First + i) * src.Channels + (channel < 0 ? c : channel), mix);
        return new(samples, src.Rate, count);
    }

    public Phrase[] Merge(Phrase[] previous, Phrase[] found, int rate)
    {
        double start = (double)First / rate, end = (double)Last / rate;
        var result = new List<Phrase>(previous.Length + found.Length);
        foreach (var old in previous)
        {
            // VAD uses a 16 kHz time base. ASR returns recording-relative sample positions.
            // Comparing seconds here creates sub-sample markers on a repeated selection.
            var span = FramesOf(old, rate);
            if (span.Last <= First || span.First >= Last)
                result.Add(old);
            else
            {
                // Keep only complete timed captions on either side of an edited boundary.
                // The original sentence remains in the transcript editor and marker history.
                Phrase Trim(double left, double right)
                {
                    var segments = old.Segments?.Where(s => Math.Round(s.Start * rate) >= Math.Round(left * rate) &&
                        Math.Round(s.End * rate) <= Math.Round(right * rate)).ToArray() ?? [];
                    return new(left, right, string.Join(" ", segments.Select(s => s.Text.Trim())), Segments: segments);
                }
                if (span.First < First)
                    result.Add(Trim(old.Start, start));
                if (span.Last > Last)
                    result.Add(Trim(end, old.End));
            }
        }
        result.AddRange(found);
        return result.OrderBy(p => p.Start).ToArray();
    }
}

internal sealed record Edit(SessionAudio Session, float Mix, bool FromB, int Channel, Interval Range)
{
    public float InputMix => FromB ? Mix : 0;
    public Clip Input() => Range.Extract(Session, InputMix, Channel);

    public SessionAudio Commit(Clip input, Clip output, string tag)
    {
        var source = Session.Source;
        if (output.Frames != Range.Count || output.Channels != input.Channels || output.Rate != source.Rate)
            throw new InvalidDataException("The processed track does not match the selected range.");
        if (Range.Count == source.Frames && Channel < 0)
            return new SessionAudio(source, output, tag, Channel);

        // Keep previous edits, even when starting a new selection from A.
        var baseline = Session.Mix(Mix);
        var merged = baseline == Session.Source || baseline == Session.Processed
            ? (float[])baseline.Samples.Clone() : baseline.Samples;
        int fade = Math.Min((int)Math.Round(.005 * source.Rate), Range.Count / 2);
        for (int f = 0; f < Range.Count; f++)
        {
            float weight = 1;
            if (Range.First > 0 && f < fade)
                weight = (float)f / Math.Max(1, fade - 1);
            if (Range.Last < source.Frames && Range.Count - f <= fade)
                weight = (float)(Range.Count - 1 - f) / Math.Max(1, fade - 1);
            for (int c = 0; c < output.Channels; c++)
            {
                int src = f * output.Channels + c;
                int dst = (Range.First + f) * source.Channels + (Channel < 0 ? c : Channel);
                // A rerender from A also needs to meet the existing mix at the cut.
                merged[dst] = merged[dst] * (1 - weight) + output.Samples[src] * weight;
            }
        }
        return new SessionAudio(source, new Clip(merged, source.Rate, source.Channels), tag, Channel);
    }
}

internal sealed class ProcessingChain
{
    public const int Limit = 32;
    private readonly List<Stage> steps = [];
    public int Count => steps.Count;
    public Stage this[int index] { get => steps[index]; set => steps[index] = value; }
    public Stage[] Active => steps.Where(s => s.Active).ToArray();

    public bool Add(params Stage[] stages)
    {
        if (Count + stages.Length > Limit)
            return false;
        steps.AddRange(stages);
        return true;
    }

    public void Remove(int index) => steps.RemoveAt(index);
    public void Move(int from, int to) => (steps[from], steps[to]) = (steps[to], steps[from]);
    public void Clear() => steps.Clear();
}

internal sealed record PassResult(Clip Audio, int Completed, string? Note, Exception? Interrupted);

internal sealed partial class Engine
{
    public async Task<PassResult> RenderStages(Clip input, int channel, IEnumerable<Stage> stages,
        CancellationToken token, Action<int, Stage>? starting = null)
    {
        var current = input;
        int done = 0;
        string? note = null;
        foreach (var stage in stages.Where(s => s.Active))
        {
            try
            {
                token.ThrowIfCancellationRequested();
                starting?.Invoke(done + 1, stage);
                Func<Clip>? noise = stage.Id == "spectral" && stage.Profile != null
                    ? () => stage.Profile.Audio.Select(channel) : null;
                var (next, description) = await Run(stage.Request(), () => current, (dir, result) =>
                {
                    var output = Npy.Read(Path.Combine(dir, "output.npy"), input.Rate);
                    if (output.Frames != input.Frames || output.Channels != input.Channels ||
                        Array.Exists(output.Samples, v => !float.IsFinite(v)))
                        throw new InvalidDataException(Language == "ru" ? "Ошибка в результате фильтра." : "Invalid filter output.");
                    return (output, result.Message);
                }, token, noise: noise);
                token.ThrowIfCancellationRequested();
                current = next;
                note = description;
                done++;
            }
            catch (Exception ex) when (done > 0)
            {
                return new(current, done, note, ex);
            }
        }
        return new(current, done, note, null);
    }
}
