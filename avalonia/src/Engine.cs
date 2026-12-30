using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SyllamendStudio;

internal sealed record Segment(double Start, double End, string Text, bool NeedsReview = false,
    string? CandidateText = null, string[]? ReviewReasons = null);
internal sealed record Phrase(double Start, double End, string Text = "", string? Error = null,
    Segment[]? Segments = null, string? Language = null);
internal sealed record DetectedEvent(double Start, double End, string Label, int Channel, double Score, string Color);
internal sealed record VoiceMatch(int Start, int End, int Channel, double Score);
internal sealed record Excerpt(double Start, double End, double?[] Scores);
internal sealed record Quality(Excerpt[] Excerpts, double?[] Medians);
internal sealed record OfflineModel(string Id, string Name, long Bytes, string Source, string Path, bool Installed);
internal sealed record Reply(bool Ok, int Rate, Phrase[]? Regions, string? Error, string? Message)
{
    public OfflineModel[] Models { get; init; } = [];
    public string? Directory { get; init; }
    public Quality[] Channels { get; init; } = [];
    public VoiceMatch[] Matches { get; init; } = [];
    public VoiceMatch[] Alternatives { get; init; } = [];
    public int ReferenceChannel { get; init; }
    public DetectedEvent[] Events { get; init; } = [];
    public string[] ModelQueries { get; init; } = [];
    public string[] Queries { get; init; } = [];
    public JsonElement? Curves { get; init; }
    public double FrameRate { get; init; }
    public string? Model { get; init; }
    public string? ScoreKind { get; init; }
}

