using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>Lexer-in tokenlərinə görə rəngləyir. Yalnız görünən sətirlər üçün çağırılır.</summary>
sealed class TokenColorizer(TokenList t) : DocumentColorizingTransformer
{
    /// <summary>
    /// Sətrin yalnız bu qədər simvolu rənglənir. Hər rəng dəyişikliyi sətrin elementlərini bölür (kvadratik iş):
    /// minify olunmuş tək sətirlik faylda (yüz minlərlə token) redaktor donurdu.
    /// </summary>
    internal const int MaxColumns = 2_000;

    protected override void ColorizeLine(DocumentLine line)
    {
        int start = line.Offset, end = Math.Min(line.EndOffset, line.Offset + MaxColumns);
        for (var i = t.IndexAfter(start); i < t.Count && t.Start(i) < end; i++)
        {
            int from = Math.Max(start, t.Start(i)), to = Math.Min(end, t.End(i));
            if (to <= from || t.KindAt(i) is Kind.Word or Kind.Text) continue;
            var brush = Theme.For(t.KindAt(i));
            ChangeLinePart(from, to, e => e.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}

/// <summary>Axtarış nəticələri (mətnin altında) və mötərizə cütü.</summary>
sealed class MarkRenderer(Func<IReadOnlyList<Edit>> matches, Func<int> current, Func<(int, int)?> brackets) : IBackgroundRenderer
{
    static readonly Pen MatchPen = Freeze(new Pen(Theme.Accent, 1));
    static readonly Pen BracketPen = Freeze(new Pen(Theme.Muted, 1));
    static readonly Brush BracketFill = Freeze(new SolidColorBrush(Color.FromArgb(40, 0x21, 0xCE, 0xED)));

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView view, DrawingContext dc)
    {
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return;
        int first = view.VisualLines[0].FirstDocumentLine.Offset, last = view.VisualLines[^1].LastDocumentLine.EndOffset;

        var found = matches();
        int lo = 0, hi = found.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (found[mid].Start + found[mid].Length < first) lo = mid + 1; else hi = mid;
        }
        var active = current();
        for (var i = lo; i < found.Count && found[i].Start <= last; i++)
            foreach (var r in Rects(view, found[i].Start, Math.Max(1, found[i].Length)))
                dc.DrawRectangle(i == active ? Theme.MatchCurrent : Theme.Match, i == active ? MatchPen : null, r);

        if (brackets() is var (a, b))
            foreach (var at in new[] { a, b })
                foreach (var r in Rects(view, at, 1))
                    dc.DrawRectangle(BracketFill, BracketPen, r);
    }

    internal static IEnumerable<Rect> Rects(TextView view, int start, int length)
    {
        var end = Math.Min(view.Document.TextLength, start + length);
        if (start < 0 || end <= start) return [];
        return BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = start, EndOffset = end });
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
}

/// <summary>Səhv və xəbərdarlıqların dalğalı xətti (mətnin üstündə).</summary>
sealed class SquiggleRenderer(Func<IReadOnlyList<Problem>> problems) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Caret;

    public void Draw(TextView view, DrawingContext dc)
    {
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return;
        int first = view.VisualLines[0].FirstDocumentLine.Offset, last = view.VisualLines[^1].LastDocumentLine.EndOffset;
        var length = view.Document.TextLength;
        foreach (var p in problems())
        {
            if (p.Start > last || p.End < first) continue;
            var start = Math.Min(p.Start, Math.Max(0, length - 1));
            // sıfır uzunluqlu (çatışan ";") xətt də görünsün
            var rects = MarkRenderer.Rects(view, start, Math.Max(1, p.End - start)).ToList();
            if (rects.Count == 0 && length > 0) continue;
            var pen = new Pen(p.Severity == Severity.Error ? Theme.Error : Theme.Warning, 1.4);
            pen.Freeze();
            foreach (var r in rects)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    double x = r.Left, stop = Math.Max(r.Right, r.Left + 8), y = r.Bottom - 1;
                    g.BeginFigure(new Point(x, y), false, false);
                    for (var up = true; x < stop; up = !up)
                    {
                        x += 3;
                        g.LineTo(new Point(x, up ? y - 3 : y), true, false);
                    }
                }
                geometry.Freeze();
                dc.DrawGeometry(null, pen, geometry);
            }
        }
    }
}

/// <summary>
/// AvalonEdit-in qatlama generatoru üzərində iki sürətləndirmə (50 000 sətir və 10 000 blokda hərf ~10 ms-dən ~1 ms-ə):
/// 1) FoldingManager TextView-ya qoşulu olanda hər hərfdə onu əhatə edən blokun (class, namespace) bütün aralığını
///    yenidən çəkdirir. Qoşulma yalnız blok bağlananda lazımdır: menecer yalnız bağlı blok olanda qoşulur.
/// 2) Növbəti bağlı bloku tapmaq üçün açıq blokların hamısını hər sətirdə gəzir: burada bağlı bloklar hər çəkmədə
///    bir dəfə yığılır, axtarış binar olur. Elementin özünü yenə AvalonEdit-in generatoru qurur.
/// </summary>
sealed class FastFoldingGenerator : VisualLineElementGenerator, ITextViewConnect
{
    readonly FoldingElementGenerator _inner;
    readonly FoldingManager _manager;
    readonly List<FoldingSection> _folded = new();
    TextView? _view;
    bool _connected;

