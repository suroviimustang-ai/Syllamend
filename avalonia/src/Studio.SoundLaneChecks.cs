namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async Task CheckSoundLanes(Func<string, Task> shot)
    {
        var recording = audio;
        timeline.SetAutoScale(true);
        timeline.SetGain(1);
        var speech = new DetectedEvent(1, 6, "Speech", 1, .8, "#a98bfa");
        var noise = new DetectedEvent(2, 5, "Noise", 1, .76, "#69baff");
        timeline.Events = [speech, noise];
        eventTrack = timeline.EventTrack = Bus.B;
        Listen(Bus.A);
        timeline.Zoom(0);
        var a = timeline.EventBounds(speech);
        var b = timeline.EventBounds(noise);
        Checks.Require(!a.Intersects(b) && timeline.EventAt(a.Center) == speech && timeline.EventAt(b.Center) == noise,
            "Overlapping sound events need separate click targets");
        SelectEvent(noise);
        Checks.Require(bus == Bus.B && channelBox.SelectedIndex == 0 && From == 2 && To == 5 && timeline.Selected < 0,
            "Mono event selection and correct track");
        timeline.ShowSelection();
        Checks.Require(timeline.EventAt(timeline.EventBounds(noise).Center) == noise && audio == recording,
            "Event selection after zoom");
        await shot("event-lanes-fixture-ru");
    }
}
