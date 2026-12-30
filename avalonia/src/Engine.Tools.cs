namespace SyllamendStudio;

internal sealed record Download(string Phase, long Downloaded, long Total);

internal sealed partial class Engine
{
    internal string? ModelHome { get; init; }
    public string? CustomVosk { get; set; }
    public OfflineModel[]? Inventory { get; private set; }

    public async Task<Reply> Inspect(CancellationToken token)
    {
        var reply = await Run(new { action = "inventory" }, null, (_, result) => result, token);
        Inventory = reply.Models;
        return reply;
    }

    private string VoskPath(string model)
    {
        if (model == "vosk-custom")
            return CustomVosk ?? throw new InvalidOperationException("Choose a Vosk folder.");
        string id = model == "vosk-small-en-us-0.15" ? "vosk-en" : "vosk-ru";
        return Inventory?.FirstOrDefault(m => m.Id == id)?.Path ?? Path.Combine(Root, "models", model);
    }

    public async Task Install(string? id, string[]? paths, IProgress<Download> progress, CancellationToken token)
    {
        var root = (await Inspect(token)).Directory;
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new IOException(Language == "ru" ? "Неизвестная папка моделей." : "Missing model directory.");
        Inventory = null;
        // Keep staging on the activation volume and remove it even if the worker is cancelled.
        // The core manages resumable downloads separately.
        string stage = Path.Combine(root, ".install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            if (id != null)
                await Run(new { action = "download_model", model = id, staging_root = stage },
                    null, (_, r) => r, token, download: progress);
            else
                await Run(new { action = "install_models", paths, staging_root = stage }, null, (_, r) => r, token);
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning(e.Message);
            }
        }
    }

    public Task<Reply> FindVoice(SessionAudio audio, float mix, int channel, Interval selection, CancellationToken token) =>
        Run(new { action = "voice_search", start = selection.First, end = selection.Last },
            () => audio.Mix(mix).Select(channel), (_, result) => result, token);

    public Task<Reply> Assess(SessionAudio audio, float mix, int channel, Interval range, CancellationToken token) =>
        Run(new { action = "intelligibility" }, () => range.Extract(audio, 0, channel), (_, result) => result, token,
            comparison: audio.Processed == null ? null : () => range.Extract(audio, mix, channel));

    public Task<Reply> Translate(string text, CancellationToken token) =>
        Run(new { action = "translate_queries", text }, null, (_, result) => result, token);

    public Task<Reply> Events(SessionAudio audio, float mix, int channel, string[] queries, string[] modelQueries,
        double threshold, CancellationToken token, Interval? scope = null)
    {
        var range = scope ?? Interval.Range(audio.Source, null);
        double start = (double)range.First / audio.Source.Rate;
        double end = (double)range.Last / audio.Source.Rate;
        return Run(new { action = "events", queries, model_queries = modelQueries, threshold, channel = channel + 1 },
            () => range.Extract(audio, mix, -1), (_, result) => result with
            {
                Events = result.Events.Select(e => e with
                {
                    Start = start + e.Start,
                    End = Math.Min(end, start + e.End)
                }).Where(e => e.End > e.Start).ToArray()
            }, token);
    }
}
