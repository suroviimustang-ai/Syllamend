using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SyllamendStudio;

internal sealed partial class Timeline : Control, IDisposable
{
    private const double Rail = 55, Header = 57;
    private static readonly Typeface Mono = new("Consolas");
    private static readonly Typeface Face = new(new FontFamily("avares://Avalonia.Fonts.Inter/Assets#Inter"));
    private WriteableBitmap? bitmap;
    private CancellationTokenSource? paint;
    private View? view;
    private double? drag;
    private (double Start, double End)? pendingRange;
    private double dragOrigin;
    private double offset, duration;
    private bool panning;
    private double W => Math.Max(1, Bounds.Width - Rail);
    private double H => Math.Max(1, Bounds.Height - Header);
    private double End => Audio?.Source.Duration ?? 0;
    private SessionAudio? Audio { get; set; }
    public bool Spectrum { get; private set; }
    public bool AutoScale { get; private set; } = true;
    public int Channel { get; private set; } = -1;
    public float Mix { get; private set; }
    public bool Ru { get; set; }
    public Phrase[] Phrases { get; set; } = [];
    public event Action<DetectedEvent>? EventClicked;
    public Bus EventTrack { get; set; }
    public int Selected { get; set; } = -1;
    public (double Start, double End)? Range { get; set; }
    public double Position { get; private set; }
    public (double Offset, double Duration) VisibleRange => (offset, duration);
    public Task Ready { get; private set; } = Task.CompletedTask;
    public event Action<double, double>? Pick;
    public event Action<int>? PhraseClicked;
    public event Action<Exception>? RenderError;

    public void SetAutoScale(bool enabled)
    {
        AutoScale = enabled;
        Refresh();
    }

    public void RestoreView(double start, double length, bool autoScale)
    {
        offset = start;
        duration = length;
        AutoScale = autoScale;
        Refresh();
    }

    public void Set(SessionAudio? audio, int channel, float mix, bool spectrum, bool reset = false)
    {
        Audio = audio;
        Channel = channel;
        Mix = mix;
        Spectrum = spectrum;
        if (reset)
        {
            drag = null;
            pendingRange = null;
            view = null;
            Position = 0;
            offset = 0;
            duration = End;
            Range = null;
            Selected = -1;
            Phrases = [];
            bitmap?.Dispose();
            bitmap = null;
            gainBadges = [];
            DisplayGain = 1;
        }
        Refresh();
    }

    public void SetPosition(double seconds, bool follow = false)
    {
        Position = Math.Clamp(seconds, 0, End);
        if (follow && (Position < offset || Position > offset + duration))
        {
            offset = Math.Clamp(Position - duration * .15, 0, Math.Max(0, End - duration));
            Refresh();
        }
        InvalidateVisual();
    }

    public void Zoom(double factor, double? pivot = null)
    {
        if (Audio == null)
            return;
        double at = pivot ?? (Position >= offset && Position <= offset + duration ? Position : offset + duration / 2);
        double part = (at - offset) / duration;
        duration = factor <= 0 ? End : Math.Clamp(duration / factor, Math.Min(.08, End), End);
        offset = Math.Clamp(at - duration * part, 0, End - duration);
        Refresh();
    }

    public void ShowSelection()
    {
        if (Range is not { } r || Audio == null)
            return;
        duration = Math.Clamp((r.End - r.Start) * 1.24, Math.Min(.08, End), End);
        offset = Math.Clamp((r.Start + r.End - duration) / 2, 0, End - duration);
        Refresh();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Refresh();
    }

    private void Refresh()
    {
        InvalidateVisual();
        if (Audio == null || Bounds.Width <= Rail || Bounds.Height <= Header)
            return;
        var next = new View(Audio, Mix, Channel, offset, duration, Math.Clamp((int)W, 2, 6000),
            Math.Clamp((int)(H / 2), 12, 2200), Spectrum, AutoScale, DisplayGain);
        if (next == view)
            return;
        view = next;
        paint?.Cancel();
        paint?.Dispose();
        paint = new CancellationTokenSource();
        Ready = UpdateImage(next, paint.Token);
    }

