using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Rendering;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>Lexer-in tokenlərinə görə rəngləyir. Yalnız görünən sətirlər üçün çağırılır.</summary>
sealed class TokenColorizer(TokenList t) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        int start = line.Offset, end = line.EndOffset;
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
        result.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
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
