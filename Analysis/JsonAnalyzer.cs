using System.Text.Json;

namespace Sezryn.Analysis;

public static class JsonAnalyzer
{
    public static List<Problem> Analyze(string text)
    {
        var result = new List<Problem>();
        var all = Lexer.Scan(text, Lang.Json);
        var tokens = all.Where(t => t.Kind != Kind.Comment).ToList();
        string Value(Token t) => text.Substring(t.Start, t.Length);
        void Add(Token t, string message, string title, Edit edit, bool safe = true) =>
            result.Add(new(t.Start, t.Length, Severity.Error, message, new() { new(title, new[] { edit }, safe) }));

        foreach (var t in all.Where(t => t.Kind == Kind.Comment))
            Add(t, "JSON-da şərh olmur", "Şərhi sil", new(t.Start, t.Length, ""), false);

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var v = Value(t);
            var next = i + 1 < tokens.Count ? Value(tokens[i + 1]) : "";

            if (v == "," && next is "}" or "]") Add(t, "Sondakı vergül artıqdır", "Vergülü sil", new(t.Start, 1, ""));
            else if (t.Kind == Kind.String && v.Length > 1 && v[0] == '\'' && v[^1] == '\'')
                Add(t, "JSON yalnız cüt dırnaq qəbul edir", "Cüt dırnaqla yaz", new(t.Start, t.Length, JsonSerializer.Serialize(v[1..^1])));
            else if (t.Kind == Kind.Word)
            {
                var literal = next == ":" ? null
                    : v switch { "None" or "nil" or "undefined" => "null", _ => Similar.Best(v, new[] { "true", "false", "null" }, 1).FirstOrDefault() };
                Add(t, $"“{v}” JSON-da belə yazılmır", literal != null ? $"“{literal}” ilə əvəz et" : "Dırnağa al", new(t.Start, t.Length, literal ?? $"\"{v}\""));
            }

            var ends = t.Kind is Kind.String or Kind.Number or Kind.Word or Kind.Keyword || v is "}" or "]";
            if (ends && i + 1 < tokens.Count && (tokens[i + 1].Kind is not Kind.Symbol || next is "{" or "["))
                result.Add(new(t.Start, t.Length, Severity.Error, "Vergül çatışmır",
                    new() { new("Vergül əlavə et", new Edit[] { new(t.Start + t.Length, 0, ",") }) }));
        }
        if (result.Count > 0 || text.Trim().Length == 0) return result;

        try { JsonDocument.Parse(text).Dispose(); }
        catch (JsonException e)
        {
            // BytePositionInLine baytladır, kiçik fərq qəbul olunur
            var at = 0;
            for (var line = 0; line < (e.LineNumber ?? 0); line++) at = text.IndexOf('\n', at) + 1;
            at = Math.Clamp(at + (int)(e.BytePositionInLine ?? 0), 0, Math.Max(0, text.Length - 1));
            result.Add(new(at, 1, Severity.Error, "JSON quruluşu səhvdir: " + e.Message.Split(" Path:")[0], new()));
        }
        return result;
    }
}
