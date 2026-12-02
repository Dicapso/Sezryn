using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>
/// Redaktorun sağındakı kiçildilmiş görünüş: hər sətir 2 piksel, hər token öz rəngində zolaq.
/// Yalnız minimapa sığan sətirlər çəkilir (böyük faylda da ucuzdur). Klik və sürükləmə həmin yerə aparır.
/// </summary>
public sealed class Minimap : FrameworkElement
{
    const double Row = 2, Column = 1, Columns = 120;
    readonly CodeBox _box;
    readonly TokenList _tokens;
    readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly Dictionary<Kind, Brush> _brushes = new();
    static readonly Brush Viewport = Freeze(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)));
    static readonly Brush ViewportHover = Freeze(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)));
    bool _dragging;

    internal Minimap(CodeBox box, TokenList tokens)
    {
        _box = box;
        _tokens = tokens;
        Width = 90;
        Cursor = Cursors.Arrow;
        ClipToBounds = true;
        _later.Tick += (_, _) => { _later.Stop(); InvalidateVisual(); };
        // yazarkən hər hərfdə yox, fasilədə
        box.TextChanged += (_, _) => { _later.Stop(); _later.Start(); };
        box.TextArea.TextView.ScrollOffsetChanged += (_, _) => InvalidateVisual();
        MouseEnter += (_, _) => InvalidateVisual();
        MouseLeave += (_, _) => InvalidateVisual();
    }

    Brush For(Kind kind)
    {
        if (_brushes.TryGetValue(kind, out var brush)) return brush;
        var color = (kind is Kind.Word or Kind.Text ? Theme.Text : Theme.For(kind)) is SolidColorBrush s ? s.Color : Colors.Gray;
        return _brushes[kind] = Freeze(new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B)));
    }

    /// <summary>Minimapın ən üstündəki sətir (0-dan): fayl sığmırsa redaktorla mütənasib sürüşür.</summary>
    internal int FirstLine()
    {
        var lines = _box.Document.LineCount;
        var fits = (int)(ActualHeight / Row);
        if (lines <= fits) return 0;
        var scroll = _box.ExtentHeight - _box.ViewportHeight;
        var ratio = scroll <= 0 ? 0 : Math.Clamp(_box.VerticalOffset / scroll, 0, 1);
        return (int)Math.Round(ratio * (lines - fits));
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Theme.Back, null, new Rect(RenderSize));
        var document = _box.Document;
        if (document.LineCount == 0 || ActualHeight < Row) return;
        var first = FirstLine();
        var count = Math.Min(document.LineCount - first, (int)(ActualHeight / Row) + 1);

        int top = _box.GetFirstVisibleLineIndex(), bottom = _box.GetLastVisibleLineIndex();
        if (top >= 0)
        {
            var y = (top - first) * Row;
            var h = Math.Max(Row * 3, (bottom - top + 1) * Row);
            dc.DrawRectangle(IsMouseOver || _dragging ? ViewportHover : Viewport, null, new Rect(0, y, ActualWidth, h));
        }

        for (var n = 0; n < count; n++)
        {
            var line = document.GetLineByNumber(first + n + 1);
            if (line.Length == 0) continue;
            var y = n * Row;
            var stop = line.Offset + (int)Math.Min(line.Length, Columns);
            for (var i = _tokens.IndexAfter(line.Offset); i < _tokens.Count && _tokens.Start(i) < stop; i++)
            {
                int from = Math.Max(line.Offset, _tokens.Start(i)), to = Math.Min(stop, _tokens.End(i));
                if (to <= from) continue;
                dc.DrawRectangle(For(_tokens.KindAt(i)), null, new Rect((from - line.Offset) * Column, y, (to - from) * Column, Row - 0.5));
            }
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragging = CaptureMouse();
        Jump(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) Jump(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        _dragging = false;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    /// <summary>Minimapdakı y nöqtəsinə uyğun sətri redaktorun ortasına gətirir.</summary>
    internal void Jump(double y)
    {
        var document = _box.Document;
        var line = Math.Clamp(FirstLine() + (int)(y / Row), 0, document.LineCount - 1);
        var visible = Math.Max(1, _box.GetLastVisibleLineIndex() - _box.GetFirstVisibleLineIndex());
        var top = Math.Max(0, line - visible / 2);
        var view = _box.TextArea.TextView;
        _box.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(top + 1));
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
}
