using Sezryn.Analysis.Markup;

namespace Sezryn.Analysis.Completion;

static class MarkupCompleter
{
    public static CompletionList? Complete(string text, Lang lang, int start, int caret, bool explicitly)
    {
        var html = lang == Lang.Html;
        var tokens = Lexer.Scan(text, lang);
        var inside = tokens.LastOrDefault(t => t.Start < caret);
        if (inside != null && inside.Kind is Kind.Comment or Kind.String && caret < inside.Start + inside.Length) return null;

        var before = text[..start];
        var items = new List<CompletionItem>();

        if (before.EndsWith("</"))
        {
            // bağlanmamış ən yaxın teq birinci gəlir
            var open = OpenTags(text, tokens, start, html);
            for (var i = open.Count - 1; i >= 0; i--)
                items.Add(new(open[i], ItemKind.Type, open.Count - 1 - i, () => "açıq teqi bağla"));
            return items.Count == 0 ? null : new(start, items.DistinctBy(x => x.Label).ToList());
        }
        if (before.EndsWith('<'))
        {
            var names = html ? WebData.Tags.AsEnumerable() : Enumerable.Empty<string>();
            names = names.Concat(TagNames(text, tokens));
            return new(start, names.Distinct().Select(n => new CompletionItem(n, ItemKind.Type, 0, () => html ? "HTML teqi" : "bu fayldakı element")).ToList());
        }

        // teq daxilində boşluqdan sonra: atributlar
        var lastOpen = before.LastIndexOf('<');
        var lastClose = before.LastIndexOf('>');
        if (lastOpen > lastClose)
        {
            var inTag = before[(lastOpen + 1)..];
            var tagName = new string(inTag.TakeWhile(c => char.IsLetterOrDigit(c) || c is '-' or ':' or '.').ToArray());
            // hələ teqin adı yazılır
            if (tagName.Length == 0 || inTag.Length == tagName.Length) return null;
            // dəyər daxilindədirsə yox
            if (before[lastOpen..].Count(c => c == '"') % 2 == 1 || before[lastOpen..].Count(c => c == '\'') % 2 == 1) return null;
            var attributes = html ? WebData.AttributesFor(tagName) : AttributeNames(text, tokens, tagName);
            return new(start, attributes.Distinct().Select(a => new CompletionItem(a, ItemKind.Property, a.StartsWith("on") ? 2 : 0, () => $"<{tagName}> atributu")).ToList());
        }
        return null;
    }

    static List<string> OpenTags(string text, List<Token> tokens, int until, bool html)
    {
        var stack = new List<string>();
        for (var i = 0; i + 1 < tokens.Count && tokens[i].Start < until - 2; i++)
        {
            var t = tokens[i];
            if (t.Kind != Kind.Symbol || text[t.Start] != '<' || tokens[i + 1].Kind != Kind.Keyword) continue;
            var name = text.Substring(tokens[i + 1].Start, tokens[i + 1].Length);
            var close = text.IndexOf('>', t.Start);
            var self = close > 0 && text[close - 1] == '/';
            if (t.Length == 2)
            {
                var at = stack.FindLastIndex(n => n.Equals(name, html ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
                if (at >= 0) stack.RemoveRange(at, stack.Count - at);
            }
            else if (!self && !(html && WebData.Void.Contains(name))) stack.Add(name);
        }
        return stack;
    }

    static IEnumerable<string> TagNames(string text, List<Token> tokens) =>
        tokens.Where((t, i) => t.Kind == Kind.Keyword && i > 0 && text[tokens[i - 1].Start] == '<').Select(t => text.Substring(t.Start, t.Length));

    static IEnumerable<string> AttributeNames(string text, List<Token> tokens, string tag)
    {
        var current = "";
        foreach (var t in tokens)
        {
            if (t.Kind == Kind.Keyword) current = text.Substring(t.Start, t.Length);
            else if (t.Kind == Kind.Word && current == tag) yield return text.Substring(t.Start, t.Length);
        }
    }
}

static class CssCompleter
{
    public static CompletionList? Complete(string text, int start, int caret, bool explicitly)
    {
        if (Completer.InsideLiteral(text, Lang.Css, caret) != null) return null;
        var before = text[..start];
        var depth = before.Count(c => c == '{') - before.Count(c => c == '}');
        var statement = before[(Math.Max(before.LastIndexOfAny(new[] { ';', '{', '}' }), -1) + 1)..];

        if (start > 0 && text[start - 1] == '@' || (start < text.Length && text[start] == '@'))
            return new(start, WebData.AtRules.Select(a => new CompletionItem(a, ItemKind.Keyword, 0, () => "CSS qaydası")).ToList());
        if (depth <= 0) return null;   // seçici yazılır

        var colon = statement.IndexOf(':');
        if (colon < 0)
            return new(start, WebData.CssProperties.Select(p => new CompletionItem(p, ItemKind.Property, p.Contains('-') ? 1 : 0, () => "CSS xüsusiyyəti")).ToList());

        var property = statement[..colon].Trim().ToLowerInvariant();
        var values = (WebData.CssValues.TryGetValue(property, out var own) ? own : Array.Empty<string>()).Concat(WebData.CommonValues);
        return new(start, values.Distinct().Select(v => new CompletionItem(v, ItemKind.Keyword, WebData.CommonValues.Contains(v) ? 1 : 0, () => $"{property} dəyəri")).ToList());
    }
}

static class PowerShellCompleter
{
    public static CompletionList? Complete(string text, int start, int caret, bool explicitly)
    {
        if (Completer.InsideLiteral(text, Lang.PowerShell, caret) != null && !(start > 0 && text[start] == '$')) return null;
        var word = text[start..caret];
        var items = new List<CompletionItem>();

        if (word.StartsWith('$'))
        {
            foreach (var t in Lexer.Scan(text, Lang.PowerShell))
            {
                var name = text.Substring(t.Start, t.Length);
                if (name.StartsWith('$') && name.Length > 1 && t.Start != start) items.Add(new(name, ItemKind.Variable, 0, () => "bu fayldakı dəyişən"));
            }
            foreach (var auto in new[] { "$_", "$PSScriptRoot", "$args", "$env:", "$true", "$false", "$null", "$LASTEXITCODE", "$Error", "$PSItem" })
                items.Add(new(auto, ItemKind.Variable, 1, () => "avtomatik dəyişən"));
            return new(start, items.DistinctBy(i => i.Label.ToLowerInvariant()).ToList());
        }
        if (word.StartsWith('-')) return null;   // parametrlər: hələ yoxdur

        var commands = PowerShellAnalyzer.Commands();
        if (commands.IsCompleted && commands.Result is { } known)
            items.AddRange(known.Select(c => new CompletionItem(c, ItemKind.Method, c.Contains('-') ? 0 : 2, () => "PowerShell əmri")));
        items.AddRange(LexerMore.PsKeywords.Select(k => new CompletionItem(k, ItemKind.Keyword, 1, () => "açar söz")));
        return new(start, items.DistinctBy(i => i.Label.ToLowerInvariant()).ToList());
    }
}