internal sealed partial class Engine
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Language { get; set; } = "en";
    internal static readonly string WorkerPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "engine", "Syllamend.Engine.exe"));
    internal static bool Bundled => File.Exists(WorkerPath);

    public static string Root
    {
        get
        {
            if (Bundled)
                return Path.Combine(Path.GetDirectoryName(WorkerPath)!, "_internal");
            var setting = Environment.GetEnvironmentVariable("SYLLAMEND_CORE");
            if (!string.IsNullOrWhiteSpace(setting) && Path.IsPathFullyQualified(setting))
                return Path.GetFullPath(setting);
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                if (dir.Name.Equals("avalonia", StringComparison.OrdinalIgnoreCase) &&
                    dir.Parent is { } root && File.Exists(Path.Combine(root.FullName, "voxloom", "worker.py")))
                    return root.FullName;
            }
            throw new DirectoryNotFoundException("Set SYLLAMEND_CORE to the Syllamend source folder.");
        }
    }

    public Task<Clip> Load(string path, CancellationToken token) =>
        Run(new { action = "load", path }, null,
            (dir, result) => Npy.Read(Path.Combine(dir, "output.npy"), result.Rate), token);

    public async Task<SessionAudio> Clean(Clip source, int channel, string method, CancellationToken token)
    {
        var input = source.Select(channel);
        var result = await RenderStages(input, channel, [new Stage(Filters.Get(method)).With("strength", 100)], token);
        return new SessionAudio(source, source.Replace(channel, result.Audio), method, channel);
    }

    public Task<Phrase[]> Detect(SessionAudio audio, float mix, int channel, CancellationToken token,
        Interval? scope = null, double threshold = .5, int silence = 350)
    {
        var range = scope ?? Interval.Range(audio.Source, null);
        double offset = (double)range.First / audio.Source.Rate;
        double end = (double)range.Last / audio.Source.Rate;
        return Run(new { action = "detect", threshold, silence_ms = silence },
            () => range.Extract(audio, mix, channel),
            (_, result) => (result.Regions ?? []).Select(p =>
                p with { Start = offset + p.Start, End = Math.Min(end, offset + p.End) })
                .Where(p => p.End > p.Start).ToArray(), token);
    }

    public Task<Phrase[]> Transcribe(SessionAudio audio, float mix, int channel, Phrase[] phrases,
        string model, string language, CancellationToken token, IProgress<Phrase>? progress = null)
    {
        var vosk = model.StartsWith("vosk-", StringComparison.Ordinal);
        return Run(new
        {
            action = "transcribe",
            model,
            language,
            backend = vosk ? "vosk" : "whisper",
            model_path = vosk ? VoskPath(model) : null,
            regions = phrases.Select(p => new { p.Start, p.End }).ToArray()
        }, () => audio.Mix(mix).Select(channel), (_, result) => result.Regions ?? [], token, progress);
    }

    public Task Export(SessionAudio audio, float mix, string sourcePath, string path, CancellationToken token, Interval? range = null)
    {
        if (Path.GetFullPath(path).Equals(Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
            throw new IOException(Language == "ru" ? "Выберите другое имя файла." : "Choose a different file name.");
        return Run(new { action = "export", path }, () => range?.Extract(audio, mix, -1) ?? audio.Mix(mix), (_, _) => true, token);
    }

    private Task<T> Run<T>(object options, Func<Clip>? getInput, Func<string, Reply, T> read,
        CancellationToken token, IProgress<Phrase>? progress = null, Func<Clip>? noise = null,
        Func<Clip>? comparison = null, IProgress<Download>? download = null) => Task.Run(async () =>
    {
        var root = Root;
        bool bundled = Bundled;
        var executable = bundled ? WorkerPath : Path.Combine(root, ".venv311", "Scripts", "python.exe");
        if (!bundled && (!File.Exists(executable) || !File.Exists(Path.Combine(root, "main.py"))))
            throw new FileNotFoundException(Language == "ru"
                ? $"Не найдено ядро Syllamend в {root}. Проверьте SYLLAMEND_CORE и .venv311."
                : $"Missing Syllamend engine at {root}. Check SYLLAMEND_CORE and .venv311.");

        var folder = Directory.CreateTempSubdirectory("Syllamend-").FullName;
        try
        {
            var request = JsonSerializer.SerializeToNode(options, Json)!.AsObject();
            request["ui_language"] = Language;
            if (comparison != null)
            {
                var file = Path.Combine(folder, "comparison.npy");
                Npy.Write(file, comparison());
                request["comparison"] = file;
            }
            if (noise != null)
            {
                var file = Path.Combine(folder, "noise.npy");
                Npy.Write(file, noise());
                request["noise"] = file;
            }
            if (getInput != null)
            {
                var data = getInput();
                token.ThrowIfCancellationRequested();
                var file = Path.Combine(folder, "input.npy");
                Npy.Write(file, data);
                request["rate"] = data.Rate;
                request["input"] = file;
            }
            var requestPath = Path.Combine(folder, "request.json");
            await File.WriteAllTextAsync(requestPath, request.ToJsonString(), token);
            var info = new ProcessStartInfo(executable)
            {
                WorkingDirectory = bundled ? Path.GetDirectoryName(executable)! : root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8
            };
            bool inventory = request["action"]?.GetValue<string>() == "inventory";
            if (bundled)
            {
                info.ArgumentList.Add(inventory ? "--inventory" : "--worker");
                if (!info.Environment.ContainsKey("SYLLAMEND_MODEL_HOME"))
                    info.Environment["SYLLAMEND_MODEL_HOME"] = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Syllamend-Avalonia", "models");
            }
            else
            {
                info.ArgumentList.Add("-B");
                info.ArgumentList.Add(inventory ? Path.Combine(AppContext.BaseDirectory, "inspect_models.py")
                    : Path.Combine(root, "main.py"));
                if (!inventory)
                    info.ArgumentList.Add("--worker");
            }
            info.ArgumentList.Add(requestPath);
            foreach (string key in new[] { "OMP_NUM_THREADS", "OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS" })
                info.Environment[key] = "2";
            foreach (string key in new[] { "HF_HUB_OFFLINE", "TRANSFORMERS_OFFLINE", "PYTHONUTF8" })
                info.Environment[key] = "1";
            if (ModelHome != null)
                info.Environment["SYLLAMEND_MODEL_HOME"] = ModelHome;

            token.ThrowIfCancellationRequested();
            using var worker = Process.Start(info) ?? throw new IOException("Worker failed to start.");
            var errors = worker.StandardError.ReadToEndAsync();
            var output = worker.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            try
            {
                var exit = worker.WaitForExitAsync(token);
                if (progress != null || download != null)
                {
                    int completed = 0;
                    while (!exit.IsCompleted)
                    {
                        await Task.WhenAny(exit, Task.Delay(300, token));
                        token.ThrowIfCancellationRequested();
                        if (download != null)
                        {
                            var path = Path.Combine(folder, "download-progress.json");
                            if (File.Exists(path) && await ReadProgress<Download>(path) is { } status)
                                download.Report(status);
                        }
                        if (progress != null)
                        {
                            string path;
                            while (File.Exists(path = Path.Combine(folder, "progress", $"{completed + 1:000000}.json")))
                            {
                                if (await ReadProgress<Phrase>(path) is not { } row)
                                    break;
                                progress.Report(row);
                                completed++;
                            }
                        }
                    }
                }
                await exit;
            }
            finally
            {
                if (!worker.HasExited)
                {
                    try { worker.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                    await worker.WaitForExitAsync();
                }
                await output;
            }
            var stderr = await errors;
            token.ThrowIfCancellationRequested();
            string response = Path.Combine(folder, "result.json");
            if (!File.Exists(response))
                throw new IOException($"Worker ({worker.ExitCode}): {stderr[^Math.Min(360, stderr.Length)..].Trim()}");
            var result = JsonSerializer.Deserialize<Reply>(await File.ReadAllTextAsync(response, token), Json);
            if (result == null || !result.Ok || worker.ExitCode != 0)
                throw new InvalidOperationException(result?.Error ?? "The worker did not return a valid result.");
            return read(folder, result);
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (IOException e) { Trace.TraceWarning(e.Message); }
            catch (UnauthorizedAccessException e) { Trace.TraceWarning(e.Message); }
        }
    }, token);

    private static async Task<T?> ReadProgress<T>(string path) where T : class
    {
        // Allow the worker's next atomic replacement while reading on Windows.
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<T>(stream, Json);
        }
        catch (IOException) { return null; }
    }
}
