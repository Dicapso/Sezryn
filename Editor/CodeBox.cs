using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Sezryn.Editor;

/// <summary>
/// AvalonEdit redaktoru, üstəlik proqramın qalan hissəsinin işlətdiyi TextBox-a uyğun üzvlər
/// (CaretIndex, GetRectFromCharacterIndex, sətir indeksləri 0-dan). Mövqelər Text sətrindəki simvol indeksidir.
/// </summary>
public sealed class CodeBox : TextEditor
{
    public CodeBox()
    {
        TextArea.SelectionChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
        TextArea.Caret.PositionChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Seçim və ya kursor dəyişəndə.</summary>
    public event EventHandler? SelectionChanged;

    public int CaretIndex
    {
        get => CaretOffset;
        set => CaretOffset = Math.Clamp(value, 0, Document.TextLength);
    }

    /// <summary>Fokus redaktorun içindəki TextArea-dadır, TextEditor-un özündə yox.</summary>
    public new bool IsKeyboardFocused => TextArea.IsKeyboardFocused;

    /// <summary>Fokusu TextArea-ya verir; yeni tabda o hələ yüklənməyibsə, yüklənən kimi.</summary>
    public new bool Focus()
    {
        if (TextArea.IsLoaded) return TextArea.Focus();
        RoutedEventHandler? later = null;
        later = (_, _) => { TextArea.Loaded -= later; TextArea.Focus(); };
        TextArea.Loaded += later;
        return false;
    }

    public new void Select(int start, int length)
    {
        start = Math.Clamp(start, 0, Document.TextLength);
        base.Select(start, Math.Clamp(length, 0, Document.TextLength - start));
    }

    public void ClearUndo() => Document.UndoStack.ClearAll();

    public int GetLineIndexFromCharacterIndex(int index) =>
        Document.GetLineByOffset(Math.Clamp(index, 0, Document.TextLength)).LineNumber - 1;

    public int GetCharacterIndexFromLineIndex(int line) =>
        line < 0 || line >= Document.LineCount ? -1 : Document.GetLineByNumber(line + 1).Offset;

    /// <summary>Sətir sonu simvolları daxil (TextBox kimi).</summary>
    public int GetLineLength(int line) =>
        line < 0 || line >= Document.LineCount ? -1 : Document.GetLineByNumber(line + 1).TotalLength;

    /// <summary>TextBox-dakı kimi 0-dan sayılan sətir.</summary>
    public new void ScrollToLine(int line) => base.ScrollToLine(Math.Clamp(line + 1, 1, Document.LineCount));

    public int GetFirstVisibleLineIndex()
    {
        var view = TextArea.TextView;
        view.EnsureVisualLines();
        return view.VisualLinesValid && view.VisualLines.Count > 0 ? view.VisualLines[0].FirstDocumentLine.LineNumber - 1 : -1;
    }

    public int GetLastVisibleLineIndex()
    {
        var view = TextArea.TextView;
        view.EnsureVisualLines();
        return view.VisualLinesValid && view.VisualLines.Count > 0 ? view.VisualLines[^1].LastDocumentLine.LineNumber - 1 : -1;
    }

    /// <summary>
    /// Simvolun sol kənarı və sətrin hündürlüyü, bu elementin koordinatlarında (TextBox.GetRectFromCharacterIndex kimi).
    /// Görünən sahədən kənardadırsa da hesablanır; pəncərə hələ düzülməyibsə Rect.Empty.
    /// </summary>
    public Rect GetRectFromCharacterIndex(int index)
    {
        var view = TextArea.TextView;
        if (!view.IsLoaded || view.ActualHeight < 1) return Rect.Empty;
        index = Math.Clamp(index, 0, Document.TextLength);
        var position = new TextViewPosition(Document.GetLocation(index));
        var top = view.GetVisualPosition(position, VisualYPosition.LineTop) - view.ScrollOffset;
        var bottom = view.GetVisualPosition(position, VisualYPosition.LineBottom) - view.ScrollOffset;
        var transform = view.TransformToAncestor(this);
        var a = transform.Transform(top);
        var b = transform.Transform(bottom);
        return new Rect(a.X, a.Y, 0, Math.Max(1, b.Y - a.Y));
    }

    /// <summary>Kursoru sona aparır, sətrin əvvəlində olduğu kimi.</summary>
    public void Type(string value)
    {
        var start = SelectionStart;
        Document.Replace(start, SelectionLength, value);
        Select(start + value.Length, 0);
        CaretIndex = start + value.Length;
    }
}
