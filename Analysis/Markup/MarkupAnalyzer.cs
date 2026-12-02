using System.Xml;

namespace Sezryn.Analysis.Markup;

/// <summary>XML/XAML və HTML: teqlərin cütlüyü, adlar, &amp; simvolu. XML-də sonda XmlReader da yoxlayır.</summary>
static class MarkupAnalyzer
{
    record Tag(string Name, int Start, int NameStart, bool Closing, bool SelfClosing, int End);

    public static List<Problem> Analyze(string text, bool html)
    {
        var found = new List<Problem>();
        var tokens = Lexer.Scan(text, html ? Lang.Html : Lang.Xml);
        var tags = Tags(text, tokens);
        var stack = new List<Tag>();
        var mismatch = false;
        var renamed = new Dictionary<Tag, Problem>();

        foreach (var tag in tags)
        {
            if (html && !tag.Closing)
            {
                var before = found.Count;
                CheckHtmlTag(text, tokens, tag, found);
                var typo = found.Skip(before).FirstOrDefault(p => p.Start == tag.NameStart && p.Fixes.Count > 0);
                if (typo != null) renamed[tag] = typo;
            }
            if (!tag.Closing)
            {
                if (!tag.SelfClosing && !(html && WebData.Void.Contains(tag.Name))) stack.Add(tag);
                continue;
            }
            if (html && WebData.Void.Contains(tag.Name))
            {
                found.Add(Fix(tag.Start, tag.End - tag.Start, Severity.Warning, $"<{tag.Name}> boş elementdir, </{tag.Name}> lazım deyil", "Sil", "", true));
                continue;
            }

            var match = stack.FindLastIndex(t => Same(t.Name, tag.Name, html));
            if (match < 0)
            {
                // ən yaxın açıq teqin adı səhv yazılıb
                if (stack.Count > 0 && Similar.Distance(stack[^1].Name.ToLowerInvariant(), tag.Name.ToLowerInvariant()) <= 2)
                {
                    var open = stack[^1];
                    found.Add(Fix(tag.NameStart, tag.Name.Length, Severity.Error, $"</{tag.Name}> açılan <{open.Name}> ilə uyğun gəlmir", $"</{open.Name}> yaz", open.Name, true));
                    stack.RemoveAt(stack.Count - 1);
                }
                else found.Add(Fix(tag.Start, tag.End - tag.Start, Severity.Error, $"</{tag.Name}> üçün açan teq yoxdur", "Bağlayan teqi sil", "", false));
                mismatch = true;
                continue;
            }
            // <dvi>...</dvi>: ad düzəlişi bağlayan teqi də dəyişsin
            if (renamed.TryGetValue(stack[match], out var problem))
            {
                var index = found.IndexOf(problem);
                found[index] = problem with
                {
                    Fixes = problem.Fixes.Select(f => f with { Edits = f.Edits.Append(new Edit(tag.NameStart, tag.Name.Length, f.Edits[0].Text)).ToArray() }).ToList(),
                };
            }
            for (var i = stack.Count - 1; i > match; i--)
            {
                var open = stack[i];
                if (html && WebData.OptionalEnd.Contains(open.Name)) continue;
                found.Add(Fix(tag.Start, 0, Severity.Error, $"<{open.Name}> bağlanmayıb", $"</{open.Name}> əlavə et", $"</{open.Name}>", false, open.NameStart, open.Name.Length));
                mismatch = true;
            }
            stack.RemoveRange(match, stack.Count - match);
        }

        foreach (var open in stack)
        {
            if (html && WebData.OptionalEnd.Contains(open.Name)) continue;
            var end = text.Length;
            found.Add(Fix(end, 0, Severity.Error, $"<{open.Name}> bağlanmayıb", $"</{open.Name}> əlavə et",
                (text.EndsWith('\n') ? "" : "\r\n") + $"</{open.Name}>", false, open.NameStart, open.Name.Length));
            mismatch = true;
        }

        if (!html) Ampersands(text, tokens, html, found);
        if (html) InlineCss(text, tokens, found);
        else if (!mismatch && found.All(p => p.Severity != Severity.Error)) Xml(text, found);
        return found;
    }

    static bool Same(string a, string b, bool html) => html ? a.Equals(b, StringComparison.OrdinalIgnoreCase) : a == b;

