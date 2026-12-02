using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Sezryn.Editor;

/// <summary>
/// Çoxlu kursor: Ctrl+Alt+klik, Ctrl+Alt+↑/↓ əlavə kursor, Ctrl+D seçilmiş sözün növbəti təkrarını əlavə edir.
/// Yazı, Backspace, Delete, Enter, Tab və oxlar hamısına tətbiq olunur (bir Ctrl+Z ilə geri alınır), Esc sıfırlayır.
/// Əsas kursor AvalonEdit-in özününküdür; əlavələr sənəd dəyişəndə özü sürüşən lövbərlərdir.
/// </summary>
public sealed class MultiCaret
{
    readonly CodeBox _box;
    readonly List<(TextAnchor Start, TextAnchor End)> _extra = new();
    bool _editing;

    public MultiCaret(CodeBox box)
    {
        _box = box;
        var view = box.TextArea.TextView;
        view.BackgroundRenderers.Add(new Painter(KnownLayer.Selection, DrawSelections));
        view.BackgroundRenderers.Add(new Painter(KnownLayer.Caret, DrawCarets));
        // CodeEditor-un öz idarəçilərindən əvvəl: çoxlu kursor aktivdirsə düymə burada qalır
        box.PreviewKeyDown += OnKey;
        box.PreviewTextInput += OnText;
        box.PreviewMouseLeftButtonDown += OnMouse;
        // başqa yolla (yapışdırma, əvəzləmə, geri alma) dəyişiklik olanda kursorlar mənasını itirir
        box.Document.Changed += (_, _) => { if (!_editing) Clear(); };
    }

    public bool Active => _extra.Count > 0;
    public int Count => _extra.Count + 1;
    public event Action? Changed;

    /// <summary>Bütün kursorlar (əsas daxil), başlanğıca görə sıralı.</summary>
    public IReadOnlyList<(int Start, int Length)> Selections =>
        All().Select(s => (s.Start, s.Length)).ToList();

    public void Clear()
    {
        if (_extra.Count == 0) return;
        _extra.Clear();
        Redraw();
    }

    public void Add(int start, int length = 0)
    {
        var document = _box.Document;
        start = Math.Clamp(start, 0, document.TextLength);
        var end = Math.Clamp(start + length, start, document.TextLength);
        if (All().Any(s => s.Start == start && s.Start + s.Length == end)) return;
        var a = document.CreateAnchor(start);
        var b = document.CreateAnchor(end);
        a.SurviveDeletion = b.SurviveDeletion = true;
        a.MovementType = AnchorMovementType.BeforeInsertion;
        b.MovementType = AnchorMovementType.AfterInsertion;
        _extra.Add((a, b));
        Redraw();
    }

    List<(int Start, int Length, bool Primary)> All()
    {
        var list = new List<(int Start, int Length, bool Primary)> { (_box.SelectionStart, _box.SelectionLength, true) };
        foreach (var (a, b) in _extra)
            if (!a.IsDeleted && !b.IsDeleted) list.Add((a.Offset, Math.Max(0, b.Offset - a.Offset), false));
        list.Sort((x, y) => x.Start.CompareTo(y.Start));
        return list;
    }

    /// <summary>Hər seçimi əvəzləyir: (başlanğıc, uzunluq) → (silinəcək aralıq, yazılacaq mətn).</summary>
    void Edit(Func<int, int, (int Start, int Length, string Text)?> change)
    {
        var all = All();
        var document = _box.Document;
        var edits = new List<(int Start, int Length, string Text, bool Primary)>();
        var last = -1;
        foreach (var s in all)
        {
            if (change(s.Start, s.Length) is not { } e) { edits.Add((s.Start + s.Length, 0, "", s.Primary)); continue; }
            e.Start = Math.Clamp(e.Start, 0, document.TextLength);
            e.Length = Math.Clamp(e.Length, 0, document.TextLength - e.Start);
            // üst-üstə düşən aralıq (iki kursor eyni simvolu silir) bir dəfə
            if (e.Start < last) { var cut = last - e.Start; e.Start = last; e.Length = Math.Max(0, e.Length - cut); }
            last = e.Start + e.Length;
            edits.Add((e.Start, e.Length, e.Text, s.Primary));
        }
        _editing = true;
        document.BeginUpdate();
        try
        {
            for (var i = edits.Count - 1; i >= 0; i--)
                if (edits[i].Length > 0 || edits[i].Text.Length > 0) document.Replace(edits[i].Start, edits[i].Length, edits[i].Text);
        }
        finally
        {
            document.EndUpdate();
            _editing = false;
        }
        // yeni kursor yerləri: əvvəlki dəyişikliklərin sürüşməsi
        var shift = 0;
        var carets = new List<(int At, bool Primary)>();
        foreach (var e in edits)
        {
            carets.Add((e.Start + shift + e.Text.Length, e.Primary));
            shift += e.Text.Length - e.Length;
        }
        Place(carets);
    }

