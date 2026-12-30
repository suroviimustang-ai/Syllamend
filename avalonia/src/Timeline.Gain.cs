using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace SyllamendStudio;

internal sealed partial class Timeline
{
    public const double MinimumGain = .25;
    public const double MaximumGain = 16;
    private static readonly IBrush GainBackground = Brush.Parse("#dd101925");
    private double[] gainBadges = [];
    public double DisplayGain { get; private set; } = 1;

    public void SetGain(double gain)
    {
        double next = double.IsFinite(gain) ? Math.Clamp(gain, MinimumGain, MaximumGain) : 1;
        if (next == DisplayGain)
            return;
        DisplayGain = next;
        Refresh();
    }

    public void AdjustGain(double steps)
    {
        if (Spectrum || !double.IsFinite(steps))
            return;
        SetGain(DisplayGain * Math.Pow(1.2, Math.Clamp(steps, -32, 32)));
    }

    private void DrawGain(DrawingContext ctx)
    {
        if (Spectrum || bitmap == null || view is not { } v || (!AutoScale && DisplayGain == 1))
            return;
        int lanes = v.Lanes;
        double height = H / (2 * lanes);
        if (height < 21 || W < 110 || gainBadges.Length != 2 * lanes)
            return;
        double left = Rail + (lanes == 1 ? 3 : 22);
        var culture = Ru ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.InvariantCulture;
        for (int i = 0; i < gainBadges.Length; i++)
        {
            double gain = gainBadges[i];
            if (!(gain > 0))
                continue;
            string caption = "×" + gain.ToString("G3", culture);
            var label = new FormattedText(caption, culture, FlowDirection.LeftToRight, Mono, 11, Ui.Ink);
            double top = Header + i * height + 2;
            ctx.DrawRectangle(GainBackground, null, new Rect(left, top, label.Width + 8, 15), 3, 3);
            ctx.DrawText(label, new Point(left + 4, top));
        }
    }
}