    static List<Tag> Tags(string text, List<Token> tokens)
    {
        var tags = new List<Tag>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind != Kind.Symbol || text[t.Start] != '<' || i + 1 >= tokens.Count || tokens[i + 1].Kind != Kind.Keyword) continue;
            var closing = t.Length == 2;
            var name = tokens[i + 1];
            var j = i + 2;
            while (j < tokens.Count && !(tokens[j].Kind == Kind.Symbol && text[tokens[j].Start] is '>' or '<')) j++;
            var end = j < tokens.Count && text[tokens[j].Start] == '>' ? tokens[j].Start + 1 : (j < tokens.Count ? tokens[j].Start : text.Length);
            var self = end >= 2 && text[end - 1] == '>' && text[end - 2] == '/';
            tags.Add(new(text.Substring(name.Start, name.Length), t.Start, name.Start, closing, self, end));
        }
        return tags;
    }

    static void CheckHtmlTag(string text, List<Token> tokens, Tag tag, List<Problem> found)
    {
        var name = tag.Name.ToLowerInvariant();
        if (!WebData.Tags.Contains(name) && !name.Contains('-'))
        {
            var options = Similar.Best(name, WebData.Tags, 3);
            found.Add(new(tag.NameStart, tag.Name.Length, options.Count > 0 ? Severity.Error : Severity.Warning, $"<{tag.Name}> HTML teqi deyil",
                options.Select(o => new Fix($"<{o}> ilə əvəz et", new[] { new Edit(tag.NameStart, tag.Name.Length, o) }, options.Count == 1)).ToList()));
        }

        foreach (var t in tokens.Where(t => t.Start > tag.NameStart && t.Start < tag.End && t.Kind == Kind.Word))
        {
            // dəyər deyil, ad: sonra "=" gəlir və ya tək dayanır
            var before = t.Start - 1;
            while (before > tag.Start && char.IsWhiteSpace(text[before])) before--;
            if (text[before] == '=') continue;
            var attribute = text.Substring(t.Start, t.Length);
            if (WebData.KnownAttribute(name, attribute)) continue;
            var options = Similar.Best(attribute.ToLowerInvariant(), WebData.AttributesFor(name), 3);
            // naməlum, amma oxşarı yoxdursa xüsusi atribut ola bilər: susuruq
            if (options.Count == 0) continue;
            found.Add(new(t.Start, t.Length, Severity.Warning, $"<{tag.Name}> teqində “{attribute}” atributu yoxdur",
                options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(t.Start, t.Length, o) }, options.Count == 1)).ToList()));
        }
    }

    /// <summary>Mətndə tək &amp; işarəsi: &amp;amp; olmalıdır.</summary>
    static void Ampersands(string text, List<Token> tokens, bool html, List<Problem> found)
    {
        foreach (var t in tokens.Where(t => t.Kind is Kind.Text or Kind.String))
        {
            var value = text.Substring(t.Start, t.Length);
            for (var i = value.IndexOf('&'); i >= 0; i = value.IndexOf('&', i + 1))
            {
                var semicolon = value.IndexOf(';', i);
                var entity = semicolon > i && semicolon - i <= 32 && value[(i + 1)..semicolon].All(c => char.IsLetterOrDigit(c) || c == '#');
                if (entity) continue;
                // HTML brauzer bağışlayır, XML isə faylı rədd edir
                if (html && t.Kind == Kind.String) continue;
                found.Add(Fix(t.Start + i, 1, html ? Severity.Warning : Severity.Error, "Tək & işarəsi &amp; kimi yazılmalıdır", "&amp; ilə əvəz et", "&amp;", true));
            }
        }
    }

    static void InlineCss(string text, List<Token> tokens, List<Problem> found)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Kind != Kind.Keyword || !text.Substring(tokens[i].Start, tokens[i].Length).Equals("style", StringComparison.OrdinalIgnoreCase)) continue;
            if (i == 0 || text[tokens[i - 1].Start] != '<' || tokens[i - 1].Length != 1) continue;
            var open = tokens.FindIndex(i, t => t.Kind == Kind.Symbol && text[t.Start] == '>');
            if (open < 0) break;
            var from = tokens[open].Start + 1;
            var close = text.IndexOf("</style", from, StringComparison.OrdinalIgnoreCase);
            found.AddRange(CssAnalyzer.Analyze(text, from, close < 0 ? text.Length : close));
        }
    }

    static void Xml(string text, List<Problem> found)
    {
        try
        {
            // DTD açılmır, xarici fayllar oxunmur
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(text), settings);
            while (reader.Read()) { }
        }
        catch (XmlException e)
        {
            var at = 0;
            for (var line = 1; line < e.LineNumber && at >= 0; line++) at = text.IndexOf('\n', at) + 1;
            at = Math.Clamp(at + Math.Max(0, e.LinePosition - 1), 0, Math.Max(0, text.Length - 1));
            found.Add(new(at, 1, Severity.Error, "XML quruluşu səhvdir: " + e.Message.Split(" Line ")[0], new()));
        }
    }

    static Problem Fix(int start, int length, Severity severity, string message, string title, string value, bool safe, int? markStart = null, int markLength = 0) =>
        new(markStart ?? start, markStart.HasValue ? markLength : length, severity, message,
            new() { new Fix(title, new[] { new Edit(start, length, value) }, safe) });
}
