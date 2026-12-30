using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    private async void Preview(Stage[] steps, bool useB, bool selection)
    {
        if (audio == null || Busy)
            return;
        Pause();
        var session = audio;
        var source = audio.Source;
        var location = selection ? From : timeline.Position;
        if (location >= source.Duration)
            location = 0;
        var range = Interval.Range(source, (location, Math.Min(location + 10, selection ? To : source.Duration)));
        var edit = new Edit(session, mix, useB, channel, range);
        var label = Note(T("Preparing preview…", "Подготовка фрагмента…"));
        var stopJob = Button(T("Cancel", "Отмена"), T("Stop preview", "Отменить подготовку"), () => job?.Cancel());
        var body = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(label);
        body.Children.Add(stopJob);
        var player = new Transport();
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        Sheet(body, 524, 235, () => { pulse.Stop(); player.Dispose(); });
        await Job(label.Text!, async token =>
        {
            if (steps.Any(step => step.Active && step.Id == "deepfilter"))
                await RequireModel("DeepFilterNet3", token);
            var input = await Task.Run(edit.Input, token);
            var result = await engine.RenderStages(input, channel, steps, token,
                (n, s) => label.Text = $"{n} / {steps.Length}  ·  {s.Filter.Name.In(ru)}");
            if (result.Interrupted != null)
                throw result.Interrupted;
            token.ThrowIfCancellationRequested();
            var sample = new SessionAudio(input, result.Audio);
            Bus listen = Bus.B;
            bool equal = true;
            double at = 0;
            var clockText = Text("", 13, Mint);
            clockText.FontFamily = Mono;
            var equalize = new CheckBox { Content = T("Match levels", "Выровнять громкость"), IsChecked = true };
            Help(equalize, T("Attenuates the louder preview. Does not alter the actual recording.",
                "Приглушает более громкую версию только при прослушивании."));
            Button a = null!, b = null!;
            a = Button(T("A · Before", "A · До"), T("Unprocessed excerpt", "Фрагмент до фильтров"), () => Set(Bus.A));
            b = Button(T("B · After", "B · После"), T("Filtered excerpt", "Фрагмент после фильтров"), () => Set(Bus.B));
            MonitorMix ListenTo() => new(sample, listen, -1, 1, equal);
            void Set(Bus target)
            {
                listen = target;
                player.Update(ListenTo());
                Style(a, target == Bus.A ? Tinted : Raised, target == Bus.A ? Mint : Muted, T("A · Before", "A · До"));
                Style(b, target == Bus.B ? Tinted : Raised, target == Bus.B ? Mint : Muted, T("B · After", "B · После"));
            }
            equalize.IsCheckedChanged += (_, _) =>
            {
                equal = equalize.IsChecked == true;
                player.Update(ListenTo());
            };
            var start = Button("", T("Play", "Слушать"), () =>
            {
                if (player.Playing) return;
                try { player.Play(ListenTo(), 0, input.Duration, at); }
                catch (Exception e) { label.Text = e.Message; }
            }, "play", true);
            var pausePreview = Button("", T("Pause", "Пауза"), () =>
            {
                if (player.Playing) at = player.Position;
                player.Dispose();
            }, "pause");
            var stopPreview = Button("", T("Stop", "Стоп"), () => { player.Dispose(); at = 0; }, "stop");
            player.Finished += e =>
            {
                at = 0;
                if (e != null) label.Text = e.Message;
            };
            pulse.Tick += (_, _) =>
            {
                double pos = player.Playing ? player.Position : at;
                clockText.Text = $"{Timeline.Time(pos)}  /  {Timeline.Time(input.Duration)}";
                start.IsEnabled = !player.Playing;
                pausePreview.IsEnabled = player.Playing;
            };
            label.Text = T("Preview only · Close to return to your settings.", "Только прослушивание · Закройте для возврата к настройкам.");
            body.Children.Clear();
            body.Children.Add(DialogTitle("phones", T("Filter preview", "Прослушивание фильтров")));
            body.Children.Add(Row(7, a, b, equalize));
            body.Children.Add(Row(9, start, pausePreview, stopPreview, clockText));
            body.Children.Add(label);
            Set(Bus.B);
            pulse.Start();
            Tell("");
        });
        if (body.Children.Contains(stopJob))
        {
            label.Text = message;
            body.Children.Remove(stopJob);
            body.Children.Add(Button(T("Back", "Назад"), T("Return to settings", "Вернуться к настройкам"), Dismiss));
        }
    }
}
