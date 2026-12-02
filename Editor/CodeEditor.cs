using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>Giriş və undo TextBox-dandır; rənglər və dalğalı xətt üst qatda çəkilir.</summary>
public sealed class CodeEditor : Grid
{
    const double Gutter = 60;

    public TextBox Box { get; } = new()
    {
        AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily(Settings.Current.FontFamily), FontSize = Settings.Current.FontSize,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Background = Theme.Back, Foreground = Brushes.Transparent, CaretBrush = Theme.Accent,
        SelectionBrush = Theme.Selection, BorderThickness = new Thickness(0),
        Padding = new Thickness(6), Margin = new Thickness(Gutter, 0, 0, 0),
    };
    public List<Problem> Problems { get; private set; } = new();
    public Popup Hint { get; } = new() { Placement = PlacementMode.Relative, StaysOpen = true, AllowsTransparency = true };
    public event Action? Edited;
    public CompletionPopup Completion { get; }
    public Func<string, int, bool, CancellationToken, Task<Analysis.Completion.CompletionList?>>? Completions { get; set; }
    public bool HasPopup => Hint.IsOpen || Completion.IsOpen;

    IReadOnlyList<Edit> _matches = Array.Empty<Edit>();
    int _match = -1;

    readonly Layer _layer;
    List<Token> _tokens = new();
    Problem? _dismissed;
    Lang _lang;

    public CodeEditor()
    {
        _layer = new Layer(this) { IsHitTestVisible = false, ClipToBounds = true };
        Background = Theme.Back;
        Children.Add(Box);
        Box.ContextMenu = Theme.EditMenu(Box);
        Children.Add(_layer);
        Hint.PlacementTarget = Box;
        Children.Add(Hint);
        Completion = new CompletionPopup(this);
        Children.Add(Completion.View);
        Box.IsInactiveSelectionHighlightEnabled = true;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) ClosePopups();
            Dispatcher.BeginInvoke(_layer.InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
        };
        Box.PreviewTextInput += (_, e) =>
        {
            if (e.Text.Length != 1 || char.IsControl(e.Text[0])) return;
            var typed = e.Text[0];
            // hərf mətnə düşəndən sonra
            Dispatcher.BeginInvoke(() => Completion.Typed(typed), System.Windows.Threading.DispatcherPriority.Normal);
        };
        Box.PreviewMouseDown += (_, _) => Completion.Close();

