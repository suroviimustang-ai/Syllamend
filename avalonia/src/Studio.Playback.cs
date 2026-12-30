using Avalonia.Input;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private MonitorMix Monitor() => new(audio!, bus, channel, mix, match);

    private void RefreshAudio()
    {
        timeline.Set(audio, channel, mix, spectrum);
        if (audio != null)
            transport.Update(Monitor());
    }

    private void View(bool spectral)
    {
        spectrum = spectral;
        RefreshAudio();
        State();
    }

    private void Listen(Bus target)
    {
        if (audio == null || target != Bus.A && audio.Processed == null)
            return;
        bus = target;
        RefreshAudio();
        if (!Busy)
            Tell("");
        State();
    }

    private void Refill()
    {
        building = true;
        try
        {
            lines.ItemsSource = timeline.Phrases;
            lines.SelectedIndex = timeline.Selected;
        }
        finally { building = false; }
        timeline.InvalidateVisual();
    }

    private void Seek(double at)
    {
        timeline.SetPosition(at, true);
        clock.Text = Timeline.Time(timeline.Position);
    }

    private void Choose(int index)
    {
        if (index < 0 || index >= timeline.Phrases.Length)
            return;
        var phrase = timeline.Phrases[index];
        SelectRange(phrase.Start, phrase.End, index);
    }

    private void ClearSelection() => SelectRange(0, 0, -1);

    private void SelectRange(double start, double end, int index)
    {
        bool resume = transport.Playing;
        transport.Dispose();
        (double Start, double End)? next = end > start ? (start, end) : null;
        if (timeline.Range != next || timeline.Selected != index)
            MarkEdited();
        timeline.Range = next;
        timeline.Selected = index;
        lines.SelectedIndex = index;
        if (index >= 0)
            lines.ScrollIntoView(index);
        Seek(start);
        if (resume)
            Play();
        State();
    }

    private void Play()
    {
        if (audio == null || transport.Playing)
            return;
        try
        {
            if (timeline.Position >= To || timeline.Position < From)
                Seek(From);
            transport.Play(Monitor(), From, To, timeline.Position);
        }
        catch (Exception e)
        {
            Tell(T("Playback device · ", "Устройство воспроизведения · ") + e.Message, true);
        }
        State();
    }

    private void Pause()
    {
        if (!transport.Playing)
            return;
        Seek(transport.Position);
        transport.Dispose();
        State();
    }

    private void Stop()
    {
        transport.Dispose();
        Seek(From);
        State();
    }

    private void ToggleRepeat()
    {
        transport.Repeat = !transport.Repeat;
        State();
    }

    private void Shortcut(object? sender, KeyEventArgs e)
    {
        if (InDialog)
        {
            if (chainLayer == host.Children[^1] && e.Source is not Avalonia.Controls.TextBox &&
                (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Z or Key.Y ||
                    e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Z))
            {
                ChainHistory(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape && e.Source is not Avalonia.Controls.ComboBox { IsDropDownOpen: true })
            {
                if (Busy) job?.Cancel();
                else Dismiss();
                e.Handled = true;
            }
            return;
        }
        if (channelBox.IsDropDownOpen || methodBox.IsDropDownOpen || modelBox.IsDropDownOpen || languageBox.IsDropDownOpen)
            return;
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.D0 or Key.NumPad0)
        {
            timeline.SetGain(1);
        }
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            if (e.Key == Key.S) _ = SaveSession(true);
            else if (e.Key == Key.O) PickInput(true);
            else if (e.Key == Key.Z) RedoProcessing();
            else return;
        }
        else if (e.KeyModifiers == KeyModifiers.Control)
        {
            if (e.Key == Key.O) Open();
            else if (e.Key == Key.S) _ = SaveSession();
            else if (e.Key == Key.E) Save();
            else if (e.Key == Key.K) OpenChain();
            else if (e.Key == Key.F) FindTranscript();
            else if (e.Key == Key.Q) Close();
            else if (e.Key == Key.Z) UndoProcessing();
            else if (e.Key == Key.Y) RedoProcessing();
            else return;
        }
        else if (e.KeyModifiers == KeyModifiers.None)
        {
            switch (e.Key)
            {
                case Key.Space:
                    if (!transport.Playing) Play(); else Pause();
                    break;
                case Key.Home: Stop(); break;
                case Key.Escape:
                    if (transport.Playing) Stop(); else ClearSelection();
                    break;
                case Key.L: ToggleRepeat(); break;
                case Key.F: timeline.Zoom(0); break;
                case Key.Z: timeline.ShowSelection(); break;
                case Key.D1: Listen(Bus.A); break;
                case Key.D2: Listen(Bus.B); break;
                case Key.D3: Listen(Bus.Difference); break;
                default: return;
            }
        }
        else return;
        e.Handled = true;
    }
}
