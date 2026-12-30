using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace SyllamendStudio;

internal sealed partial class Timeline
{
    private DetectedEvent[] events = [];
    private readonly Dictionary<string, int> eventRows = new(StringComparer.Ordinal);

    public DetectedEvent[] Events
    {
        get => events;
        set
        {
            events = value;
            eventRows.Clear();
            foreach (var item in events)
                eventRows.TryAdd(item.Label, eventRows.Count);
            InvalidateVisual();
        }
    }

    // Keep the same row for a sound across channels, zoom levels and pans.
    // The label, stripe and click target share one rectangle.
    internal Rect EventBounds(DetectedEvent item)
    {
        if (Audio == null || item.End <= offset || item.Start >= offset + duration ||
            Channel >= 0 && item.Channel != Channel + 1 || !eventRows.TryGetValue(item.Label, out int row))
            return default;
        double half = H / 2;
        double band = half / (Channel < 0 ? Audio.Source.Channels : 1);
        double bottom = Header + (EventTrack == Bus.B ? half : 0) + band * (Channel < 0 ? item.Channel : 1);
        double height = Math.Min(19, band * .55 / eventRows.Count);
        double start = Math.Max(Rail, X(item.Start));
        double end = Math.Min(Bounds.Width, X(item.End));
        return new Rect(start, bottom - height * (row + 1), Math.Max(1, end - start), height);
    }

    internal DetectedEvent? EventAt(Point location)
    {
        if (location.X < Rail || location.Y < Header)
            return null;
        for (int i = events.Length - 1; i >= 0; i--)
        {
            var box = EventBounds(events[i]);
            if (box.Width > 0 && box.Contains(location))
                return events[i];
        }
        return null;
    }

    private void DrawEvents(DrawingContext ctx)
    {
        foreach (var item in events)
        {
            var box = EventBounds(item);
            if (box.Width <= 0) continue;
            var ink = new SolidColorBrush(Color.Parse(item.Color));
            double gap = box.Height > 4 ? 1 : 0;
            double stripe = Math.Min(3, box.Height - gap);
            ctx.DrawRectangle(Ui.CanvasBg, null, box);
            using (ctx.PushOpacity(.17))
                ctx.DrawRectangle(ink, null, box);
            ctx.DrawRectangle(ink, null, new Rect(box.X, box.Bottom - stripe - gap, box.Width, stripe));
            if (box.Height < 16 || box.Width < 28) continue;
            var label = new FormattedText(item.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Face, 11, ink);
            using var clip = ctx.PushClip(box);
            ctx.DrawText(label, new Point(box.X + 4, box.Y));
        }
    }
}
