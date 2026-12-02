namespace Sezryn.Analysis;

/// <summary>Gözlə seçilməyən səhv simvollar və mötərizə uyğunsuzluqları.</summary>
public static class SymbolChecker
{
    static readonly Dictionary<char, string> Wrong = new()
    {
        ['“'] = "\"", ['”'] = "\"", ['„'] = "\"", ['«'] = "\"", ['»'] = "\"",
        ['‘'] = "'", ['’'] = "'", ['–'] = "-", ['—'] = "-", ['−'] = "-",
        ['×'] = "*", ['÷'] = "/", ['≤'] = "<=", ['≥'] = ">=", ['≠'] = "!=",
        ['…'] = "...", [';'] = ";", [' '] = " ", ['​'] = "", ['﻿'] = "",
    };
    const string Cyrillic = "аеорсухіАВЕКМНОРСТХІ";
    const string Latin    = "aeopcyxiABEKMHOPCTXI";

    public static List<Problem> Check(string text, Lang lang)
    {
        var tokens = Lexer.Scan(text, lang);
        var found = Quotes.Check(text, lang, tokens);
        // bağlanmamış dırnaqdan sonrakı hər şey yanlış oxunur
        if (found.Count > 0) return found;

        var skipUntil = 0;
        foreach (var t in tokens)
        {
            if (t.Start < skipUntil || t.Kind is Kind.String or Kind.Comment or Kind.Text) continue;
            var value = text.Substring(t.Start, t.Length);

            // SQL-də [Ünvan] və "Ad" kimi ad yazılışı sərbəstdir
            if (t.Kind is Kind.Word or Kind.Keyword && value[0] is not ('[' or '"') && value.Any(c => Cyrillic.Contains(c)))
            {
                var latin = string.Concat(value.Select(c => Cyrillic.Contains(c) ? Latin[Cyrillic.IndexOf(c)] : c));
                // tam kiril söz qanuni addır, yalnız qarışıq sözü göstəririk
                if (value.Any(c => c < 128 && char.IsLetter(c)) && latin.All(c => c < 128))
                    found.Add(Make(t.Start, t.Length, $"“{value}” sözündə latın hərfinə oxşayan kiril hərfi var", latin, $"Latın hərfləri ilə yaz: {latin}"));
                continue;
            }
            if (t.Kind != Kind.Symbol) continue;

            var c0 = value[0];
            var close = c0 switch { '“' or '„' => "”“\"", '«' => "»", '‘' => "’'", _ => "" };
            if (close.Length > 0)
            {
                var eol = text.IndexOf('\n', t.Start);
                if (eol < 0) eol = text.Length;
                var end = text.IndexOfAny(close.ToCharArray(), t.Start + 1, eol - t.Start - 1);
                if (end > 0)
                {
                    var q = Wrong[c0];
                    found.Add(new(t.Start, end - t.Start + 1, Severity.Error, "Mətn dırnağı kodda işləmir",
                        new() { new($"{q} dırnağına dəyiş", new Edit[] { new(t.Start, 1, q), new(end, 1, q) }) }));
                    skipUntil = end + 1;
                    continue;
                }
            }
            string? good = Wrong.TryGetValue(c0, out var mapped) ? mapped
                : c0 is >= '！' and <= '～' ? ((char)(c0 - 0xFEE0)).ToString() : null;
            if (good != null)
                found.Add(Make(t.Start, 1, $"Səhv simvol: “{c0}” (U+{(int)c0:X4})", good, good.Trim().Length == 0 ? "Gizli simvolu təmizlə" : $"“{good}” ilə əvəz et"));
        }
        if (found.Count == 0 && !Languages.IsMarkup(lang) && !text.Split('\n').Any(line => line.Length > 1000)) CheckBrackets(text, tokens, found, lang);
        return found;
    }

    static void CheckBrackets(string text, List<Token> tokens, List<Problem> found, Lang lang)
    {
        const string open = "([{", shut = ")]}";
        var stack = new List<int>();
        foreach (var t in tokens.Where(t => t.Kind == Kind.Symbol))
        {
            var c = text[t.Start];
            if (open.Contains(c)) stack.Add(t.Start);
            else if (shut.Contains(c))
            {
                if (stack.Count == 0)
                {
                    found.Add(Make(t.Start, 1, $"Artıq “{c}”: açılanı yoxdur", "", $"“{c}” simvolunu sil", false));
                    return;
                }
                var want = shut[open.IndexOf(text[stack[^1]])];
                if (c != want)
                {
                    // aşağıda uyğun açılan varsa, aradakı bağlanmayıb; yoxdursa simvol səhvdir
                    var missing = stack.Any(p => shut[open.IndexOf(text[p])] == c);
                    found.Add(missing
                        ? new(t.Start, 1, Severity.Error, $"“{want}” çatışmır", new() { new($"“{want}” əlavə et", new Edit[] { new(t.Start, 0, want.ToString()) }, false) })
                        : Make(t.Start, 1, $"“{want}” olmalıdır, “{c}” yazılıb", want.ToString(), $"“{want}” ilə əvəz et"));
                    return;
                }
                stack.RemoveAt(stack.Count - 1);
            }
        }
        if (stack.Count == 0) return;

        var last = stack[^1];
        var needed = shut[open.IndexOf(text[last])].ToString();
        int at;
        if (needed == "}") { at = text.Length; needed = text.EndsWith('\n') ? "}" : "\r\n}"; }
        else
        {
            var eol = text.IndexOfAny(new[] { '\r', '\n' }, last);
            if (eol < 0) eol = text.Length;
            var tail = tokens.LastOrDefault(t => t.Start >= last && t.Start < eol && t.Kind != Kind.Comment)!;
            at = text[tail.Start] is ';' or ':' or '{' && tail.Start != last ? tail.Start : tail.Start + tail.Length;
            if (lang == Lang.Sql && tokens.FirstOrDefault(t => t.Start > last && t.Start < eol && t.Kind == Kind.Keyword
                    && text.Substring(t.Start, t.Length).ToUpperInvariant() is "FROM" or "WHERE" or "GROUP" or "ORDER" or "JOIN" or "AS" or "UNION" or "HAVING") is { } clause)
            {
                at = clause.Start;
                while (at > last + 1 && char.IsWhiteSpace(text[at - 1])) at--;
            }
        }
        found.Add(new(last, 1, Severity.Error, $"“{text[last]}” bağlanmayıb",
            new() { new($"“{needed.Trim()}” əlavə et", new Edit[] { new(at, 0, needed) }, false) }));
    }

    static Problem Make(int start, int length, string message, string good, string title, bool safe = true) =>
        new(start, length, Severity.Error, message, new() { new(title, new Edit[] { new(start, length, good) }, safe) });
}
