using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private static string RecognizerId(int index) => index switch
    {
        3 => "vosk-en",
        4 => "vosk-ru",
        _ => "whisper-" + Models[index]
    };

    private static int RecognizerIndex(string id)
    {
        // The last item is the user's own Vosk folder, outside the catalog.
        for (int index = 0; index < Models.Length - 1; index++)
            if (RecognizerId(index) == id)
                return index;
        return -1;
    }

    private string ModelPurpose(string id) => id switch
    {
        "DeepFilterNet3" => T("Speech cleanup", "Очистка речи"),
        "query-ru-en" => T("Russian search queries", "Запросы на русском языке"),
        "flexsed" => T("Sound search", "Поиск звуков"),
        "wespeaker-resnet34" => T("Similar voice search", "Поиск похожего голоса"),
        "squim-objective" => T("Speech intelligibility", "Разборчивость речи"),
        "vosk-en" => T("Transcription · English", "Распознавание · английский"),
        "vosk-ru" => T("Transcription · Russian", "Распознавание · русский"),
        _ when id.StartsWith("whisper-", StringComparison.Ordinal) =>
            T("Multilingual transcription", "Распознавание на разных языках"),
        _ => id
    };

    private static Uri? ModelSource(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "huggingface.co" or "github.com" or "alphacephei.com" or "docs.pytorch.org" ? uri : null;

    private Button ModelSourceButton(OfflineModel entry, Action<string> report)
    {
        var uri = ModelSource(entry.Source);
        var source = Button(T("Source", "Источник"), T("Open model source", "Открыть источник модели") + "\n" + entry.Source,
            async () =>
            {
                if (uri == null) return;
                try
                {
                    if (!await Launcher.LaunchUriAsync(uri))
                        report(T("Could not open the browser. Copy the link instead.",
                            "Не удалось открыть браузер. Скопируйте ссылку."));
                }
                catch (Exception ex) { report(ex.Message); }
            });
        source.IsEnabled = uri != null;
        AutomationProperties.SetAutomationId(source, $"source-{entry.Id}");
        return source;
    }

    private static string? ModelFolder(string? downloads, OfflineModel? model)
    {
        // Launch only local directories from the engine inventory. Never send a
        // session path, a model filename or a network location to the shell.
        static bool Local(string? value) => value is { Length: > 3 } && Path.IsPathFullyQualified(value) &&
            char.IsAsciiLetter(value[0]) && value[1] == ':' && !value.AsSpan(2).Contains(':');

        static bool Within(string folder, string root) =>
            folder.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

        if (!Local(downloads)) return null;
        string root = Path.GetFullPath(downloads!);
        if (root == Path.GetPathRoot(root)) return null;
        if (model == null) return root;
        if (!model.Installed || !Local(model.Path)) return null;
        string target = Path.GetFullPath(model.Path);
        return Within(target, root) || Within(target, Path.Combine(Engine.Root, "models")) ? target : null;
    }

    private Button ModelFolderButton(string? downloads, OfflineModel? entry, Action<string> report)
    {
        string? target = ModelFolder(downloads, entry);
        string title = entry == null ? T("Models folder", "Папка моделей") : "";
        string tip = entry == null ? T("Open the model download folder", "Открыть папку загрузки моделей") :
            T("Open installed files", "Открыть папку установленной модели");
        var folder = Button(title, target == null ? tip : tip + "\n" + target, async () =>
        {
            if (target == null) return;
            try
            {
                var directory = entry == null ? Directory.CreateDirectory(target) : new DirectoryInfo(target);
                if (!directory.Exists || !await Launcher.LaunchDirectoryInfoAsync(directory))
                    report(T("Could not open the folder · ", "Не удалось открыть папку · ") + target);
                else
                    report(target);
            }
            catch (Exception ex) { report(ex.Message); }
        }, "open");
        folder.IsEnabled = target != null;
        AutomationProperties.SetAutomationId(folder, entry == null ? "models-folder" : $"folder-{entry.Id}");
        return folder;
    }
}
