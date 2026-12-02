namespace Sezryn.Analysis.Completion;

static class ScriptCompleter
{
    record Item(string Label, string Kind, string Detail, int Priority);

    public static async Task<CompletionList?> Complete(string text, Lang lang, int start, int caret, bool explicitly, CancellationToken ct)
    {
        if (start < caret && char.IsDigit(text[start])) return null;
        if (start > 1 && text[start - 1] == '.' && char.IsDigit(text[start - 2]))
        {
            // 3.| ədəddir, x2.| yox
            var word = Completer.WordStart(text, start - 1);
            if (char.IsDigit(text[word])) return null;
        }
        if (Completer.InsideLiteral(text, lang, caret) != null) return null;

        var end = caret;
        while (end < text.Length && Completer.IsWord(text[end])) end++;
        // yazılan sözün özü siyahıya düşməsin
        var without = text[..start] + text[end..];
        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;

        var request = new
        {
            text = without,
            code = ScriptAnalyzer.Mask(without, lang),
            before = text[lineStart..start],
            line = Engine.LineAt(text, start),
            explicitly,
        };
        var items = await ScriptAnalyzer.Invoke<List<Item>>(lang, lang == Lang.Python ? "complete.py" : "complete.js", request, ct);
        if (items == null || items.Count == 0) return null;

        var result = items.DistinctBy(i => i.Label).Select(i => new CompletionItem(i.Label, i.Kind switch
        {
            "keyword" => ItemKind.Keyword, "method" => ItemKind.Method, "type" => ItemKind.Type,
            "module" => ItemKind.Namespace, "member" => ItemKind.Property, "name" => ItemKind.Variable, _ => ItemKind.Word,
        }, i.Priority, () => i.Detail)).ToList();
        return new CompletionList(start, result);
    }
}
