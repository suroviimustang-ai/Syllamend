using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // A session contains data only. File paths from its manifest never select a worker,
    // open a recording or connect a model. Clip 0 is the original shared by A, B and Undo.
    private sealed record SavedAudio(int? Processed, string Method, int Target, Bus Bus, float Mix, int Channel);
    private sealed record SavedUndo(SavedAudio Audio, Phrase[] Phrases, string TextSource);
    private sealed record SavedChange(Change Kind, SavedAudio? Audio, bool FromB, SavedSpeech? Speech,
        SavedSearch? Search, ChainState? Settings, int[] Profiles);
    private sealed record SavedView(bool Spectrum, bool AutoScale, double Offset, double Duration,
        bool Match, bool Repeat,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? DisplayGain = null);
    private sealed record SavedSearch(string Query, double Threshold, Bus Track, DetectedEvent[] Events,
        EventInfo? Analysis);
    private sealed record SavedWorkspace(int Version, string SourcePath, SavedAudio Current, SavedUndo? Undo,
        SavedView View, SavedFilters Filters, bool ChainFromB, bool ChainSelection, string Model,
        string Language, bool Batch, SavedSpeech[] Speech, SavedSearch Search,
        SavedChange[]? Past = null, SavedChange[]? Future = null);
    private sealed record LoadedWorkspace(SavedWorkspace Data, Clip[] Clips, SessionAudio Current,
        Snapshot[] Past, Snapshot[] Future);

    private static readonly JsonSerializerOptions SessionJson = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };

    private (SavedWorkspace Data, Clip[] Clips) CaptureWorkspace()
    {
        var current = audio ?? throw new InvalidOperationException();
        var clips = new List<Clip> { current.Source };
        int Register(Clip clip)
        {
            int index = clips.FindIndex(c => ReferenceEquals(c, clip));
            if (index >= 0)
                return index;
            clips.Add(clip);
            return clips.Count - 1;
        }
        SavedAudio Track(SessionAudio session, Bus input, float amount, int ch) =>
            new(session.Processed == null ? null : Register(session.Processed), session.Method,
                session.Target, input, amount, ch);

        SavedChange SaveChange(Snapshot item) => new(item.Kind,
            item.Audio == null ? null : Track(item.Audio, item.Bus, item.Mix, item.Speech!.Channel),
            item.FromB, item.Speech, item.Search, item.Settings, item.Profiles.Select(Register).ToArray());
        var now = Track(current, bus, mix, channel);
        var (offset, duration) = timeline.VisibleRange;
        var view = new SavedView(spectrum, timeline.AutoScale, offset, duration, match, transport.Repeat,
            timeline.DisplayGain == 1 ? null : timeline.DisplayGain);
        var state = new SavedWorkspace(2, path, now, null, view, CaptureFilters(Register),
            chainFromB, chainSelection, Models[model], Languages[language], batch, CaptureSpeech(), CurrentSearch(),
            past.Select(SaveChange).ToArray(), future.Select(SaveChange).ToArray());
        return (state, clips.ToArray());
    }

    private static (byte[] Manifest, Clip[] Clips, bool Trimmed) EncodeSession(
        SavedWorkspace data, Clip[] clips, CancellationToken token)
    {
        // Audio blocks are registered in first-use order. Drop only a suffix of the
        // history when a long recording or transcript would exceed the file limits.
        ValidateWorkspace(data, clips);
        int used = new int?[] { data.Current.Processed, data.Filters.Noise?.ClipIndex }
            .Concat(data.Filters.Presets.Concat(data.Filters.Steps).Select(x => x.Profile?.ClipIndex))
            .Max() + 1 ?? 1;
        var empty = data with { Past = [], Future = [] };
        var past = new List<SavedChange>();
        var future = new List<SavedChange>();
        int remaining = 64 * 1024 * 1024 - JsonSerializer.SerializeToUtf8Bytes(empty, SessionJson).Length;
        long pcm = clips.Take(used).Sum(c => c.Samples.LongLength * sizeof(float));
        foreach (var step in data.Past!.Concat(data.Future!))
        {
            token.ThrowIfCancellationRequested();
            int next = Math.Max(used, 1 + Math.Max(step.Audio?.Processed ?? 0, step.Profiles.DefaultIfEmpty().Max()));
            for (int i = used; i < next; i++) pcm += clips[i].Samples.LongLength * sizeof(float);
            if (next > 128 || pcm > 6L * 1024 * 1024 * 1024) break;
            remaining -= JsonSerializer.SerializeToUtf8Bytes(step, SessionJson).Length + 1;
            if (remaining < 0) break;
            used = next;
            (past.Count < data.Past!.Length ? past : future).Add(step);
        }
        bool trimmed = past.Count != data.Past!.Length || future.Count != data.Future!.Length;
        if (trimmed) data = data with { Past = past.ToArray(), Future = future.ToArray() };
        return (JsonSerializer.SerializeToUtf8Bytes(data, SessionJson), clips[..used], trimmed);
    }

    private static void ValidateWorkspace(SavedWorkspace data, Clip[] clips)
    {
        if (data.Version is not (1 or 2) || clips.Length == 0 || string.IsNullOrWhiteSpace(data.SourcePath) ||
            !Path.IsPathFullyQualified(data.SourcePath) || string.IsNullOrWhiteSpace(Path.GetFileName(data.SourcePath)) ||
            data.SourcePath.Length > 32767 || data.SourcePath.Any(char.IsControl) ||
            !Models.Contains(data.Model) || !SupportsLanguage(data.Model, data.Language))
            throw new InvalidDataException("Unknown session version, recording or recognizer.");
        var source = clips[0];
        void CheckAudio(SavedAudio track)
        {
            if (!Enum.IsDefined(track.Bus) || !float.IsFinite(track.Mix) || track.Mix is < 0 or > 1 ||
                track.Channel < -1 || track.Channel >= source.Channels ||
                track.Target < -1 || track.Target >= source.Channels || track.Method.Length > 80 ||
                track.Processed == null && track.Bus != Bus.A)
                throw new InvalidDataException("Invalid monitor or channel.");
            if (track.Processed is int i && (i < 0 || i >= clips.Length ||
                clips[i].Channels != source.Channels || clips[i].Rate != source.Rate ||
                clips[i].Frames != source.Frames))
                throw new InvalidDataException("Processed audio does not match the recording.");
        }

        CheckAudio(data.Current);
        if (data.Undo is { } old)
        {
            CheckAudio(old.Audio);
            ValidatePhrases(old.Phrases, source);
        }
        var view = data.View;
        if (!double.IsFinite(view.Offset) || !double.IsFinite(view.Duration) || view.Offset < 0 ||
            view.Duration < Math.Min(.08, source.Duration) || view.Duration > source.Duration ||
            view.Offset > source.Duration - view.Duration ||
            view.DisplayGain is { } gain && (!double.IsFinite(gain) || gain is < Timeline.MinimumGain or > Timeline.MaximumGain))
            throw new InvalidDataException("Invalid timeline zoom.");
        ValidateFilters(data.Filters, source, clips);
        ValidateSpeech(data.Speech, data.Current.Channel, source);
        ValidateSearch(data.Search, source, data.Current.Processed != null);
        if (data.Version == 1 && data.Past == null && data.Future == null) return;
        if (data.Version != 2 || data.Undo != null || data.Past == null || data.Future == null ||
            data.Past.Length + data.Future.Length > MaxEdits)
            throw new InvalidDataException("Invalid session edit history.");
        foreach (var step in data.Past.Concat(data.Future))
        {
            if (step == null || !Enum.IsDefined(step.Kind) || step.Profiles.Length > 36 ||
                step.Profiles.Any(i => i < 0 || i >= clips.Length) ||
                (step.Kind == Change.Processing) != (step.Audio != null) ||
                (step.Kind == Change.Processing) != (step.Search != null) ||
                (step.Kind == Change.Chain) != (step.Settings != null) ||
                (step.Kind == Change.Chain) == (step.Speech != null) ||
                step.Kind != Change.Chain && step.Profiles.Length != 0)
                throw new InvalidDataException("Invalid history entry.");
            if (step.Speech is { } speech)
                ValidateSpeech([speech], speech.Channel, source);
            if (step.Audio is { } track)
            {
                CheckAudio(track);
                if (step.Speech!.Channel != track.Channel)
                    throw new InvalidDataException("Invalid history channel.");
                ValidateSearch(step.Search!, source, track.Processed != null);
            }
            if (step.Settings is { } rack)
            {
                if (!Models.Contains(rack.Model) || !SupportsLanguage(rack.Model, rack.Language))
                    throw new InvalidDataException("Invalid recognition settings.");
                ValidateFilters(rack.Filters, source, step.Profiles.Select(i => clips[i]).ToArray());
            }
        }
    }

    private static void ValidateSearch(SavedSearch search, Clip source, bool hasB)
    {
        bool ValidTime(double start, double end) => start >= 0 && end > start && end <= source.Duration + 1e-6;
        if (search.Track is not (Bus.A or Bus.B) || search.Track == Bus.B && !hasB ||
            search.Query.Length > 4096 || search.Threshold is < .05 or > .95 || search.Events.Length > 100000 ||
            search.Events.Any(e => e == null || !ValidTime(e.Start, e.End) ||
                e.Channel < 1 || e.Channel > source.Channels || string.IsNullOrEmpty(e.Label) ||
                string.IsNullOrEmpty(e.Color) || !Color.TryParse(e.Color, out _)))
            throw new InvalidDataException("Invalid sound search results.");
        if (search.Analysis is { } info && (!ValidTime(info.Start, info.End) ||
            info.Channel < 0 || info.Channel > source.Channels || info.Threshold is < .05 or > .95 ||
            info.Track != (search.Track == Bus.A ? "original" : "result")))
            throw new InvalidDataException("Invalid sound search settings.");
    }

    private static LoadedWorkspace ReadWorkspace(string fileName, CancellationToken token)
    {
        var (manifest, clips) = SessionFile.Read(fileName, token);
        var data = JsonSerializer.Deserialize<SavedWorkspace>(manifest, SessionJson)
            ?? throw new InvalidDataException("Missing session metadata.");
        ValidateWorkspace(data, clips);
        SessionAudio Create(SavedAudio state)
        {
            token.ThrowIfCancellationRequested();
            var output = state.Processed is int index ? clips[index] : null;
            return new SessionAudio(clips[0], output, state.Method, state.Target);
        }

        Snapshot LoadChange(SavedChange step) => new(step.Kind, step.Audio == null ? null : Create(step.Audio),
            step.Audio?.Bus ?? Bus.A, step.Audio?.Mix ?? 0, step.FromB, step.Speech, step.Search,
            step.Settings, step.Profiles.Select(i => clips[i]).ToArray());
        var current = Create(data.Current);
        var past = (data.Past ?? []).Select(LoadChange).ToArray();
        var future = (data.Future ?? []).Select(LoadChange).ToArray();
        if (data.Undo is { } old)
        {
            var saved = old.Audio;
            var view = data.Speech.FirstOrDefault(s => s.Channel == saved.Channel);
            var speech = new SavedSpeech(saved.Channel, old.Phrases, old.TextSource, view?.Start, view?.End,
                -1, view?.Position ?? 0, view?.Body, view?.Latest ?? [], []);
            ValidateSpeech([speech], saved.Channel, clips[0]);
            var search = data.Search.Track == Bus.A ? data.Search :
                new SavedSearch(data.Search.Query, data.Search.Threshold, Bus.A, [], null);
            past = [new(Change.Processing, Create(saved), saved.Bus, saved.Mix, false, speech, search, null, [])];
        }
        token.ThrowIfCancellationRequested();
        return new(data, clips, current, past, future);
    }

    private void RestoreWorkspace(string? fileName, LoadedWorkspace loaded)
    {
        var data = loaded.Data;
        transport.Dispose();
        audio = loaded.Current;
        ClearEdits();
        past.AddRange(loaded.Past);
        future.AddRange(loaded.Future);
        demoLoaded = false;
        path = data.SourcePath;
        channel = data.Current.Channel;
        bus = data.Current.Bus;
        mix = data.Current.Mix;
        match = data.View.Match;
        spectrum = data.View.Spectrum;
        transport.Repeat = data.View.Repeat;
        batch = data.Batch;
        model = Array.IndexOf(Models, data.Model);
        language = Array.IndexOf(Languages, data.Language);
        RestoreFilters(data.Filters, loaded.Clips);
        TrimHistory();
        chainFromB = data.ChainFromB;
        chainSelection = data.ChainSelection;
        queryText = data.Search.Query;
        eventThreshold = data.Search.Threshold;
        eventTrack = timeline.EventTrack = data.Search.Track;
        eventAnalysis = data.Search.Analysis;
        timeline.Events = data.Search.Events;
        timeline.Set(audio, channel, mix, spectrum, true);
        RestoreSpeech(data.Speech);
        timeline.RestoreView(data.View.Offset, data.View.Duration, data.View.AutoScale);
        timeline.SetGain(data.View.DisplayGain ?? 1);
        SetSessionPath(fileName);
        BuildLayout();
        if (timeline.Selected >= 0)
            lines.ScrollIntoView(timeline.Selected);
    }
}