    void Place(List<(int At, bool Primary)> carets)
    {
        _extra.Clear();
        var seen = new HashSet<int>();
        foreach (var (at, primary) in carets.OrderByDescending(c => c.Primary))
        {
            if (!seen.Add(at)) continue;
            if (primary)
            {
                _box.Select(at, 0);
                _box.CaretIndex = at;
            }
            else
            {
                var a = _box.Document.CreateAnchor(Math.Clamp(at, 0, _box.Document.TextLength));
                a.SurviveDeletion = true;
                a.MovementType = AnchorMovementType.AfterInsertion;
                var b = _box.Document.CreateAnchor(a.Offset);
                b.SurviveDeletion = true;
                b.MovementType = AnchorMovementType.AfterInsertion;
                _extra.Add((a, b));
            }
        }
        Redraw();
    }

    void Move(Func<int, int, int> target)
    {
        Place(All().Select(s => (target(s.Start, s.Length), s.Primary)).ToList());
    }

    int Step(int at, int direction)
    {
        var document = _box.Document;
        if (direction < 0)
        {
            if (at <= 0) return 0;
            return at >= 2 && document.GetCharAt(at - 1) == '\n' && document.GetCharAt(at - 2) == '\r' ? at - 2 : at - 1;
        }
        if (at >= document.TextLength) return at;
        return at + 1 < document.TextLength && document.GetCharAt(at) == '\r' && document.GetCharAt(at + 1) == '\n' ? at + 2 : at + 1;
    }

    int Vertical(int at, int lines)
    {
        var document = _box.Document;
        var line = document.GetLineByOffset(at);
        var number = line.LineNumber + lines;
        if (number < 1 || number > document.LineCount) return at;
        var target = document.GetLineByNumber(number);
        return target.Offset + Math.Min(at - line.Offset, target.Length);
    }

    string Newline()
    {
        var document = _box.Document;
        var first = document.LineCount > 1 ? document.GetLineByNumber(1) : null;
        return first?.DelimiterLength == 1 ? "\n" : "\r\n";
    }