        Box.TextChanged += (_, e) =>
        {
            _tokens = Lexer.Scan(Box.Text, _lang);
            // yeni analiz gələnə qədər mövqelər sürüşür, köhnə düzəliş tətbiq edilməməlidir
            Problems = new();
            _matches = Array.Empty<Edit>();
            Hint.IsOpen = false;
            _layer.InvalidateVisual();
            Edited?.Invoke();
            Dispatcher.BeginInvoke(Completion.Update, System.Windows.Threading.DispatcherPriority.Input);
        };
        Box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            Hint.IsOpen = false;
            // düzüm sürüşməsi siyahını bağlamasın: yerini yeniləyir, söz görünməyəndə Update özü bağlayır
            if (Completion.IsOpen && (e.VerticalChange != 0 || e.HorizontalChange != 0))
                Dispatcher.BeginInvoke(Completion.Update, System.Windows.Threading.DispatcherPriority.Input);
            _layer.InvalidateVisual();
        }));
        Box.SelectionChanged += (_, _) =>
        {
            _layer.InvalidateVisual();
            if (Completion.IsOpen) Dispatcher.BeginInvoke(Completion.Update, System.Windows.Threading.DispatcherPriority.Input);
            else ShowHint();
        };
        Box.SizeChanged += (_, _) => _layer.InvalidateVisual();
        Box.LostKeyboardFocus += (_, _) =>
        {
            Completion.Close();
            if (!Hint.IsMouseOver && Hint.Child?.IsMouseOver != true) Hint.IsOpen = false;
        };
        Box.PreviewKeyDown += OnKey;
        Box.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            Box.FontSize = Math.Clamp(Box.FontSize + Math.Sign(e.Delta), 10, 36);
            Dispatcher.BeginInvoke(_layer.InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
            e.Handled = true;
        };

        ApplySettings();
        // yalnız ağacda olanda abunə: bağlanan tab yaddaşda qalmasın
        Loaded += (_, _) => { Settings.Changed -= ApplySettings; Settings.Changed += ApplySettings; ApplySettings(); };
        Unloaded += (_, _) => Settings.Changed -= ApplySettings;
    }

    void ApplySettings()
    {
        var s = Settings.Current;
        if (Box.FontFamily.Source != s.FontFamily) Box.FontFamily = new FontFamily(s.FontFamily);
        Box.FontSize = s.FontSize;
        _layer.InvalidateVisual();
    }

    public Lang CodeLanguage => _lang;

    public void SetLanguage(Lang lang)
    {
        _lang = lang;
        _tokens = Lexer.Scan(Box.Text, lang);
        Problems = new();
        Hint.IsOpen = false;
        _layer.InvalidateVisual();
    }

    public void SetProblems(List<Problem> problems)
    {
        Problems = problems;
        _dismissed = null;
        _layer.InvalidateVisual();
        ShowHint();
    }

    public void ClosePopups()
    {
        Hint.IsOpen = false;
        Completion.Close();
    }

    public void ClearUndo()
    {
        Box.IsUndoEnabled = false;
        Box.IsUndoEnabled = true;
    }

    public void SetMatches(IReadOnlyList<Edit> matches, int current)
    {
        (_matches, _match) = (matches, current);
        _layer.InvalidateVisual();
    }

    /// <summary>Seçir və görünməyirsə ortaya gətirir.</summary>
    public void Reveal(int start, int length)
    {
        Box.Select(start, length);
        if (!Box.IsLoaded) return;
        Box.UpdateLayout();
        var rect = Box.GetRectFromCharacterIndex(start);
        if (rect.IsEmpty) return;
        if (rect.Top < 0 || rect.Bottom > Box.ViewportHeight)
            Box.ScrollToVerticalOffset(Math.Max(0, Box.VerticalOffset + rect.Top - Box.ViewportHeight / 2));
        if (rect.X < 0 || rect.X > Box.ViewportWidth - 20)
            Box.ScrollToHorizontalOffset(Math.Max(0, Box.HorizontalOffset + rect.X - Box.ViewportWidth / 2));
        Dispatcher.BeginInvoke(_layer.InvalidateVisual, System.Windows.Threading.DispatcherPriority.Background);
    }

    public void Apply(IReadOnlyCollection<Edit> edits, bool focus = true)
    {
        if (edits.Count == 0) return;
        double vertical = Box.VerticalOffset, horizontal = Box.HorizontalOffset;
        var caret = Box.CaretIndex;
        var target = caret;
        foreach (var e in edits)
        {
            if (e.Start + e.Length <= caret) target += e.Text.Length - e.Length;
            else if (e.Start < caret) target += e.Start + e.Text.Length - caret;
        }

        IReadOnlyCollection<Edit> steps = edits;
        if (edits.Count > 20)
        {
            // minlərlə ayrıca dəyişiklik TextBox-u dondurur: bir parçaya yığırıq
            int from = edits.Min(e => e.Start), to = edits.Max(e => e.Start + e.Length);
            var part = TextEdits.Apply(Box.Text[from..to], edits.Select(e => e with { Start = e.Start - from }));
            steps = new[] { new Edit(from, to - from, part) };
        }

        Box.BeginChange();
        foreach (var e in steps.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
        {
            Box.Select(e.Start, e.Length);
            Box.SelectedText = e.Text;
        }
        Box.EndChange();   // bir Ctrl+Z hamısını geri alır
        Box.Select(Math.Clamp(target, 0, Box.Text.Length), 0);
        if (edits.Count > 1)
        {
            Box.ScrollToVerticalOffset(vertical);
            Box.ScrollToHorizontalOffset(horizontal);
        }
        if (focus) Box.Focus();
    }

    Problem? AtCaret()
    {
        int at = Box.CaretIndex, line = Engine.LineAt(Box.Text, at);
        return Problems.Where(p => Engine.LineAt(Box.Text, p.Start) == line)
            .OrderBy(p => at >= p.Start && at <= p.End ? 0 : 1).ThenBy(p => Math.Abs(p.Start - at)).FirstOrDefault();
    }

    public void ShowHint()
    {
        Hint.IsOpen = false;
        if (!Box.IsKeyboardFocused || Completion.IsOpen || Box.SelectionLength > 0 || AtCaret() is not { } problem || problem == _dismissed) return;
        var rect = Box.GetRectFromCharacterIndex(Math.Min(problem.Start, Box.Text.Length));
        if (rect.IsEmpty || rect.Top < 0 || rect.Bottom > Box.ActualHeight) return;

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = problem.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(4, 2, 4, 5),
            Foreground = problem.Severity == Severity.Error ? Theme.Error : Theme.Warning,
        });
        if (problem.Advice != null)
            stack.Children.Add(new TextBlock
            {
                Text = "💡 " + problem.Advice, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(4, 0, 4, 6),
                Foreground = Theme.Muted, FontSize = 12.5,
            });
        for (var i = 0; i < problem.Fixes.Count; i++)
        {
            var fix = problem.Fixes[i];
            var button = new Button
            {
                Content = new TextBlock { Text = fix.Title + (i == 0 ? "     Alt+Enter" : "") },
                HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false,
                Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(2),
                Background = Theme.Button, Foreground = Theme.Text, BorderThickness = new Thickness(0),
            };
            button.Click += (_, _) => Apply(fix.Edits);
            stack.Children.Add(button);
        }
        Hint.Child = new Border
        {
            Child = stack, Background = Theme.Panel, BorderBrush = Theme.Border,
            BorderThickness = new Thickness(1), Padding = new Thickness(4),
        };
        Hint.HorizontalOffset = Math.Max(0, rect.X);
        Hint.VerticalOffset = rect.Bottom + 5;
        Hint.IsOpen = true;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (Completion.Key(key, mods))
        {
            e.Handled = true;
            return;
        }
        if (key == Key.Space && mods == ModifierKeys.Control) Completion.Invoke();
        else if (key == Key.Enter && mods == ModifierKeys.Alt)
        {
            if (AtCaret()?.Fixes.FirstOrDefault() is { } fix) Apply(fix.Edits);
        }
        else if (key == Key.Escape)
        {
            // açıq təklif yoxdursa Esc axtarışı bağlayır
            if (!Hint.IsOpen) return;
            _dismissed = AtCaret();
            Hint.IsOpen = false;
        }
        else if (key == Key.Tab && mods == ModifierKeys.None && Box.SelectionLength == 0) Type("    ");
        else if (key == Key.Enter && mods == ModifierKeys.None)
        {
            var text = Box.Text;
            var at = Box.SelectionStart;
            var start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
            var line = text[start..at];
            var indent = line[..(line.Length - line.TrimStart(' ', '\t').Length)];
            var tail = line.TrimEnd();
            if (tail.EndsWith('{') || tail.EndsWith('[') || tail.EndsWith('(') && _lang is Lang.Sql or Lang.PowerShell
                || (_lang == Lang.Python && tail.EndsWith(':'))
                || (_lang == Lang.Sql && tail.EndsWith("BEGIN", StringComparison.OrdinalIgnoreCase))
                || (Languages.IsMarkup(_lang) && OpensTag(tail))) indent += "    ";
            Type("\r\n" + indent);
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Sətir bağlanmamış açan teqlə bitirsə: &lt;div&gt;, amma &lt;br/&gt; və &lt;/div&gt; yox.</summary>
    static bool OpensTag(string line)
    {
        if (!line.EndsWith('>') || line.EndsWith("/>") || line.EndsWith("-->")) return false;
        var open = line.LastIndexOf('<');
        if (open < 0 || open + 1 >= line.Length || line[open + 1] is '/' or '!' or '?') return false;
        var name = new string(line[(open + 1)..].TakeWhile(ch => char.IsLetterOrDigit(ch) || ch is '-' or ':' or '.').ToArray());
        var voids = new[] { "br", "hr", "img", "input", "meta", "link", "area", "base", "col", "embed", "source", "track", "wbr" };
        return name.Length > 0 && !voids.Contains(name.ToLowerInvariant()) && !line[open..].Contains("</" + name, StringComparison.OrdinalIgnoreCase);
    }

    void Type(string value)
    {
        var at = Box.SelectionStart;
        Box.SelectedText = value;
        Box.Select(at + value.Length, 0);
    }

    sealed class Layer : FrameworkElement
    {
        readonly CodeEditor _editor;
        static readonly Pen MatchPen = new(Theme.Accent, 1);

        public Layer(CodeEditor editor) => _editor = editor;

        bool _retry;

        /// <summary>TextBox düzümü mətndən geri qalanda növbəti boşluqda yenidən çəkir.</summary>
        void RenderLater()
        {
            if (_retry) return;
            _retry = true;
            Dispatcher.BeginInvoke(() =>
            {
                _retry = false;
                InvalidateVisual();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var box = _editor.Box;
            if (!box.IsLoaded || box.ActualHeight < 1) return;
            int first = box.GetFirstVisibleLineIndex(), last = box.GetLastVisibleLineIndex();
            var count = box.LineCount;
            // böyük mətndə sətirlər arxa planda düzülür, indekslər bir anlıq köhnə qalır
            if (first < 0 || last < first || first >= count) { RenderLater(); return; }
            if (last >= count) { last = count - 1; RenderLater(); }

            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(box.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            FormattedText Format(string s, Brush brush, double size) =>
                new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi);

            var text = box.Text;
            var view = FindScroll(box);
            double width = view?.ViewportWidth ?? box.ActualWidth, height = view?.ViewportHeight ?? box.ActualHeight;
            var caretLine = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
            var t = _editor._tokens;

            for (var line = first; line <= last; line++)
            {
                // hər sorğu düzümü yeniləyib sətir sayını dəyişə bilər
                if (line >= box.LineCount) { RenderLater(); break; }
                var start = box.GetCharacterIndexFromLineIndex(line);
                if (start < 0 || start > text.Length || line >= box.LineCount) { RenderLater(); break; }
                var end = Math.Min(text.Length, start + box.GetLineLength(line));
                var row = box.GetRectFromCharacterIndex(start);
                if (row.IsEmpty) continue;

                var number = Format($"{line + 1}", line == caretLine ? Theme.Accent : Theme.Muted, box.FontSize * .85);
                dc.DrawText(number, new Point(Gutter - 12 - number.Width, row.Y + 2));

                dc.PushClip(new RectangleGeometry(new Rect(Gutter, 0, width + 12, height + 12)));
                int low = 0, high = t.Count;
                while (low < high)
                {
                    var mid = (low + high) / 2;
                    if (t[mid].Start + t[mid].Length <= start) low = mid + 1; else high = mid;
                }
                var chars = end;
                while (chars > start && text[chars - 1] is '\r' or '\n') chars--;
                if (chars - start < 1000)
                {
                    // GetRectFromCharacterIndex bahalıdır: hər söz üçün yox, tab-a qədər hissə üçün bir dəfə
                    for (var a = start; a < chars;)
                    {
                        var stop = a;
                        while (stop < chars && text[stop] != '\t') stop++;
                        if (stop > a)
                        {
                            var x = a == start ? row.X : box.GetRectFromCharacterIndex(a).X;
                            if (x > width + 12) break;
                            var part = Format(text[a..stop], Theme.Text, box.FontSize);
                            for (var i = low; i < t.Count && t[i].Start < stop; i++)
                            {
                                int from = Math.Max(a, t[i].Start), to = Math.Min(stop, t[i].Start + t[i].Length);
                                if (to > from) part.SetForegroundBrush(Theme.For(t[i].Kind), from - a, to - from);
                            }
                            dc.DrawText(part, new Point(Gutter + x, row.Y));
                        }
                        a = stop + 1;
                    }
                }
                else
                {
                    // çox uzun sətirdə yalnız görünən sözlər çəkilir
                    for (var i = low; i < t.Count && t[i].Start < end; i++)
                    {
                        int from = Math.Max(start, t[i].Start), to = Math.Min(chars, t[i].Start + t[i].Length);
                        if (to <= from) continue;
                        var r = box.GetRectFromCharacterIndex(from);
                        if (r.X > width + 12) break;
                        if (r.X + (to - from) * box.FontSize < 0) continue;
                        dc.DrawText(Format(text[from..to], Theme.For(t[i].Kind), box.FontSize), new Point(Gutter + r.X, r.Y));
                    }
                }

                var found = _editor._matches;
                int lo = 0, hi = found.Count;
                while (lo < hi)
                {
                    var mid = (lo + hi) / 2;
                    if (found[mid].Start + found[mid].Length < start) lo = mid + 1; else hi = mid;
                }
                for (var i = lo; i < found.Count && found[i].Start < end; i++)
                {
                    var a = box.GetRectFromCharacterIndex(Math.Clamp(found[i].Start, start, end));
                    if (a.X > width + 12) break;
                    var lineEnd = end;
                    while (lineEnd > start && text[lineEnd - 1] is '\r' or '\n') lineEnd--;
                    var b = box.GetRectFromCharacterIndex(Math.Clamp(found[i].Start + found[i].Length, start, lineEnd));
                    var active = i == _editor._match;
                    dc.DrawRectangle(active ? Theme.MatchCurrent : Theme.Match, active ? MatchPen : null,
                        new Rect(Gutter + a.X, a.Y, Math.Max(2, b.X - a.X), a.Height));
                }

                var content = end;
                while (content > start && text[content - 1] is '\r' or '\n') content--;
                foreach (var p in _editor.Problems)
                {
                    if (p.Start >= Math.Max(end, start + 1) || p.End <= start) continue;
                    var a = Math.Clamp(p.Start, start, content);
                    var from = box.GetRectFromCharacterIndex(a);
                    var to = box.GetRectFromCharacterIndex(Math.Clamp(p.End, a, content));
                    var pen = new Pen(p.Severity == Severity.Error ? Theme.Error : Theme.Warning, 1.6);
                    double x = Gutter + from.X, stopX = Gutter + Math.Min(width + 12, Math.Max(to.X, from.X + 8));
                    for (var up = true; x < stopX; x += 3, up = !up)
                        dc.DrawLine(pen, new Point(x, from.Bottom + (up ? 1 : -2)), new Point(x + 3, from.Bottom + (up ? -2 : 1)));
                }
                dc.Pop();
            }
        }

        static ScrollViewer? FindScroll(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is ScrollViewer found) return found;
                if (FindScroll(child) is { } nested) return nested;
            }
            return null;
        }
    }
}
