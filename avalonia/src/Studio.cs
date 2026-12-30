using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio : Window
{
    internal static int ExitCode { get; set; }
    private string[] ModelNames => ["Whisper Small", "Whisper Base", "Whisper Turbo", "Vosk EN", "Vosk RU", T("Vosk · folder", "Vosk · папка")];
    private static readonly string[] Models = ["small", "base", "large-v3-turbo", "vosk-small-en-us-0.15", "vosk-model-small-ru-0.22", "vosk-custom"];
    private readonly Engine engine = new();
    private readonly Transport transport = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private CancellationTokenSource? job;
    private SessionAudio? audio;
    private string path = "", message = "", textSource = "";
    private bool ru, spectrum, error, demoLoaded;
    private bool match = true;
    private Bus bus;
    private float mix = .9f;
    private int method, model, language;
    private int channel = -1;
    private bool Busy => job != null;
    private string T(string en, string russian) => ru ? russian : en;
    private double From => timeline.Range?.Start ?? 0;
    private double To => timeline.Range?.End ?? audio?.Source.Duration ?? 0;

    public Studio(string[] args)
    {
        bool capture = args is ["--capture" or "--capture-tools" or "--verify-download" or "--verify-session" or "--verify-workflow", _];
        if (!capture)
            LoadPreferences();
        Title = "Syllamend  ·  Avalonia Preview";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Syllamend.Avalonia/Assets/desktop.ico")));
        FontFamily = Inter;
        FontSize = 13;
        Background = CanvasBg;
        Foreground = Ink;
        Width = 1360;
        Height = 810;
        MinWidth = 940;
        MinHeight = 530;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (!capture)
            WindowState = WindowState.Maximized;
        Content = host;
        EnableDrop();
        BuildLayout();
        SizeChanged += (_, _) =>
        {
            bool narrow = Bounds.Width < 1110 || Bounds.Height < 650;
            if (narrow != compact && !building)
            {
                compact = narrow;
                BuildLayout();
            }
        };
        timeline.PhraseClicked += Choose;
        timeline.EventClicked += SelectEvent;
        timeline.Pick += (start, end) => SelectRange(start, end, -1);
        timeline.RenderError += Failure;
        transport.Finished += exception =>
        {
            if (exception != null)
                Failure(exception);
            else
                Seek(To);
            State();
        };
        timer.Tick += (_, _) =>
        {
            if (transport.Playing)
                Seek(transport.Position);
        };
        AddHandler(KeyDownEvent, Shortcut, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            timer.Start();
            if (args is ["--verify-download", var folder])
                await CheckDownload(Path.GetFullPath(folder));
            else if (args is ["--verify-session", var reports])
                await CheckReopenedSession(Path.GetFullPath(reports));
            else if (args is ["--verify-workflow", var output])
                await CheckWorkflow(Path.GetFullPath(output));
            else if (capture)
                await Capture(Path.GetFullPath(args[1]), args[0] == "--capture-tools");
            else
            {
                StartRecovery();
                ShowStartup();
                try
                {
                    if (args is [var input])
                        await OpenInput(input);
                    else
                        await Demo();
                    await timeline.Ready;
                }
                finally { Dismiss(); }
                RecoveryPanel(startup: true);
            }
        };
        Closing += (_, e) =>
        {
            if (closeConfirmed)
                return;
            if (confirming || choosingFile)
            {
                e.Cancel = true;
                return;
            }
            if (Busy)
            {
                e.Cancel = true;
                closing = true;
                job?.Cancel();
                return;
            }
            if (pendingEditor?.Invoke() == true)
            {
                e.Cancel = true;
                if (!editorWarning) WarnAboutEditor();
                return;
            }
            while (InDialog) Dismiss();
            if (Unsaved)
            {
                e.Cancel = true;
                ConfirmClose();
            }
        };
        Closed += (_, _) =>
        {
            while (InDialog) Dismiss();
            timer.Stop();
            recoveryTimer.Stop();
            ReleaseRecovery();
            transport.Dispose();
            timeline.Dispose();
            logo.Dispose();
        };
    }

    private bool closing;

    private string[] Channels() => audio?.Source.Channels switch
    {
        null => [T("Channels", "Каналы")],
        1 => [T("Mono", "Моно")],
        2 => [T("Stereo", "Стерео"), T("L · Left", "L · Левый"), T("R · Right", "R · Правый")],
        int n => [T("All channels", "Все каналы"), .. Enumerable.Range(1, n).Select(i => T($"Channel {i}", $"Канал {i}"))]
    };

    private void SwitchLanguage()
    {
        if (Busy)
            return;
        ru = !ru;
        engine.Language = ru ? "ru" : "en";
        message = "";
        error = false;
        BuildLayout();
        SavePreferences();
    }

    private string Description()
    {
        if (audio == null)
            return "";
        var info = audio.Source;
        string layout = info.Channels switch
        {
            1 => T("mono", "моно"),
            2 => T("stereo", "стерео"),
            _ => $"{info.Channels} ch"
        };
        return $"{info.Rate / 1000d:0.###} {T("kHz", "кГц")}  ·  {layout}  ·  {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}";
    }

    private void State()
    {
        if (building)
            return;
        bool available = audio != null;
        bool processed = audio?.Processed != null;
        bool analyze = available && !Busy && bus != Bus.Difference;
        file.Text = (Unsaved ? "* " : "") + (sessionPath != null ? DocumentName : demoLoaded ?
            T("Demo  ·  Voice in noise", "Пример  ·  Голос в шуме") :
            available ? Path.GetFileName(path) : T("No recording", "Нет записи"));
        ToolTip.SetTip(file, sessionPath == null ? path : sessionPath + "\n" + T("Source · ", "Исходник · ") + path);
        format.Text = Description();
        clock.Text = Timeline.Time(timeline.Position);
        length.Text = "/  " + Timeline.Time(audio?.Source.Duration ?? 0);
        play.IsEnabled = available && !transport.Playing;
        pause.IsEnabled = transport.Playing;
        stop.IsEnabled = loop.IsEnabled = available;
        open.IsEnabled = languageButton.IsEnabled = !Busy;
        saveProject.IsEnabled = export.IsEnabled = available && !Busy;
        channelBox.IsEnabled = !Busy && audio?.Source.Channels > 1;
        original.IsEnabled = available;
        clean.IsEnabled = delta.IsEnabled = processed;
        level.IsEnabled = processed && !Busy;
        UpdateProcessing(available);
        foreach (var (item, enabled) in actions)
            item.IsEnabled = enabled();
        methodBox.IsEnabled = modelBox.IsEnabled = !Busy;
        slider.IsEnabled = !Busy && processed;
        languageBox.IsEnabled = !Busy && model < 3;
        SyncLanguages(languageBox, model, language);
        UpdateTranscription(analyze);
        all.IsEnabled = available;
        copy.IsEnabled = timeline.Phrases.Any(p => !string.IsNullOrWhiteSpace(p.Text));
        cancel.IsVisible = Busy;
        amount.Text = $"{mix * 100:0}%";
        renderLabel.Text = processed ? $"B · {ResultName(audio!)}{ChannelName(audio!.Target)}" : "";
        regionCount.Text = timeline.Phrases.Length == 0 ? "" : $"{timeline.Phrases.Length:00}";
        sourceLabel.Text = textSource;
        Status();
        void Tab(Button key, bool selected, string title, string? icon = null) =>
            Style(key, selected ? Tinted : CanvasBg, selected ? Mint : Muted, title, icon);
        Tab(original, bus == Bus.A, "A   " + T("Original", "Исходник"));
        Tab(clean, bus == Bus.B, "B   " + T("Clean", "Очищено"));
        Tab(delta, bus == Bus.Difference, "Δ   " + T("Removed", "Убрано"));
        Tab(wave, !spectrum, T("Waveform", "Волна"), "wave");
        Tab(fft, spectrum, compact ? T("Spectrum", "Спектр") : T("Spectrogram", "Спектрограмма"), "fft");
        Style(loop, transport.Repeat ? Tinted : Raised, transport.Repeat ? Mint : Ink, "", "loop");
        rangeInfo.Text = timeline.Range is { } range
            ? $"{Timeline.Time(range.Start)}  –  {Timeline.Time(range.End)}    ·    {range.End - range.Start:0.000} s"
            : T("Space   Play / pause    ·    F   Fit", "Пробел   Пуск / пауза    ·    F   Вся дорожка");
    }

    private string ChannelName(int ch) => ch < 0 ? "" : audio?.Source.Channels == 2 ? ch == 0 ? " · L" : " · R" : $" · {ch + 1}";
    private static string ResultName(SessionAudio item) =>
        Filters.All.FirstOrDefault(f => f.Id == item.Method)?.Tag ?? item.Method;

    private void Status()
    {
        var hint = bus == Bus.Difference ? T("Δ is for listening. Select A or B to find and transcribe speech.",
            "Δ — для прослушивания. Для поиска и распознавания речи выберите A или B.") :
            demoLoaded ? T("Demo · Select a phrase, then press Space. Compare A, B and Δ with 1, 2 and 3.",
                "Пример · Выберите реплику и нажмите пробел. Сравните A, B и Δ клавишами 1, 2 и 3.") :
            T("Local processing  ·  Open a recording with Ctrl+O", "Локальная обработка  ·  Откройте запись по Ctrl+O");
        status.Text = string.IsNullOrWhiteSpace(message) ? hint : message;
        ToolTip.SetTip(status, status.Text);
        status.Foreground = error ? Amber : Muted;
        indicator.Background = error || Busy ? Amber : Mint;
    }

    private void Tell(string text, bool failed = false)
    {
        message = text;
        error = failed;
        Status();
    }

    private void Failure(Exception e)
    {
        lastError = e;
        Tell(e.Message, true);
    }

    private Exception? lastError;

    private async Task Job(string title, Func<CancellationToken, Task> run)
    {
        if (Busy)
            return;
        using var source = new CancellationTokenSource();
        job = source;
        Tell(title);
        State();
        try { await run(source.Token); }
        catch (OperationCanceledException) { Tell(T("Cancelled", "Отменено")); }
        catch (ModelNeeded e)
        {
            Failure(e);
            if (!closing) OfferModel(e);
        }
        catch (Exception e) { Failure(e); }
        finally
        {
            job = null;
            State();
            if (closing)
            {
                closing = false;
                Dispatcher.UIThread.Post(Close);
            }
        }
    }

    private async Task Demo()
    {
        string folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "demo"));
        string input = Path.Combine(folder, "Voice in noise.wav");
        if (!File.Exists(Path.Combine(folder, "transcript.json")))
            return;
        await Job(T("Loading demo…", "Открываю пример…"), async token =>
        {
            var sample = await Task.Run(() =>
            {
                var a = Npy.Read(Path.Combine(folder, "source.npy"), 22050);
                var b = Npy.Read(Path.Combine(folder, "deepfilter.npy"), 22050);
                return new SessionAudio(a, a.Replace(-1, b), "deepfilter");
            }, token);
            var phrases = JsonSerializer.Deserialize<Phrase[]>(
                await File.ReadAllTextAsync(Path.Combine(folder, "transcript.json"), token)) ?? [];
            SetAudio(input, sample, true);
            textSource = "B · DF3 90%";
            timeline.Phrases = phrases;
            Refill();
            if (phrases.Length > 1)
                Choose(1);
            SetSessionPath(null);
            Tell("");
        });
    }

    private void Open() => PickInput(false);

    private async void PickInput(bool sessionsOnly)
    {
        if (Busy || choosingFile || confirming)
            return;
        choosingFile = true;
        try
        {
            string[] formats = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.aac", "*.opus", "*.wma", "*.aiff", "*.mp4"];
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = sessionsOnly ? T("Open session", "Открыть сессию") : T("Open audio or session", "Открыть запись или сессию"),
                SuggestedStartLocation = await StartFolder(lastFolder),
                AllowMultiple = false,
                FileTypeFilter = sessionsOnly ? [SessionType] :
                [
                    new FilePickerFileType(T("Audio and sessions", "Аудиофайлы и сессии"))
                    {
                        Patterns = [.. formats, "*" + SessionExtension]
                    },
                    SessionType,
                    new FilePickerFileType(T("Audio", "Аудиофайлы")) { Patterns = formats },
                    FilePickerFileTypes.All
                ]
            });
            choosingFile = false;
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } input)
                await OpenInput(input);
        }
        catch (Exception e) { Failure(e); }
        finally { choosingFile = false; }
    }

    private Task LoadRecording(string input) => Job(T("Decoding…", "Открываю запись…"), async token =>
    {
        var clip = await engine.Load(Path.GetFullPath(input), token);
        SetAudio(Path.GetFullPath(input), new SessionAudio(clip), false);
        Tell(T("Ready · Clean the recording or find speech on A", "Запись открыта · Очистите её или найдите речь на дорожке A"));
        lastFolder = Path.GetDirectoryName(path);
        SavePreferences();
    });

    private void SetAudio(string input, SessionAudio session, bool demo)
    {
        transport.Dispose();
        path = input;
        demoLoaded = demo;
        audio = session;
        ResetProcessing();
        channel = -1;
        textSource = "";
        InvalidateAnalysis(newRecording: true);
        bus = session.Processed == null ? Bus.A : Bus.B;
        timeline.Set(audio, channel, mix, spectrum, true);
        building = true;
        try
        {
            channelBox.ItemsSource = Channels();
            channelBox.SelectedIndex = 0;
        }
        finally { building = false; }
        SetSessionPath(null);
        Refill();
        State();
    }

    private async void RenderClean()
    {
        if (audio == null || Busy || bus == Bus.Difference)
            return;
        await RunSteps([presets[method]], bus == Bus.B, timeline.Range != null, Outcome.Audio);
    }

    private async void Analyze(bool recognize)
    {
        if (audio == null || bus == Bus.Difference || Busy)
            return;
        var input = audio;
        float amount = bus == Bus.A ? 0 : mix;
        await Job(T("Finding speech…", "Ищу речь…"), token =>
            Recognize(input, amount, channel, recognize, null, false, token));
    }

    private async void CopyText()
    {
        try
        {
            if (Clipboard != null)
            {
                await Clipboard.SetTextAsync(TranscriptText());
                Tell(T("Copied timestamped text", "Текст с метками скопирован"));
            }
        }
        catch (Exception e) { Failure(e); }
    }
}