    private async Task UpdateImage(View next, CancellationToken token)
    {
        try
        {
            await Task.Delay(35, token);
            var displayedGains = new double[2 * next.Lanes];
            var pixels = await Task.Run(() => TrackPainter.Draw(next, token, displayedGains), token);
            token.ThrowIfCancellationRequested();
            var image = TrackPainter.Bitmap(next, pixels);
            bitmap?.Dispose();
            bitmap = image;
            gainBadges = displayedGains;
            InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { RenderError?.Invoke(e); }
    }

    private double X(double time) => Rail + (time - offset) * W / duration;
    private double At(double x) => Math.Clamp(offset + (x - Rail) / W * duration, 0, End);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Audio == null)
            return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            if (!Spectrum) AdjustGain(e.Delta.Y);
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
        {
            offset = Math.Clamp(offset - (e.Delta.X + e.Delta.Y) * duration * .12, 0, End - duration);
            Refresh();
        }
        else
            Zoom(Math.Pow(1.3, e.Delta.Y), At(e.GetPosition(this).X));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (Audio == null || p.Position.X < Rail)
            return;
        double at = At(p.Position.X);
        if (p.Properties.IsRightButtonPressed)
        {
            Zoom(0);
            return;
        }
        if (p.Properties.IsLeftButtonPressed && p.Position.Y is >= 27 and < Header)
        {
            int index = Array.FindIndex(Phrases, r => r.Start <= at && at <= r.End);
            if (index >= 0)
            {
                PhraseClicked?.Invoke(index);
                return;
            }
        }
        panning = p.Properties.IsMiddleButtonPressed;
        drag = panning ? p.Position.X : at;
        dragOrigin = offset;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (drag is not { } from)
            return;
        double x = e.GetPosition(this).X;
        if (panning)
        {
            offset = Math.Clamp(dragOrigin + (from - x) * duration / W, 0, End - duration);
            Refresh();
            return;
        }
        double at = At(x);
        pendingRange = (Math.Min(at, from), Math.Max(at, from));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag is not { } from)
            return;
        double at = At(e.GetPosition(this).X);
        drag = null;
        pendingRange = null;
        e.Pointer.Capture(null);
        if (!panning)
        {
            if (Math.Abs(from - at) * W / duration < 4)
            {
                if (EventAt(e.GetPosition(this)) is { } hit)
                {
                    EventClicked?.Invoke(hit);
                    e.Handled = true;
                    return;
                }
                from = at;
            }
            Pick?.Invoke(Math.Min(from, at), Math.Max(from, at));
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        drag = null;
        pendingRange = null;
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    public static string Time(double t)
    {
        var span = TimeSpan.FromMilliseconds(Math.Round(t * 1000));
        return $"{(int)span.TotalMinutes:00}:{span.Seconds:00}.{span.Milliseconds:000}";
    }

    public override void Render(DrawingContext ctx)
    {
        static IBrush B(string color) => Brush.Parse(color);
        void Box(string c, double x, double y, double w, double h, double r = 0) =>
            ctx.DrawRectangle(B(c), null, new Rect(x, y, w, h), r, r);
        void Label(string text, string color, double size, double x, double y, bool mono = false, bool center = false)
        {
            var fmt = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                mono ? Mono : Face, size, B(color));
            ctx.DrawText(fmt, new Point(center ? x - fmt.Width / 2 : x, y));
        }
        using var clip = ctx.PushClip(new Rect(Bounds.Size));
        Box("#0d151f", 0, 0, Bounds.Width, Bounds.Height);
        Box("#151e29", 0, 0, Bounds.Width, Header);
        Box("#17222e", 0, 0, Rail - 1, Bounds.Height);
        if (Audio == null || duration <= 0)
        {
            Label(Ru ? "Откройте запись, чтобы начать" : "Open a recording to get started",
                "#9fafc3", 17, Bounds.Width / 2, Bounds.Height / 2 - 12, center: true);
            return;
        }
        if (bitmap != null)
            ctx.DrawImage(bitmap, new Rect(Rail, Header, W, H));
        double half = H / 2;
        int lanes = Channel == -1 ? Audio.Source.Channels : 1;
        for (int k = 0; k < 2; k++)
        {
            double mid = Header + (k + .5) * half;
            Box(k == 0 ? "#28394e" : "#194240", 12, mid - 15, 30, 30, 6);
            Label(k == 0 ? "A" : "B", k == 0 ? "#bed3ee" : "#68e8d5", 16, 27, mid - 11, center: true);
            if (k == 1 && Audio.Processed == null)
            {
                Label(Ru ? "Нажмите «Применить», чтобы сравнить дорожки" : "Choose Apply to compare the two tracks",
                    "#899bb1", 14, Rail + W / 2, mid - 10, center: true);
                continue;
            }
            for (int lane = 0; lane < lanes; lane++)
            {
                double top = Header + k * half + lane * half / lanes;
                double band = half / lanes;
                if (lane > 0)
                    Box("#334352", Rail, top, W, 1);
                if (lanes > 1 && band > 20)
                {
                    Box("#dd101925", Rail + 3, top + 2, 16, 15, 3);
                    Label(lanes == 2 ? lane == 0 ? "L" : "R" : $"{lane + 1}", "#e2ecfb", 11, Rail + 8, top + 2, true);
                }
                if (Spectrum && view is { } v && band > 73)
                {
                    foreach (int khz in new[] { 1, 4, 8 })
                    {
                        double y = top + band * (1 - khz * 1000 / v.Ceiling);
                        if (y < top + 9 || y > top + band - 8)
                            continue;
                        Box("#bb101925", Rail + 3, y - 8, 28, 16, 3);
                        Label($"{khz}k", "#cee1f0", 11, Rail + 10, y - 7, true);
                    }
                }
            }
        }
        Box("#303e4e", 0, Header + half, Bounds.Width, 1);
        DrawGain(ctx);
        Box("#303e4e", 0, Header - 1, Bounds.Width, 1);
        Label(Ru ? "РЕЧЬ" : "VAD", "#8fa1b7", 10, 27, 32, center: true);
        using var content = ctx.PushClip(new Rect(Rail, 0, W, Bounds.Height));
        double rough = duration * 88 / W;
        double order = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double step = new[] { 1d, 2, 5, 10 }.First(n => n * order >= rough) * order;
        for (long i = (long)Math.Floor(offset * 4 / step); i * step / 4 <= offset + duration; i++)
        {
            double t = i * step / 4, x = X(t);
            bool major = i % 4 == 0;
            Box(major ? "#617086" : "#364659", x, major ? 16 : 20, 1, major ? 8 : 4);
            if (!major)
                continue;
            Label(step >= 1 ? Time(t).Split('.')[0] : Time(t), "#adbed2", 12, x + 4, 4, true);
            Box("#163f7794", x, Header, 1, H);
        }
        for (int i = 0; i < Phrases.Length; i++)
        {
            var p = Phrases[i];
            if (p.End < offset || p.Start > offset + duration)
                continue;
            double x = X(p.Start), width = Math.Max(1, X(p.End) - x - 2);
            bool active = Selected == i;
            double shadeHeight = Audio.Processed == null ? half : H;
            Box(active ? "#1864e2cf" : "#0c64e2cf", x, Header, width, shadeHeight);
            Box(active ? "#64e2cf" : "#204341", x, 28, width, 23, Math.Min(4, width / 2));
            if (width > 32)
                Label($"{i + 1:00}", active ? "#082525" : "#8cd8cf", 13, x + 8, 31, true);
        }
        if ((pendingRange ?? Range) is { } range)
        {
            double a = X(range.Start), b = X(range.End);
            Box("#1860e1ce", a, Header, b - a, H);
            Box("#8660e1ce", a, Header, 1, H);
            Box("#8660e1ce", b, Header, 1, H);
        }
        DrawEvents(ctx);
        double cursor = Math.Min(X(Position), Bounds.Width - 1);
        if (Position >= offset && Position <= offset + duration)
        {
            Box("#ffc36a", cursor, 0, 1.6, Bounds.Height);
            var triangle = new StreamGeometry();
            using (var path = triangle.Open())
            {
                path.BeginFigure(new Point(cursor - 5, 0), true);
                path.LineTo(new Point(cursor + 6, 0));
                path.LineTo(new Point(cursor + 1, 8));
                path.EndFigure(true);
            }
            ctx.DrawGeometry(B("#ffc36a"), null, triangle);
        }
    }

    public void Dispose()
    {
        paint?.Cancel();
        paint?.Dispose();
        bitmap?.Dispose();
    }
}