    void OnMouse(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            if (_box.GetPositionFromPoint(e.GetPosition(_box)) is { } position)
            {
                Add(_box.Document.GetOffset(position.Location));
                e.Handled = true;
            }
            return;
        }
        Clear();
    }

    void OnText(object sender, TextCompositionEventArgs e)
    {
        if (!Active || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
        Edit((start, length) => (start, length, e.Text));
        e.Handled = true;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && key is Key.Up or Key.Down)
        {
            var edge = key == Key.Up ? All()[0].Start : All()[^1].Start;
            var at = Vertical(edge, key == Key.Up ? -1 : 1);
            if (at != edge) Add(at);
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && key == Key.D)
        {
            NextOccurrence();
            e.Handled = true;
            return;
        }
        if (!Active) return;

        var handled = true;
        switch (key)
        {
            case Key.Escape when mods == ModifierKeys.None: Clear(); break;
            case Key.Back when mods == ModifierKeys.None:
                Edit((start, length) => length > 0 ? (start, length, "") : (Step(start, -1), start - Step(start, -1), ""));
                break;
            case Key.Delete when mods == ModifierKeys.None:
                Edit((start, length) => length > 0 ? (start, length, "") : (start, Step(start, 1) - start, ""));
                break;
            case Key.Enter when mods == ModifierKeys.None:
                var newline = Newline();
                Edit((start, length) => (start, length, newline));
                break;
            case Key.Tab when mods == ModifierKeys.None:
                var indent = new string(' ', _box.Options.IndentationSize);
                Edit((start, length) => (start, length, indent));
                break;
            case Key.Left when mods == ModifierKeys.None: Move((start, length) => length > 0 ? start : Step(start, -1)); break;
            case Key.Right when mods == ModifierKeys.None: Move((start, length) => length > 0 ? start + length : Step(start, 1)); break;
            case Key.Up when mods == ModifierKeys.None: Move((start, _) => Vertical(start, -1)); break;
            case Key.Down when mods == ModifierKeys.None: Move((start, _) => Vertical(start, 1)); break;
            case Key.Home when mods == ModifierKeys.None: Move((start, _) => _box.Document.GetLineByOffset(start).Offset); break;
            case Key.End when mods == ModifierKeys.None: Move((start, length) => _box.Document.GetLineByOffset(start + length).EndOffset); break;
            // modifikator düymələri özləri heç nə etmir
            case Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.System: handled = false; break;
            // qalanları (Ctrl+Z, Ctrl+C, PageUp...) adi redaktora: əlavə kursorlar sıfırlanır
            default: Clear(); handled = false; break;
        }
        e.Handled = handled;
    }

    /// <summary>Ctrl+D: seçim yoxdursa kursorun sözünü seçir, varsa onun növbəti təkrarını əlavə edir.</summary>
    void NextOccurrence()
    {
        var document = _box.Document;
        if (_box.SelectionLength == 0 && !Active)
        {
            int at = _box.CaretIndex, start = at, end = at;
            while (start > 0 && Word(document.GetCharAt(start - 1))) start--;
            while (end < document.TextLength && Word(document.GetCharAt(end))) end++;
            if (end > start) _box.Select(start, end - start);
            return;
        }
        var all = All();
        var primary = all.First(s => s.Primary);
        if (primary.Length == 0) return;
        var needle = document.GetText(primary.Start, primary.Length);
        var text = _box.Text;
        var from = all[^1].Start + all[^1].Length;
        var found = text.IndexOf(needle, from, StringComparison.Ordinal);
        if (found < 0) found = text.IndexOf(needle, 0, StringComparison.Ordinal);
        if (found < 0 || all.Any(s => s.Start == found)) return;
        Add(found, needle.Length);
        var location = document.GetLocation(found);
        _box.ScrollTo(location.Line, location.Column);
    }

    static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';

    void Redraw()
    {
        var view = _box.TextArea.TextView;
        view.InvalidateLayer(KnownLayer.Selection);
        view.InvalidateLayer(KnownLayer.Caret);
        Changed?.Invoke();
    }

    void DrawSelections(TextView view, DrawingContext dc)
    {
        foreach (var (a, b) in _extra)
            if (!a.IsDeleted && !b.IsDeleted && b.Offset > a.Offset)
                foreach (var r in MarkRenderer.Rects(view, a.Offset, b.Offset - a.Offset))
                    dc.DrawRectangle(Theme.Selection, null, r);
    }

    void DrawCarets(TextView view, DrawingContext dc)
    {
        if (_extra.Count == 0 || !view.VisualLinesValid) return;
        foreach (var (_, b) in _extra)
        {
            if (b.IsDeleted) continue;
            var position = new TextViewPosition(_box.Document.GetLocation(Math.Min(b.Offset, _box.Document.TextLength)));
            var top = view.GetVisualPosition(position, VisualYPosition.LineTop) - view.ScrollOffset;
            var bottom = view.GetVisualPosition(position, VisualYPosition.LineBottom) - view.ScrollOffset;
            if (bottom.Y < 0 || top.Y > view.ActualHeight) continue;
            dc.DrawRectangle(Theme.Accent, null, new Rect(top.X, top.Y, 1.5, Math.Max(1, bottom.Y - top.Y)));
        }
    }

    sealed class Painter(KnownLayer layer, Action<TextView, DrawingContext> draw) : IBackgroundRenderer
    {
        public KnownLayer Layer => layer;
        public void Draw(TextView textView, DrawingContext drawingContext) => draw(textView, drawingContext);
    }
}
