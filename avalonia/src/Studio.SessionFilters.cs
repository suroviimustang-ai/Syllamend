using System.Text.Json.Serialization;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Stable IDs keep projects independent of the UI language and filter picker order.
    private sealed record SavedNoise([property: JsonRequired] int ClipIndex,
        [property: JsonRequired] int FirstFrame, [property: JsonRequired] Bus Source);

    private sealed record SavedStage(string Id, [property: JsonRequired] bool Enabled,
        Dictionary<string, double> Values, SavedNoise? Profile = null);

    private sealed record SavedFilters(string Method, SavedStage[] Presets, SavedStage[] Steps,
        [property: JsonRequired] int SelectedStep, [property: JsonRequired] Outcome Outcome,
        double VadThreshold, int VadSilence, SavedNoise? Noise = null);

    private SavedFilters CaptureFilters(Func<Clip, int> register)
    {
        var profiles = new Dictionary<Clip, int>(ReferenceEqualityComparer.Instance);
        SavedNoise? SaveNoise(NoiseSample? sample)
        {
            if (sample == null)
                return null;
            if (!profiles.TryGetValue(sample.Audio, out int index))
                profiles.Add(sample.Audio, index = register(sample.Audio));
            int first = checked((int)Math.Round(sample.Start * sample.Audio.Rate));
            return new(index, first, sample.Source);
        }

        SavedStage SaveStage(Stage stage) => EncodeStage(stage, SaveNoise(stage.Profile));

        // chain.Active excludes both bypassed stages and stages with zero strength.
        return new(Filters.All[method].Id, presets.Select(SaveStage).ToArray(),
            Enumerable.Range(0, chain.Count).Select(i => SaveStage(chain[i])).ToArray(),
            selectedStep, outcome, vadThreshold, vadSilence, SaveNoise(noiseSample));
    }

    private static void ValidateFilters(SavedFilters state, Clip source, Clip[] clips) =>
        _ = DecodeFilters(state, source, clips);

    private sealed record DecodedFilters(int Method, Stage[] Presets, Stage[] Steps, NoiseSample? Noise);

    private static SavedStage EncodeStage(Stage stage, SavedNoise? profile) =>
        new(stage.Id, stage.Enabled, stage.Filter.Controls.ToDictionary(p => p.Key, p => stage[p.Key]), profile);

    private static int ResolveFilter(string? id)
    {
        int index = Array.FindIndex(Filters.All, f => f.Id == id);
        if (index < 0)
            throw new InvalidDataException("This project references an unknown or obsolete filter.");
        return index;
    }

    private static void ValidateParameter(Parameter control, double value)
    {
        if (!double.IsFinite(value) || value < control.Min || value > control.Max ||
            (control.Increment == 1 && value != Math.Round(value)))
            throw new InvalidDataException($"Invalid project value for {control.Key}.");
    }

    private static Stage DecodeStage(SavedStage saved, NoiseSample? profile)
    {
        if (saved?.Values == null || saved.Profile != null && (profile == null || saved.Id != "spectral"))
            throw new InvalidDataException("Invalid filter settings or noise profile.");
        var filter = Filters.All[ResolveFilter(saved.Id)];
        if (saved.Values.Count != filter.Controls.Count())
            throw new InvalidDataException($"Unexpected parameter count for {filter.Id}.");
        var stage = new Stage(filter, saved.Enabled, profile);
        foreach (var control in filter.Controls)
        {
            if (!saved.Values.TryGetValue(control.Key, out double value))
                throw new InvalidDataException($"Missing project value for {control.Key}.");
            ValidateParameter(control, value);
            stage = stage.With(control.Key, value);
        }
        return stage;
    }

    private static DecodedFilters DecodeFilters(SavedFilters state, Clip source, Clip[] clips)
    {
        if (state?.Presets == null || state.Presets.Length != Filters.All.Length || state.Steps == null ||
            state.Steps.Length > ProcessingChain.Limit || state.SelectedStep < 0 ||
            state.SelectedStep >= Math.Max(1, state.Steps.Length) || !Enum.IsDefined(state.Outcome))
            throw new InvalidDataException("Invalid filter chain or selected step.");
        if (source == null || source.Rate <= 0 || source.Channels <= 0 || source.Samples == null || clips == null)
            throw new InvalidDataException("Invalid audio for the filter chain.");

        NoiseSample? ReadNoise(SavedNoise? saved)
        {
            if (saved == null)
                return null;
            if (saved.ClipIndex < 0 || saved.ClipIndex >= clips.Length || saved.Source is not (Bus.A or Bus.B))
                throw new InvalidDataException("Invalid noise profile reference.");

            // PCM has already been validated by the project reader. A profile contains
            // every input channel so the same stage can later be used on L, R or stereo.
            var clip = clips[saved.ClipIndex];
            if (clip?.Samples == null || clip.Rate != source.Rate || clip.Channels != source.Channels ||
                clip.Samples.Length % clip.Channels != 0 || clip.Frames < source.Rate * .1 ||
                saved.FirstFrame < 0 || saved.FirstFrame > source.Frames - clip.Frames)
                throw new InvalidDataException("Noise profile does not match the recording.");
            return new(clip, (double)saved.FirstFrame / source.Rate, saved.Source);
        }

        Stage ReadStage(SavedStage saved) => DecodeStage(saved, ReadNoise(saved?.Profile));

        ValidateParameter(Filters.Threshold, state.VadThreshold);
        ValidateParameter(Filters.Silence, state.VadSilence);
        var settings = new Stage[Filters.All.Length];
        foreach (var preset in state.Presets)
        {
            var stage = ReadStage(preset);
            int index = ResolveFilter(stage.Id);
            if (settings[index] != null)
                throw new InvalidDataException("Duplicate filter preset.");
            settings[index] = stage;
        }
        return new(ResolveFilter(state.Method), settings, state.Steps.Select(ReadStage).ToArray(), ReadNoise(state.Noise));
    }

    private void RestoreFilters(SavedFilters state, Clip[] clips)
    {
        var restored = DecodeFilters(state, audio!.Source, clips);
        restored.Presets.CopyTo(presets, 0);
        chain.Clear();
        chain.Add(restored.Steps);
        method = restored.Method;
        selectedStep = state.SelectedStep;
        outcome = state.Outcome;
        vadThreshold = state.VadThreshold;
        vadSilence = state.VadSilence;
        noiseSample = restored.Noise;
    }
}