    FastFoldingGenerator(FoldingManager manager)
    {
        _manager = manager;
        _inner = new FoldingElementGenerator { FoldingManager = manager };
    }

    /// <summary>Menecer TextView-ya qoşuludurmu (testlər üçün).</summary>
    internal bool Connected => _connected;

    /// <summary>FoldingManager.Install-un əlavə etdiyi generatoru bununla əvəz edir.</summary>
    public static FastFoldingGenerator Replace(TextArea area, FoldingManager manager)
    {
        var view = area.TextView;
        var generators = view.ElementGenerators;
        var index = generators.ToList().FindIndex(g => g is FoldingElementGenerator);
        var fast = new FastFoldingGenerator(manager);
        if (index < 0) generators.Add(fast); else generators[index] = fast;
        view.VisualLineConstructionStarting += (_, _) => fast.Collect();
        // blok yalnız sol kənardakı işarə ilə bağlanır: kliklə işləməzdən əvvəl qoşulur
        foreach (var margin in area.LeftMargins.OfType<FoldingMargin>())
            margin.PreviewMouseLeftButtonDown += (_, _) => fast.Connect();
        return fast;
    }

    /// <summary>Blok bağlanmazdan əvvəl çağırılmalıdır.</summary>
    public void Connect()
    {
        if (_connected || _view == null) return;
        ((ITextViewConnect)_inner).AddToTextView(_view);
        _connected = true;
    }

    void Disconnect()
    {
        if (!_connected || _view == null || _manager.AllFoldings.Any(f => f.IsFolded)) return;
        ((ITextViewConnect)_inner).RemoveFromTextView(_view);
        _connected = false;
    }

    void Collect()
    {
        _folded.Clear();
        if (!_connected) return;
        // AllFoldings başlanğıca görə sıralıdır
        foreach (var f in _manager.AllFoldings)
            if (f.IsFolded) _folded.Add(f);
        // hamısı açılıbsa yenidən ayrıl (çəkmənin ortasında yox)
        if (_folded.Count == 0) _view?.Dispatcher.BeginInvoke(Disconnect, System.Windows.Threading.DispatcherPriority.Background);
    }

    void ITextViewConnect.AddToTextView(TextView textView) => _view = textView;

    void ITextViewConnect.RemoveFromTextView(TextView textView)
    {
        if (_connected) ((ITextViewConnect)_inner).RemoveFromTextView(textView);
        _connected = false;
        _view = null;
    }

    public override void StartGeneration(ITextRunConstructionContext context)
    {
        base.StartGeneration(context);
        if (_connected) _inner.StartGeneration(context);
    }

    public override void FinishGeneration()
    {
        if (_connected) _inner.FinishGeneration();
        base.FinishGeneration();
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        int low = 0, high = _folded.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_folded[mid].StartOffset < startOffset) low = mid + 1; else high = mid;
        }
        // çəkmə arasında açılan blok ötürülür
        for (; low < _folded.Count; low++)
            if (_folded[low].IsFolded) return _folded[low].StartOffset;
        return -1;
    }

    public override VisualLineElement? ConstructElement(int offset) => _connected ? _inner.ConstructElement(offset) : null;
}

/// <summary>Qatlanan bloklar: { } (sətir və şərhlər nəzərə alınmadan), Python girintisi, XML/HTML teqləri, #region.</summary>
static class Folds
{
    public static List<NewFolding> For(string text, IReadOnlyList<Token> tokens, Lang lang)
    {
        var result = lang switch
        {
            Lang.Python => Indented(text),
            Lang.Xml or Lang.Html => Tags(text, tokens),
            _ => Braces(text, tokens),
        };
        if (lang == Lang.CSharp) result.AddRange(Regions(text));
        result.AddRange(LongLines(text));
        result.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
        return result;
    }

    /// <summary>
    /// Çox uzun sətrin (minify olunmuş JS, bir sətirlik JSON) <see cref="TokenColorizer.MaxColumns"/>-dan sonrakı hissəsi
    /// bağlı blok kimi gizlənir: WPF sətri bütövlükdə formatlayır, 700 000 simvolda hər hərf ~2 s çəkirdi.
    /// Kursor ora girəndə, axtarış tapanda və ya işarəyə kliklənəndə açılır.
    /// </summary>
    public static List<NewFolding> LongLines(string text)
    {
        var result = new List<NewFolding>();
        const int hide = TokenColorizer.MaxColumns;
        for (var at = 0; at < text.Length;)
        {
            var nl = text.IndexOf('\n', at);
            var end = nl < 0 ? text.Length : nl;
            if (end > at && text[end - 1] == '\r') end--;
            // qısa quyruğu gizlətməyə dəyməz
            if (end - at > hide + 1_000)
                result.Add(new NewFolding(at + hide, end) { Name = $" … +{end - at - hide:N0} simvol ", DefaultClosed = true });
            if (nl < 0) break;
            at = nl + 1;
        }
        return result;
    }

