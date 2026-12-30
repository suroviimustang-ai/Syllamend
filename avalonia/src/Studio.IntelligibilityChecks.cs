using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async Task CheckIntelligibility(Func<string, Task> shot)
    {
        IEnumerable<TControl> Find<TControl>() where TControl : Control =>
            host.Children[^1].GetVisualDescendants().OfType<TControl>();
        Button ActionNamed(string name) => Find<Button>().First(button => AutomationProperties.GetName(button) == name);
        void Click(string name)
        {
            var button = ActionNamed(name);
            Checks.Require(button.IsEnabled, "Disabled SQUIM action " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }
        bool Has(string part) => Find<TextBlock>().Any(t => t.Text?.Contains(part) == true);

        var recording = audio!;
        int selected = timeline.Selected;
        var monitor = bus;
        AssessSpeech();
        await Task.Delay(150);
        var scope = Find<ComboBox>().Single();
        Checks.Require(scope.SelectedIndex == 1, "SQUIM should default to the selection");
        scope.SelectedIndex = 0;
        Click("Оценить речь");
        while (Busy) await Task.Delay(100);
        Checks.Require(!error && InDialog, "SQUIM · " + message);
        await shot("squim-ru");
        Checks.Require(Has("Разница B − A") && Has("Медиана") && ActionNamed("A").IsVisible &&
            ActionNamed("B").IsVisible, "SQUIM paired report and audition");
        Dismiss();

        // Make the model-independent checks reproducible even if the demo scores change.
        var rate = recording.Source.Rate;
        var range = new Interval(2 * rate, 5 * rate);
        var sample = new Quality([new Excerpt(.25, 1.5, [.7, .8]), new Excerpt(1.5, 3, [.8, null])], [.75, null]);
        ShowIntelligibility(recording, [sample], -1, range, mix);
        await Task.Delay(100);
        Checks.Require(Has(ScoreChange(.7, .8)) && ScoreChange(.7, .8).StartsWith('+') &&
            ScoreChange(.8, .7).StartsWith('−') && ScoreChange(null, .1) == "—" && Has("—"), "SQUIM signed changes");
        Click("Выделить фрагмент на дорожке");
        Checks.Require(!InDialog && channel == -1 && From == 2.25 && To == 3.5, "Mono excerpt and absolute times");
        SelectRange(2, 2.5, -1);
        AssessSpeech();
        await Task.Delay(100);
        Checks.Require(!ActionNamed("Оценить речь").IsEnabled, "Short SQUIM selection");
        Find<ComboBox>().Single().SelectedIndex = 0;
        Checks.Require(ActionNamed("Оценить речь").IsEnabled, "Switch back to full recording");
        Dismiss();
        Choose(selected);
        Listen(monitor);

        var silence = new Clip(new float[16000 * 4], 16000, 2);
        var stereo = new SessionAudio(silence);
        var noSpeech = new Quality([], [null]);
        var full = Interval.Range(silence, null);
        ShowIntelligibility(stereo, [noSpeech, noSpeech], -1, full, 0);
        await shot("squim-empty-ru");
        Checks.Require(Has("Недостаточно речи") && Has("L · Левый") && Has("R · Правый") &&
            !Has("Разница B − A") && !Has("сходств"), "SQUIM empty stereo report without B");
        Dismiss();
        ShowIntelligibility(stereo, [new Quality([new Excerpt(0, 2, [.8])], [.8])], 1, full, 0);
        await Task.Delay(100);
        Checks.Require(Has("R · Правый") && !Has("L · Левый") && ActionNamed("A").IsVisible &&
            !Find<Button>().Any(b => b.IsVisible && AutomationProperties.GetName(b) == "B"), "SQUIM solo right without B");
        Dismiss();
    }
}
