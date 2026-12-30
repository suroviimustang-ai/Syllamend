using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using static SyllamendStudio.Checks;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async Task CheckLibrary(string temporaryFolder, Func<string, Task> shot)
    {
        Require(ru && audio != null && !InDialog && chain.Count == 0, "Fresh demo for My chains");
        string folder = Path.Combine(temporaryFolder, "Chains-" + Guid.NewGuid().ToString("N"));
        testLibrary = folder;
        var initial = audio;
        T[] Controls<T>() where T : Control => host.Children[^1].GetVisualDescendants().OfType<T>().ToArray();
        Button Find(string title) => Controls<Button>().Single(b => AutomationProperties.GetName(b) == title);
        async Task Click(string title)
        {
            var button = Find(title);
            Require(button.IsEnabled, "Library action disabled · " + title);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            await Task.Delay(90);
        }
        async Task Open()
        {
            OpenChain();
            await Task.Delay(120);
            await Click("Мои цепочки");
        }
        try
        {
            var noise = new NoiseSample(initial!.Source, 0, Bus.A);
            chain.Add(new Stage(Filters.Get("spectral"), true, noise).With("strength", 52),
                new Stage(Filters.Get("dsp"), false).With("hum_frequency", 61.5));
            outcome = Outcome.Text;
            vadThreshold = .41;
            vadSilence = 590;
            modelBox.SelectedIndex = 1;
            languageBox.SelectedIndex = 2;
            await Open();
            var name = Controls<TextBox>().Single(t => AutomationProperties.GetName(t) == "Название новой цепочки");
            name.Text = "Речь в помещении";
            await Click("Сохранить текущую");
            var saved = ReadLibrary(folder, out int skipped).Single();
            Require(skipped == 0 && saved.Bytes.Length < 4096 && saved.Preset.AutomaticProfile &&
                saved.Preset.Steps.All(s => s.Profile == null), "Library stores the recipe without audio");
            name.Text = "речь в помещении";
            await Click("Сохранить текущую");
            Require(ReadLibrary(folder, out _).Length == 1, "Duplicate chain name");
            name.Text = "";
            await Click("Переименовать");
            Controls<TextBox>().Single(t => t.Text == "Речь в помещении").Text = "Тихая речь";
            await Click("Сохранить");
            await shot("chain-library-ru");
            Dismiss();
            Dismiss();

            // Reopen from an independent file read and a different editor state.
            chain.Clear();
            chain.Add(new Stage(Filters.Get("rnnoise")));
            outcome = Outcome.Audio;
            vadThreshold = .5;
            vadSilence = 350;
            modelBox.SelectedIndex = 3;
            await Open();
            await Click("Добавить этапы");
            Require(chain.Count == 3 && chain[0].Id == "rnnoise" && chain[1].Profile == null &&
                outcome == Outcome.Audio && model == 3, "Append keeps current analysis choices");
            await Click("Мои цепочки");
            await Click("Загрузить цепочку");
            Require(chain.Count == 2 && chain[0]["strength"] == 52 && !chain[1].Enabled &&
                chain[1]["hum_frequency"] == 61.5 && outcome == Outcome.Text && vadThreshold == .41 &&
                vadSilence == 590 && model == 1 && language == 2 && audio == initial, "Restore library chain");
            Require(Controls<ComboBox>().Any(c => Equals(c.SelectedItem, "Whisper Base")) &&
                Controls<ComboBox>().Any(c => c.SelectedItem is SpeechLanguage { Code: "ru" } && c.ItemCount == 100),
                "Restored chain editor selectors");

            await Click("Мои цепочки");
            await Click("Обновить");
            await Click("Сохранить");
            var updated = ReadPreset(saved.File).Preset;
            Require(updated.Name == "Тихая речь" && !updated.AutomaticProfile, "Rename and update");
            Dismiss();
            Dismiss();
            string corrupt = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(corrupt, JsonSerializer.Serialize(updated with { Threshold = 3 }, SessionJson));
            Require(ReadLibrary(folder, out skipped).Length == 1 && skipped == 1, "Reject invalid preset");
            chain.Add(Enumerable.Repeat(chain[0], ProcessingChain.Limit - chain.Count).ToArray());
            await Open();
            Require(!Find("Добавить этапы").IsEnabled && Find("Загрузить цепочку").IsEnabled,
                "Check chain limit before appending");
            await Click("Удалить");
            await Click("Отмена");
            Require(File.Exists(saved.File), "Cancel library deletion");
            await Click("Удалить");
            await Click("Удалить");
            Require(!File.Exists(saved.File) && File.Exists(corrupt) && chain.Count == ProcessingChain.Limit,
                "Only selected saved chain removed");
        }
        finally
        {
            while (InDialog) Dismiss();
            testLibrary = null;
        }
    }
}
