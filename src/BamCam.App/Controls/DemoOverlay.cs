using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BamCam.App.Controls;

/// <summary>
/// What a recorded tutorial shows over the window (see MainWindow.Demo.cs): the mouse pointer, a ring where it clicks,
/// the key pressed, the caption, and a value prompt being typed (the real prompt is a window of its own, which the
/// recording of the main window would not show). Clicks go through it.
/// </summary>
public sealed class DemoOverlay : Control
{
    public DemoOverlay()
    {
        IsHitTestVisible = false;
    }

    /// <summary>The pointer in window coordinates; null hides it.</summary>
    public Point? Pointer { get; set; }

    /// <summary>A click at the pointer: 0 = just pressed .. 1 = the ring has faded; null = none.</summary>
    public double? ClickPhase { get; set; }

    /// <summary>The key (or keys) pressed, shown in the lower right corner; null = none.</summary>
    public string? Key { get; set; }

    /// <summary>The caption at the bottom; null or empty = none.</summary>
    public string? Caption { get; set; }

    /// <summary>A value prompt: its title, its question and the text typed so far; null = none.</summary>
    public (string Title, string Label, string Typed)? Prompt { get; set; }

    /// <summary>A part of the window pointed out (a frame around it, the rest dimmed); null = none.</summary>
    public Rect? Highlight { get; set; }

    /// <summary>A field being edited in place (a property): where it is and the text typed so far; null = none.</summary>
    public (Rect Box, string Typed)? Field { get; set; }

    /// <summary>A text shown as a document (the G-code written): its title and lines; null = none.</summary>
    public (string Title, IReadOnlyList<string> Lines)? Document { get; set; }

    /// <summary>
    /// Open menus, as BamCam's menus look (the real ones open in windows of their own, which a recording does not
    /// show): where each opens (its top left corner), its entries (null = a separator; the text and the keys) and the
    /// entry under the pointer.
    /// </summary>
    public List<(Point At, IReadOnlyList<(string Text, string? Keys)?> Items, int Hot)> Menus { get; } = [];

    public const double MenuRow = 24;
    public const double MenuSeparator = 9;

    /// <summary>The top of an entry of a menu that opens at y = 0.</summary>
    public static double MenuTop(IReadOnlyList<(string Text, string? Keys)?> items, int index) =>
        4 + items.Take(index).Sum(i => i == null ? MenuSeparator : MenuRow);

    private static readonly Typeface Mono = new("Consolas, Menlo, DejaVu Sans Mono, monospace");