    static List<NewFolding> Braces(string text, IReadOnlyList<Token> tokens)
    {
        var result = new List<NewFolding>();
        var open = new Stack<int>();
        foreach (var t in tokens)
        {
            if (t.Kind != Kind.Symbol) continue;
            for (var i = t.Start; i < t.Start + t.Length; i++)
            {
                if (text[i] is '{' or '[') open.Push(i);
                else if (text[i] is '}' or ']' && open.Count > 0)
                {
                    var start = open.Pop();
                    if (text.AsSpan(start, i - start).Contains('\n')) result.Add(new NewFolding(start, i + 1) { Name = text[start] == '{' ? "{…}" : "[…]" });
                }
            }
        }
        return result;
    }

    static List<NewFolding> Indented(string text)
    {
        var result = new List<NewFolding>();
        var lines = new List<(int Start, int End, int Indent, bool Blank)>();
        for (var at = 0; at <= text.Length;)
        {
            var nl = text.IndexOf('\n', at);
            var end = nl < 0 ? text.Length : nl;
            var content = end > at && text[end - 1] == '\r' ? end - 1 : end;
            var indent = 0;
            while (at + indent < content && text[at + indent] is ' ' or '\t') indent++;
            lines.Add((at, content, indent, at + indent == content || text[at + indent] == '#'));
            if (nl < 0) break;
            at = nl + 1;
        }
        var stack = new Stack<(int Line, int Indent)>();
        void Close(int indent, int before)
        {
            while (stack.Count > 0 && stack.Peek().Indent >= indent)
            {
                var (head, _) = stack.Pop();
                var last = before;
                while (last > head && lines[last].Blank) last--;
                if (last > head) result.Add(new NewFolding(lines[head].End, lines[last].End) { Name = " …" });
            }
        }
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Blank) continue;
            Close(lines[i].Indent, i - 1);
            if (text.AsSpan(lines[i].Start, lines[i].End - lines[i].Start).TrimEnd().EndsWith(":")) stack.Push((i, lines[i].Indent));
        }
        Close(0, lines.Count - 1);
        return result;
    }

    static List<NewFolding> Tags(string text, IReadOnlyList<Token> tokens)
    {
        // XmlFoldingStrategy səhvli HTML-də dayanır; sadə teq cütləşdirməsi kifayətdir
        var result = new List<NewFolding>();
        var open = new Stack<(string Name, int Start)>();
        var voids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "br", "hr", "img", "input", "meta", "link", "area", "base", "col", "embed", "source", "track", "wbr", "!doctype" };
        var comment = tokens.Where(t => t.Kind == Kind.Comment && t.Length > 0).ToList();
        foreach (var t in comment)
            if (text.AsSpan(t.Start, t.Length).Contains('\n')) result.Add(new NewFolding(t.Start, t.Start + t.Length) { Name = "<!--…-->" });
        for (var i = text.IndexOf('<'); i >= 0 && i < text.Length - 1; i = text.IndexOf('<', i + 1))
        {
            if (comment.Any(c => i >= c.Start && i < c.Start + c.Length)) continue;
            var close = text[i + 1] == '/';
            var at = close ? i + 2 : i + 1;
            var stop = at;
            while (stop < text.Length && (char.IsLetterOrDigit(text[stop]) || text[stop] is '-' or ':' or '.' or '!')) stop++;
            if (stop == at) continue;
            var name = text[at..stop];
            var gt = text.IndexOf('>', stop);
            if (gt < 0) break;
            if (close)
            {
                while (open.Count > 0)
                {
                    var (n, s) = open.Pop();
                    if (!n.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (text.AsSpan(s, gt - s).Contains('\n')) result.Add(new NewFolding(s, gt + 1) { Name = $"<{n}>…" });
                    break;
                }
            }
            else if (text[gt - 1] != '/' && !voids.Contains(name)) open.Push((name, i));
        }
        return result;
    }

    static IEnumerable<NewFolding> Regions(string text)
    {
        var open = new Stack<(int Start, string Name)>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"^[ \t]*#(end)?region\b(.*)$", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            if (m.Groups[1].Success) { if (open.Count > 0) { var (s, n) = open.Pop(); yield return new NewFolding(s, m.Index + m.Length) { Name = n.Length > 0 ? n : "#region" }; } }
            else open.Push((m.Index + m.Value.IndexOf('#'), m.Groups[2].Value.Trim().TrimEnd('\r')));
        }
    }
}
