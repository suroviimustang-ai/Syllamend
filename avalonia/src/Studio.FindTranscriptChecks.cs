using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async Task CheckFindTranscript(Func<string, Task> shot)
    {
        var uncertain = TranscriptHit.FromPhrase(new Phrase(0, 1, "Проверить\nслово",
            Segments: [new Segment(0, 1, "Проверить", NeedsReview: true)]), 0);
        var failed = TranscriptHit.FromPhrase(new Phrase(1, 2, Error: "failed"), 1);
        Checks.Require(uncertain.Matches("РИть СЛО", true) && failed.Matches("", true) && !failed.Matches("failed", false),
            "Cyrillic, multi-line, review and ASR error matching");

        var rows = timeline.Phrases;
        var before = (timeline.Range, timeline.Selected, timeline.Position, Unsaved, channel, past.Count);
        FindTranscript();
        await Task.Delay(100);
        var controls = host.Children[^1].GetVisualDescendants().OfType<Control>().ToArray();
        var field = controls.OfType<TextBox>().Single();
        var list = controls.OfType<ListBox>().Single();
        var review = controls.OfType<CheckBox>().Single();
        var go = controls.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "К реплике");
        void KeyPress(Key key) => field.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key });

        Checks.Require(list.ItemCount == rows.Length, "Search starts with current channel only");
        review.IsChecked = true;
        Checks.Require(list.ItemCount == rows.Count(p => p.Error != null || NeedsReview(p)), "Review filter");
        review.IsChecked = false;
        field.Text = "no results / нет результатов";
        Checks.Require(list.ItemCount == 0 && !go.IsEnabled, "Empty search results");
        field.Text = "  tHe  ";
        var matches = rows.Select(TranscriptHit.FromPhrase).Where(h => h.Matches("the", false)).ToArray();
        Checks.Require(matches.Length >= 2 && list.ItemCount == matches.Length && go.IsEnabled, "Live phrase search");
        KeyPress(Key.Down);
        Checks.Require(list.SelectedIndex == 1, "Search navigation");
        await shot("find-transcript-ru");
        Checks.Require((timeline.Range, timeline.Selected, timeline.Position, Unsaved, channel, past.Count) == before &&
            rows == timeline.Phrases, "Filtering changed session state");
        KeyPress(Key.Enter);
        Checks.Require(!InDialog && timeline.Selected == matches[1].Index &&
            timeline.Range == (matches[1].Phrase.Start, matches[1].Phrase.End), "Jump to matched marker");
    }
}
