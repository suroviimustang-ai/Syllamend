using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Render the same controls and cached audio used on a normal first launch.
    private async Task Capture(string folder, bool tools)
    {
        Directory.CreateDirectory(folder);
        string report = Path.Combine(folder, tools ? "ui-tools-check.txt" : "ui-check.txt");
        File.WriteAllText(report, "RUNNING");
        try
        {
            Checks.Monitoring();
            Timeline.CheckGain();
            if (!tools)
            {
                ShowStartup();
                await Shot("startup-en");
                Dismiss();
                TestPreferences(folder);
            }
            await Demo();
            Checks.Require(audio?.Processed != null && timeline.Phrases.Length > 0, "Demo missing: " + message);
            async Task Shot(string name)
            {
                await Task.Delay(270);
                await timeline.Ready;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
                using var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                image.Render(this);
                image.Save(Path.Combine(folder, name + ".png"));
            }
            if (tools)
            {
                await CheckTools(Shot);
                File.WriteAllText(report, "PASS");
                return;
            }
            await Shot("wave-en");
            await CheckFilterHelp();
            OpenChain();
            await Shot("chain-empty-en");
            Dismiss();
            SwitchLanguage();
            await Shot("wave-ru");
            await CheckFilterHelp();
            var menu = host.GetVisualDescendants().OfType<Menu>().Single();
            var scale = menu.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>())
                .Single(item => item.ToggleType == MenuItemToggleType.CheckBox);
            foreach (bool enabled in new[] { false, true })
            {
                scale.IsChecked = enabled;
                scale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, scale));
                Checks.Require(timeline.AutoScale == enabled, "Waveform scaling");
                if (!enabled)
                    await Shot("absolute-ru");
            }
            View(true);
            await Shot("spectrum-ru");
            View(false);
            await CheckEditor(Shot);
            Width = 940;
            Height = 580;
            await Shot("compact");
            CheckTranscriptWidth();
            OpenChain();
            await Shot("chain-compact");
            Dismiss();
            var test = Path.Combine(Path.GetDirectoryName(path)!, "Stereo test.wav");
            var silent = new SessionAudio(new Clip(new float[44100 * 4], 44100, 2));
            SetAudio(test, silent, false);
            Checks.Require(transcriptHistory.Count == 0 && chain.Count == 0 && noiseSample == null, "Recording reset");
            Play();
            await Task.Delay(280);
            string device;
            if (transport.Playing)
            {
                Pause();
                Checks.Require(!transport.Playing && timeline.Position > 0, "Pause");
                Play();
                Checks.Require(transport.Playing, "Resume");
                Stop();
                Checks.Require(timeline.Position == 0, "Stop");
                device = "Play, pause, resume and stop passed with silent stereo PCM.";
            }
            else
                device = "Device test unavailable: " + message;
            File.WriteAllText(Path.Combine(folder, "device-check.txt"), device);
            await LoadRecording(test);
            Checks.Require(audio?.Source.Channels == 2 && !error, "Stereo load: " + lastError);
            channelBox.SelectedIndex = 2;
            await Task.Delay(100);
            Checks.Require(channel == 1, $"Channel selector: UI={channelBox.SelectedIndex}, audio={channel}, count={channelBox.ItemCount}, busy={Busy}, building={building}");
            var mono = new PreviewStream(Monitor(), 0, 8, 0);
            var block = new float[24];
            Checks.Require(mono.Read(block, 0, 24) == 16 && block[0] == block[1], "Solo preview");
            mono.Repeat = true;
            Checks.Require(mono.Read(block, 0, 24) == 24, "Repeat preview");
            channelBox.SelectedIndex = 0;
            methodBox.SelectedIndex = 1;
            await Task.Delay(100);
            Checks.Require(channel == -1 && method == 1, $"Combos: channel={channel}, method={method}");
            RenderClean();
            while (Busy)
                await Task.Delay(100);
            Checks.Require(audio?.Processed != null, "Render failed: " + message);
            Analyze(false);
            while (Busy)
                await Task.Delay(100);
            Checks.Require(timeline.Phrases.Length > 0, "VAD failed: " + message);
            SelectRange(0.5, 1.7, -1);
            timeline.ShowSelection();
            Listen(Bus.Difference);
            slider.Value = 65;
            Checks.Require(mix == .65f && bus == Bus.Difference, "A/B control");
            timeline.Zoom(0);
            await Shot("stereo-compact");
            Listen(Bus.A);
            Width = 1280;
            Height = 778;
            await Task.Delay(200);
            modelBox.SelectedIndex = 3;
            Analyze(true);
            while (Busy)
                await Task.Delay(100);
            Checks.Require(!error && timeline.Phrases.Any(p => p.Text.Length > 0), "Transcribe all: " + message);
            Choose(0);
            await Shot("stereo");
            CheckTranscriptFeatures();
            CheckSpeechPersistence();
            EditTranscript();
            await Shot("transcript-ru");
            Dismiss();
            await CheckSessionSave(folder, Shot);
            ClearSelection();
            Checks.Require(timeline.Range == null && timeline.Selected == -1, "Clear selection");
            File.WriteAllText(report, "PASS");
        }
        catch (Exception e)
        {
            File.WriteAllText(report, e.ToString());
            ExitCode = 1;
        }
        finally { closeConfirmed = true; Close(); }
    }

    private static void TestPreferences(string folder)
    {
        string file = Path.Combine(folder, $"prefs-{Guid.NewGuid():N}.json");
        try
        {
            Checks.Require(Preferences.Load(file) == new Preferences(), "First launch");
            var options = new Preferences(true, false, "A local folder");
            options.Save(file);
            Checks.Require(Preferences.Load(file) == options, "Preference round trip");
            File.WriteAllText(file, "{");
            Checks.Require(Preferences.Load(file) == new Preferences(), "Malformed preferences");
        }
        finally { File.Delete(file); }
    }

    private async Task CheckFilterHelp()
    {
        int saved = method;
        for (int i = 0; i < Filters.All.Length; i++)
        {
            var spec = Filters.All[i];
            methodBox.SelectedIndex = i;
            EditFilter();
            await Task.Delay(65);
            var controls = host.Children[^1].GetVisualDescendants().OfType<Control>().ToArray();
            Checks.Require(controls.OfType<TextBlock>().Any(c => c.Text == spec.Name.In(ru) &&
                AutomationProperties.GetHelpText(c) == spec.Tip.In(ru)), $"Filter help {spec.Id}");
            foreach (var param in spec.Controls)
            {
                var linked = controls.Where(c => AutomationProperties.GetName(c) == param.Title.In(ru) &&
                    ToolTip.GetTip(c) is TextBlock tip && tip.Text == param.Tip.In(ru)).ToArray();
                Checks.Require(linked.OfType<Slider>().Any(s => s.Bounds.Width > 0) &&
                    linked.OfType<NumericUpDown>().Any(n => n.Value == (decimal)param.Default) &&
                    linked.OfType<TextBlock>().Any(t => t.Text == param.Title.In(ru)), $"Help {spec.Id}/{param.Key}");
            }
            Dismiss();
        }
        methodBox.SelectedIndex = saved;
    }

    private async Task CheckTools(Func<string, Task> shot)
    {
        async Task Check(string name)
        {
            while (Busy) await Task.Delay(100);
            Checks.Require(!error && InDialog, name + " · " + message);
            await shot(name);
            if (name == "models-ru") CheckModelActions();
            Dismiss();
        }
        void Click(string name)
        {
            var b = host.Children[^1].GetVisualDescendants().OfType<Button>()
                .First(button => AutomationProperties.GetName(button) == name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
        }
        SwitchLanguage();
        var initial = audio;
        ManageModels();
        await Check("models-ru");
        modelBox.SelectedIndex = 5;
        await Job("Check missing custom model", CheckRecognizer);
        Checks.Require(InDialog && error && lastError is ModelNeeded { Id: "vosk-custom" },
            "A missing custom model should offer the model manager");
        await shot("missing-model-ru");
        Click("Открыть модели");
        while (Busy) await Task.Delay(100);
        Checks.Require(InDialog && !error, "Open model manager on demand");
        Dismiss();
        modelBox.SelectedIndex = 0;
        OpenChain();
        ManageModels();
        while (Busy) await Task.Delay(100);
        var useTurbo = host.Children[^1].GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == "model-whisper-large-v3-turbo");
        useTurbo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, useTurbo));
        Dismiss();
        Checks.Require(model == 2 && chainRecognizer?.SelectedIndex == 2 && languageBox.ItemCount == 101,
            "Selected model must also update the open chain");
        Dismiss();
        modelBox.SelectedIndex = 0;
        SpeechOptions();
        await Check("silero-ru");
        Save();
        await Check("export-ru");
        methodBox.SelectedIndex = 1;
        EditFilter();
        await shot("profile-ru");
        Click("Послушать");
        await Check("preview-ru");
        Dismiss();
        Checks.Require(initial == audio, "Preview changed the track");
        SelectRange(2.92, 3.34, -1);
        EditFilter();
        await Task.Delay(150);
        Click("Взять выделение");
        while (Busy) await Task.Delay(100);
        Checks.Require(noiseSample != null && Math.Abs(noiseSample.Audio.Duration - .42) < .001, "Capture noise profile");
        await shot("captured-ru");
        Click("В цепочку");
        Checks.Require(chain.Count == 1 && chain[0].Profile == noiseSample && initial == audio, "Keep profile snapshot");
        Choose(1);
        FindVoice();
        await Check("voice-ru");
        await CheckIntelligibility(shot);
        queryText = "речь, шум";
        eventThreshold = .2;
        EventsDialog();
        await shot("events-ru");
        var query = host.Children[^1].GetVisualDescendants().OfType<TextBox>().Single(b => b.Text == queryText);
        var search = host.Children[^1].GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Найти");
        query.Text = "1,2,3,4,5,6,7";
        await Task.Delay(80);
        Checks.Require(!search.IsEnabled, "Too many descriptions must stay in the editor");
        query.Text = queryText;
        await Task.Delay(80);
        Checks.Require(search.IsEnabled, "Valid descriptions");
        Click("Найти");
        while (Busy) await Task.Delay(100);
        await shot("translate-ru");
        var description = host.Children[^1].GetVisualDescendants().OfType<TextBox>().First();
        var startSearch = host.Children[^1].GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "Использовать описания");
        var valid = description.Text;
        foreach (string invalid in new[] { " ", "шум", new string('x', 241) })
        {
            description.Text = invalid;
            await Task.Delay(80);
            Checks.Require(!startSearch.IsEnabled, "Invalid translated query");
        }
        description.Text = valid;
        await Task.Delay(80);
        Checks.Require(startSearch.IsEnabled, "Valid translated query");
        Click("Использовать описания");
        await Check("hits-ru");
        Checks.Require(eventAnalysis != null && Markers().Contains("score_kind") &&
            timeline.Events.All(e => e.Start >= From - .001 && e.End <= To + .001), "Selection and event metadata");
        Checks.Require(Subtitles(timeline.Phrases).Contains(" --> ") && TranscriptText().Length > 0, "Transcript exports");
        PhraseEditor(false);
        await Check("phrase-ru");
        var markers = Markers();
        timeline.SetAutoScale(false);
        timeline.SetGain(1.5);
        modelBox.SelectedIndex = 2;
        Checks.Require(languageBox.ItemCount == 101, "Turbo language count");
        languageBox.SelectedIndex = Array.IndexOf(Languages, "yue");
        Checks.Require(Languages[language] == "yue", "Cantonese on Turbo");
        modelBox.SelectedIndex = 1;
        Checks.Require(languageBox.ItemCount == 100 && language == 0, "Base language fallback");
        languageBox.SelectedIndex = Array.IndexOf(Languages, "de");
        await RoundTripSession();
        Checks.Require(!timeline.AutoScale && timeline.DisplayGain == 1.5 && Languages[language] == "de" &&
            markers == Markers() && eventAnalysis != null && chain[0].Profile != null &&
            queryText == "речь, шум" && eventThreshold == .2, "Preserve FlexSED search and captured profile");
        await CheckFindTranscript(shot);
        await CheckSoundLanes(shot);
    }

    private async Task CheckEditor(Func<string, Task> shot)
    {
        TControl[] Find<TControl>() where TControl : Control =>
            host.Children[^1].GetVisualDescendants().OfType<TControl>().ToArray();
        void Click(string title)
        {
            var button = Find<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == title);
            Checks.Require(button?.IsEnabled == true, $"Missing or disabled action {title}");
            button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }
        var before = audio;
        var earlier = timeline.Phrases;
        methodBox.SelectedIndex = 3;
        EditFilter();
        await shot("filter-ru");
        var controls = Find<NumericUpDown>();
        Checks.Require(controls.Length == 4 && controls.All(c => ToolTip.GetTip(c) != null), "Notch field help");
        controls[1].Value = 60;
        Click("В цепочку");
        Checks.Require(chain.Count == 1 && chain[0]["hum_frequency"] == 60, "Add from inspector");
        chain.Clear();
        outcome = Outcome.Text;
        OpenChain();
        await Task.Delay(240);
        var recipe = Find<ComboBox>().Single(c => c.ItemsSource is string[] choices && choices[0] == "Бережная очистка речи");
        recipe.SelectedIndex = 1;
        Click("Добавить набор");
        await shot("chain-ru");
        Checks.Require(chain.Count == 3 && chain[0]["hum_frequency"] == 50, "Preset");
        Click("Переместить ниже");
        await Task.Delay(130);
        Click("Переместить выше");
        await Task.Delay(130);
        Click("Дублировать этап");
        await Task.Delay(130);
        Click("Удалить этап");
        await Task.Delay(140);
        Checks.Require(chain.Count == 3 && chain[0].Id == "dsp", "Reorder and remove");
        Find<CheckBox>().Last().IsChecked = false;
        Checks.Require(chain.Active.Length == 2, "Step bypass");
        var recognizer = Find<ComboBox>().Single(c => c.ItemsSource is string[] choices && choices[0] == "Whisper Small");
        recognizer.SelectedIndex = 3;
        Click("Запустить");
        while (Busy)
            await Task.Delay(120);
        Checks.Require(!error && !InDialog && past.FirstOrDefault()?.Audio == before && audio != before && audio?.Method == "FX × 2", "Chain processing · " + message);
        Checks.Require(timeline.Phrases.Any(p => p.Start >= From && p.End <= To && p.Text.Length > 0) &&
            timeline.Phrases[0] == earlier[0], "Speech follow-up · " + message);
        UndoProcessing();
        Checks.Require(audio == before && timeline.Phrases.SequenceEqual(earlier), "Undo entire chain");
        Checks.Require(transcriptHistory.Count is 1 or 2, "Unexpected per-phrase history");
        Choose(1);
        DeletePhrase();
        ShowHistory();
        await shot("history-ru");
        Click("Восстановить");
        Checks.Require(audio == before && timeline.Phrases.SequenceEqual(earlier), "Restore transcript without audio changes");
        Choose(1);
        selectedStep = 0;
        modelBox.SelectedIndex = 0;
    }
}
