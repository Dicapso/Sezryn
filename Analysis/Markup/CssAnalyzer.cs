namespace Sezryn.Analysis.Markup;

/// <summary>Xüsusiyyət adları, unudulmuş ":" və ";", rəng kodları, ölçü vahidləri, @-qaydalar.</summary>
static class CssAnalyzer
{
    public static List<Problem> Analyze(string text) => Analyze(text, 0, text.Length);

    /// <summary>[from, to) aralığı: HTML-in style teqi üçün də.</summary>
    public static List<Problem> Analyze(string text, int from, int to)
    {
        var found = new List<Problem>();
        var tokens = LexerMore.Css(text, from, to).Where(t => t.Kind != Kind.Comment).ToList();
        string V(Token t) => text.Substring(t.Start, t.Length);
        bool Is(int i, char c) => i >= 0 && i < tokens.Count && tokens[i].Kind == Kind.Symbol && text[tokens[i].Start] == c;
        var depth = 0;

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var value = V(t);
            if (Is(i, '{')) { depth++; continue; }
            if (Is(i, '}')) { depth = Math.Max(0, depth - 1); continue; }

            if (t.Kind == Kind.Keyword && value.StartsWith('@'))
            {
                if (!WebData.AtRules.Contains(value) && !value.StartsWith("@-"))
                    Suggest(found, t, value, WebData.AtRules, $"“{value}” CSS qaydası deyil", Severity.Error);
                continue;
            }

            // bəyannamə: blok daxilində, ";" və ya "{"-dan sonra gələn ilk söz
            var declarationStart = depth > 0 && (Is(i - 1, ';') || Is(i - 1, '{')) && t.Kind is Kind.Keyword or Kind.Word;
            if (declarationStart && !value.StartsWith("--"))
            {
                var name = value.ToLowerInvariant();
                var nested = Is(i + 1, '{') || Is(i + 1, ',') || Is(i + 1, '.') || Is(i + 1, '#') || Is(i + 1, '>') || Is(i + 1, '&');
                if (t.Kind == Kind.Word && !nested && i + 1 < tokens.Count && tokens[i + 1].Kind is Kind.Word or Kind.Number && Line(text, tokens[i + 1].Start) == Line(text, t.Start)
                    && WebData.CssProperties.Contains(name))
                {
                    found.Add(new(t.Start, t.Length, Severity.Error, $"“{value}” xüsusiyyətindən sonra “:” çatışmır",
                        new() { new Fix("“:” əlavə et", new[] { new Edit(t.Start + t.Length, 0, ":") }) }));
                }
                else if (t.Kind == Kind.Keyword && !name.StartsWith('-') && !WebData.CssProperties.Contains(name))
                {
                    Suggest(found, t, value, WebData.CssProperties, $"“{value}” CSS xüsusiyyəti deyil", Severity.Error, Severity.Warning);
                }
            }

            // dəyər
            if (t.Kind == Kind.Number && value.StartsWith('#'))
            {
                var hex = value[1..];
                if (!(hex.Length is 3 or 4 or 6 or 8) || !hex.All(Uri.IsHexDigit))
                    found.Add(new(t.Start, t.Length, Severity.Error, $"“{value}” rəng kodu səhvdir: 3, 4, 6 və ya 8 onaltılıq rəqəm olmalıdır", new()));
            }
            // unicode-range: U+20AB onaltılıq koddur, ölçü vahidi deyil
            else if (t.Kind == Kind.Number && char.IsDigit(value[^1]) is false && depth > 0 && !value.StartsWith('#') && !(t.Start > 0 && text[t.Start - 1] is '#' or '+')
                     && !Property(text, tokens, i).Equals("unicode-range", StringComparison.OrdinalIgnoreCase))
            {
                var unit = new string(value.SkipWhile(c => char.IsDigit(c) || c is '.' or '-').ToArray());
                if (unit.Length > 0 && !WebData.Units.Contains(unit) && !unit.Contains('e'))
                {
                    var options = Similar.Best(unit.ToLowerInvariant(), WebData.Units, 2);
                    var at = t.Start + t.Length - unit.Length;
                    found.Add(new(at, unit.Length, Severity.Error, $"“{unit}” ölçü vahidi deyil",
                        options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(at, unit.Length, o) }, options.Count == 1)).ToList()));
                }
            }
            else if (t.Kind == Kind.Number && depth > 0 && value.All(c => char.IsDigit(c) || c == '.') && value != "0"
                     && i + 1 < tokens.Count && tokens[i + 1].Kind == Kind.Word && WebData.Units.Contains(V(tokens[i + 1])) && tokens[i + 1].Start == t.Start + t.Length + 1)
            {
                found.Add(new(t.Start, tokens[i + 1].Start + tokens[i + 1].Length - t.Start, Severity.Error, "Rəqəmlə vahid arasında boşluq olmamalıdır",
                    new() { new Fix("Boşluğu sil", new[] { new Edit(t.Start + t.Length, 1, "") }) }));
            }
        }

        MissingSemicolons(text, tokens, found);
        return found;
    }

    /// <summary>Sətir ";"-siz bitib növbəti sətir yeni xüsusiyyətlə başlayırsa, ikisi bir dəyərə birləşir.</summary>
    static void MissingSemicolons(string text, List<Token> tokens, List<Problem> found)
    {
        var depth = 0;
        var inValue = false;
        for (var i = 0; i < tokens.Count - 2; i++)
        {
            var c = tokens[i].Kind == Kind.Symbol ? text[tokens[i].Start] : '\0';
            if (c == '{') { depth++; inValue = false; continue; }
            if (c == '}') { depth--; inValue = false; continue; }
            if (c == ';') { inValue = false; continue; }
            if (c == ':' && depth > 0) { inValue = true; continue; }
            if (!inValue || depth <= 0) continue;

            var next = tokens[i + 1];
            if (next.Kind != Kind.Keyword || Line(text, next.Start) == Line(text, tokens[i].Start)) continue;
            var afterNext = tokens[i + 2];
            if (afterNext.Kind != Kind.Symbol || text[afterNext.Start] != ':') continue;
            var end = tokens[i].Start + tokens[i].Length;
            found.Add(new(tokens[i].Start, tokens[i].Length, Severity.Error, "“;” çatışmır: növbəti sətir bu dəyərə birləşir",
                new() { new Fix("“;” əlavə et", new[] { new Edit(end, 0, ";") }) }));
            inValue = false;
        }
    }

    static int Line(string text, int at) => Engine.LineAt(text, at);

    /// <summary>Dəyərin aid olduğu xüsusiyyət: geriyə ":"-a qədər.</summary>
    static string Property(string text, List<Token> tokens, int at)
    {
        for (var i = at - 1; i > 0; i--)
        {
            var c = tokens[i].Kind == Kind.Symbol ? text[tokens[i].Start] : '\0';
            if (c is ';' or '{' or '}') return "";
            if (c == ':') return text.Substring(tokens[i - 1].Start, tokens[i - 1].Length);
        }
        return "";
    }

    static void Suggest(List<Problem> found, Token t, string value, IEnumerable<string> pool, string message, Severity severity, Severity alone = Severity.Error)
    {
        var options = Similar.Best(value.ToLowerInvariant(), pool, 3);
        found.Add(new(t.Start, t.Length, options.Count > 0 ? severity : alone, message,
            options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(t.Start, t.Length, o) }, options.Count == 1)).ToList()));
    }
}