    private static readonly Typeface Font = new(FontFamily.Default);
    private static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    private static FormattedText Text(string text, double size, IBrush brush, Typeface? face = null, double maxWidth = 0)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face ?? Font, size, brush);
        if (maxWidth > 0) t.MaxTextWidth = maxWidth;
        return t;
    }

    public override void Render(DrawingContext dc)
    {
        var size = Bounds.Size;

        if (Highlight is { } area)
        {
            // The rest dimmed, the area framed in the colour of the snap markers.
            var dim = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
            dc.FillRectangle(dim, new Rect(0, 0, size.Width, area.Top));
            dc.FillRectangle(dim, new Rect(0, area.Bottom, size.Width, Math.Max(0, size.Height - area.Bottom)));
            dc.FillRectangle(dim, new Rect(0, area.Top, area.Left, area.Height));
            dc.FillRectangle(dim, new Rect(area.Right, area.Top, Math.Max(0, size.Width - area.Right), area.Height));
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(255, 200, 0)), 3), area.Deflate(1.5), 4, 4);
        }

        if (Field is { } edited)
        {
            dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0, 120, 215)), 1.5), edited.Box);
            var typed = Text(edited.Typed, 13, Brushes.Black);
            dc.DrawText(typed, new Point(edited.Box.X + 4, edited.Box.Y + (edited.Box.Height - typed.Height) / 2));
            var x = edited.Box.X + 5 + typed.Width;
            dc.DrawLine(new Pen(Brushes.Black, 1), new Point(x, edited.Box.Y + 4), new Point(x, edited.Box.Bottom - 4));
        }

        if (Document is { } doc)
        {
            // A text window over the drawing: title bar and the first lines.
            var width = Math.Min(620, size.Width - 80);
            var lines = doc.Lines.Take(22).ToList();
            var height = 40 + lines.Count * 18 + 16;
            var box = new Rect((size.Width - width) / 2 + 120, Math.Max(70, (size.Height - height) / 2 - 20), width, height);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, box.Translate(new Vector(4, 5)), 6, 6);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 33, 40)), new Pen(Brushes.Gray, 1), box, 6, 6);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(225, 230, 238)), null, new Rect(box.X, box.Y, box.Width, 30), 6, 6);
            dc.DrawText(Text(doc.Title, 13, Brushes.Black, Bold), new Point(box.X + 12, box.Y + 6));
            for (var i = 0; i < lines.Count; i++)
                dc.DrawText(Text(lines[i], 13, new SolidColorBrush(Color.FromRgb(200, 230, 170)), Mono), new Point(box.X + 14, box.Y + 40 + i * 18));
        }

        foreach (var (at, items, hot) in Menus)
        {
            var texts = items.Select(i => i is { } e ? (Text(e.Text, 13, Brushes.Black), e.Keys is { } k ? Text(k, 13, Brushes.DimGray) : null) : default).ToList();
            var width = Math.Max(180, texts.Max(t => (t.Item1?.Width ?? 0) + (t.Item2 is { } k ? k.Width + 40 : 0)) + 56);
            var height = MenuTop(items, items.Count) + 4;
            var box = new Rect(at, new Size(width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, box.Translate(new Vector(3, 4)), 4, 4);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(249, 249, 249)), new Pen(new SolidColorBrush(Color.FromRgb(200, 200, 200)), 1), box, 4, 4);
            for (var i = 0; i < items.Count; i++)
            {
                var top = at.Y + MenuTop(items, i);
                if (items[i] == null)
                {
                    dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(215, 215, 215)), 1), new Point(at.X + 8, top + MenuSeparator / 2), new Point(box.Right - 8, top + MenuSeparator / 2));
                    continue;
                }
                if (i == hot) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(204, 228, 247)), null, new Rect(at.X + 3, top, width - 6, MenuRow), 3, 3);
                var (text, keys) = texts[i];
                dc.DrawText(text!, new Point(at.X + 32, top + (MenuRow - text!.Height) / 2));
                if (keys != null) dc.DrawText(keys, new Point(box.Right - 16 - keys.Width, top + (MenuRow - keys.Height) / 2));
            }
        }

        if (Prompt is { } prompt)
        {
            // As the value prompt of BamCam looks: title, question, text box with the typed value.
            const double width = 380;
            var label = Text(prompt.Label, 13, Brushes.Black, maxWidth: width - 32);
            var height = 74 + label.Height + 34;
            var box = new Rect((size.Width - width) / 2, (size.Height - height) / 2, width, height);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), null, box.Translate(new Vector(4, 5)), 6, 6);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 245, 245)), new Pen(Brushes.Gray, 1), box, 6, 6);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(225, 230, 238)), null, new Rect(box.X, box.Y, box.Width, 30), 6, 6);
            dc.DrawText(Text(prompt.Title, 13, Brushes.Black, Bold), new Point(box.X + 12, box.Y + 6));
            dc.DrawText(label, new Point(box.X + 16, box.Y + 42));
            var field = new Rect(box.X + 16, box.Y + 50 + label.Height, width - 32, 26);
            dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0, 120, 215)), 1.5), field);
            var typed = Text(prompt.Typed, 14, Brushes.Black);
            dc.DrawText(typed, new Point(field.X + 6, field.Y + 4));
            dc.DrawLine(new Pen(Brushes.Black, 1), new Point(field.X + 7 + typed.Width, field.Y + 5), new Point(field.X + 7 + typed.Width, field.Bottom - 5));
        }

        if (!string.IsNullOrEmpty(Caption))
        {
            var text = Text(Caption, 20, Brushes.White, maxWidth: Math.Min(size.Width - 120, 900));
            var box = new Rect((size.Width - text.Width) / 2 - 16, size.Height - text.Height - 52, text.Width + 32, text.Height + 18);
            // Over a highlighted part at the bottom (the messages) the caption goes to the top, so that it hides nothing.
            if (Highlight is { } shown && shown.Intersects(box)) box = box.WithY(56);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 20, 24, 32)), null, box, 8, 8);
            dc.DrawText(text, new Point(box.X + 16, box.Y + 9));
        }

        if (!string.IsNullOrEmpty(Key))
        {
            var text = Text(Key, 22, Brushes.White, Bold);
            var w = Math.Max(44, text.Width + 24);
            var box = new Rect(size.Width - w - 24, size.Height - 150, w, 44);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, 40, 44, 52)), new Pen(Brushes.White, 1.5), box, 7, 7);
            dc.DrawText(text, new Point(box.X + (w - text.Width) / 2, box.Y + (44 - text.Height) / 2));
        }

        if (Pointer is not { } p) return;
        if (ClickPhase is { } phase)
        {
            var r = 8 + 22 * phase;
            var alpha = (byte)(220 * (1 - phase));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(alpha / 3), 255, 200, 40)), new Pen(new SolidColorBrush(Color.FromArgb(alpha, 255, 190, 0)), 3), p, r, r);
        }
        // An arrow pointer, black with a white edge, tip at the point.
        var arrow = new StreamGeometry();
        using (var ctx = arrow.Open())
        {
            ctx.BeginFigure(p, true);
            ctx.LineTo(p + new Vector(0, 21));
            ctx.LineTo(p + new Vector(5, 16));
            ctx.LineTo(p + new Vector(9, 25));
            ctx.LineTo(p + new Vector(12.5, 23.5));
            ctx.LineTo(p + new Vector(8.5, 14.5));
            ctx.LineTo(p + new Vector(15, 14.5));
            ctx.EndFigure(true);
        }
        dc.DrawGeometry(Brushes.Black, new Pen(Brushes.White, 1.5), arrow);
    }
}
