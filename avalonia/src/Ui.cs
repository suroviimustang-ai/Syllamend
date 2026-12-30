using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Shape = Avalonia.Controls.Shapes.Path;

namespace SyllamendStudio;

internal static class Ui
{
    public static readonly IBrush CanvasBg = Brush.Parse("#101720");
    public static readonly IBrush PanelBg = Brush.Parse("#171F29");
    public static readonly IBrush HeaderBg = Brush.Parse("#1A232F");
    public static readonly IBrush Raised = Brush.Parse("#253141");
    public static readonly IBrush Edge = Brush.Parse("#303D4E");
    public static readonly IBrush Ink = Brush.Parse("#EDF3FA");
    public static readonly IBrush Muted = Brush.Parse("#A4B4C8");
    public static readonly IBrush Mint = Brush.Parse("#6AE3CF");
    public static readonly IBrush Deep = Brush.Parse("#092723");
    public static readonly IBrush Tinted = Brush.Parse("#20423F");
    public static readonly IBrush Amber = Brush.Parse("#FFC569");
    public static readonly FontFamily Mono = new("Consolas");
    public static readonly FontFamily Inter = new("avares://Avalonia.Fonts.Inter/Assets#Inter");

    public static TextBlock Text(string value, double size = 13, IBrush? ink = null, bool semibold = false) => new()
    {
        Text = value,
        FontSize = size,
        Foreground = ink ?? Ink,
        FontWeight = semibold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static StackPanel Row(double gap, params Control[] controls)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = gap,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var child in controls)
            panel.Children.Add(child);
        return panel;
    }

    public static Grid Columns(string columns, double gap, params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = gap };
        for (int i = 0; i < controls.Length; i++)
        {
            Grid.SetColumn(controls[i], i);
            grid.Children.Add(controls[i]);
        }
        return grid;
    }

    public static Grid Rows(string rows, double gap, params Control[] controls)
    {
        var grid = new Grid { RowDefinitions = new(rows), RowSpacing = gap };
        for (int i = 0; i < controls.Length; i++)
        {
            Grid.SetRow(controls[i], i);
            grid.Children.Add(controls[i]);
        }
        return grid;
    }

    public static Border Box(Control content, IBrush background, Thickness pad, int radius = 0) => new()
    {
        Child = content,
        Background = background,
        Padding = pad,
        CornerRadius = new(radius)
    };

    public static Border Divider() => new()
    {
        Width = 1,
        Height = 25,
        Background = Edge,
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Border Group(params Control[] items)
    {
        var group = Box(Row(2, items), CanvasBg, new(3), 8);
        group.VerticalAlignment = VerticalAlignment.Center;
        return group;
    }

    public static Control Icon(string name, IBrush color, double size = 18)
    {
        string path = name switch
        {
            "open" => "M2 18V5 Q2 4 4 4 H9 L12 7 H20 V10 M2 19 L5 10 H22 L19 20 H2 Z",
            "save" => "M12 3V16 M7 11L12 16L17 11 M3 16V20H21V16",
            "session" => "M4 3H16L21 8V21H3V3Z M8 3V9H16V3 M7 21V14H17V21",
            "wave" => "M2 10V14 M6 6V18 M10 2V22 M14 8V16 M18 5V19 M22 10V14",
            "fft" => "M3 20V12 M7 20V6 M11 20V9 M15 20V3 M19 20V7 M23 20V14",
            "play" => "M6 3L21 12L6 21Z",
            "pause" => "M5 4H9V20H5Z M15 4H19V20H15Z",
            "stop" => "M5 5H19V19H5Z",
            "loop" => "M3 12V9Q3 6 6 6H20 M16 2L20 6L16 10 M21 12V15Q21 18 18 18H4 M8 14L4 18L8 22",
            "fit" => "M3 4V20 M21 4V20 M6 12H18 M9 9L6 12L9 15 M15 9L18 12L15 15",
            "minus" => "M5 12H19",
            "plus" => "M5 12H19 M12 5V19",
            "clean" => "M2 6H7 M11 6H22 M2 12H15 M19 12H22 M2 18H5 M9 18H22 M8 4H10V8H8Z M16 10H18V14H16Z M6 16H8V20H6Z",
            "text" => "M3 4H21V20H3Z M7 10H12 M15 10H17 M7 15H9 M12 15H17",
            "scan" => "M3 8V4H7 M17 4H21V8 M21 16V20H17 M7 20H3V16 M7 11V13 M10 8V16 M14 6V18 M17 10V14",
            "spark" => "M10 3L12.5 10L20 13L12.5 15.5L10 22L7.5 15.5L1 13L7.5 10Z M19 2V8 M16 5H22",
            "copy" => "M9 4V2H21V16H18 M3 7H15V21H3Z",
            "close" => "M5 5L19 19 M19 5L5 19",
            "chain" => "M2 5H10V11H2Z M14 13H22V19H14Z M10 8H18V13 M6 11V16H14",
            "undo" => "M9 4L3 10L9 16 M3 10H14Q21 10 21 17V20",
            "redo" => "M15 4L21 10L15 16 M21 10H10Q3 10 3 17V20",
            "up" => "M5 14L12 7L19 14",
            "down" => "M5 9L12 16L19 9",
            "remove" => "M3 6H21 M5 6L6 21H18L19 6 M9 6V3H15V6 M10 10V17 M14 10V17",
            "phones" => "M3 17V12A9 9 0 0 1 21 12V17 M3 13H8V20H5Q3 20 3 18Z M21 13H16V20H19Q21 20 21 18Z",
            "more" => "M4 11H6V13H4Z M11 11H13V13H11Z M18 11H20V13H18Z",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var shape = new Shape
        {
            Data = StreamGeometry.Parse(path),
            Stroke = color,
            StrokeThickness = 1.85,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = name is "play" or "pause" or "stop" ? color : null
        };
        var canvas = new Canvas { Height = 24, Width = 24 };
        canvas.Children.Add(shape);
        return new Viewbox { Child = canvas, Height = size, Width = size, VerticalAlignment = VerticalAlignment.Center };
    }

    public static Button Button(string label, string tip, Action click, string? icon = null, bool primary = false)
    {
        var b = new Button
        {
            Height = 34,
            MinHeight = 0,
            MinWidth = 0,
            Padding = new(12, 0),
            CornerRadius = new(6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new(0),
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Cursor = new(Avalonia.Input.StandardCursorType.Hand)
        };
        if (label.Length == 0)
        {
            b.Width = 35;
            b.Padding = new(0);
        }
        Style(b, primary ? Mint : Raised, primary ? Deep : Ink, label, icon);
        b.Click += (_, _) => click();
        Help(b, tip);
        AutomationProperties.SetName(b, label.Length > 0 ? label : tip);
        return b;
    }

    public static void Style(Button button, IBrush bg, IBrush color, string label, string? icon = null)
    {
        button.Background = bg;
        button.Foreground = color;
        button.Content = icon == null ? label : label.Length == 0 ? Icon(icon, color) :
            Row(7, Icon(icon, color, 17), Text(label, 13, color, true));
    }

    public static ComboBox Combo(string[] items, int selected, string tip, double width = double.NaN)
    {
        var combo = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = selected,
            FontSize = 13,
            Height = 34,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Width = width,
            Padding = new(10, 5, 5, 5),
            CornerRadius = new(6),
            Background = CanvasBg,
            BorderBrush = Edge,
            Foreground = Ink
        };
        Help(combo, tip);
        AutomationProperties.SetName(combo, tip);
        return combo;
    }

    public static void Help(Control control, string tip)
    {
        var body = Text(tip, 13);
        body.MaxWidth = 335;
        body.TextWrapping = TextWrapping.Wrap;
        body.TextTrimming = TextTrimming.None;
        ToolTip.SetTip(control, body);
        ToolTip.SetShowDelay(control, 380);
        AutomationProperties.SetHelpText(control, tip);
    }

    public static TextBlock Note(string text, IBrush? ink = null)
    {
        var label = Text(text, 13, ink ?? Muted);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        return label;
    }
}
