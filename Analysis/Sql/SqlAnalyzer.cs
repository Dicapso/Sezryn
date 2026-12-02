using System.Text.RegularExpressions;

namespace Sezryn.Analysis.Sql;

/// <summary>
/// Oflayn: açar söz yazı səhvləri, = NULL, "mətn", vergül. Sxem varsa: cədvəl və sütun adları.
/// Qoşulubsa: server sorğunu icra etmədən kompilyasiya edir (SqlSession.Validate).
/// </summary>
public static class SqlAnalyzer
{
    // ifadənin başında və ya bəndin yerində gələn sözlər: yazı səhvi ən çox bunlarda olur
    static readonly string[] Clauses =
    {
        "SELECT", "FROM", "WHERE", "INSERT", "INTO", "UPDATE", "DELETE", "SET", "VALUES", "JOIN", "INNER", "LEFT", "RIGHT", "OUTER", "CROSS",
        "GROUP", "ORDER", "HAVING", "UNION", "EXCEPT", "INTERSECT", "CREATE", "ALTER", "DROP", "TABLE", "VIEW", "PROCEDURE", "FUNCTION",
        "DECLARE", "BEGIN", "END", "EXEC", "EXECUTE", "RETURN", "WHILE", "TRUNCATE", "MERGE", "PRINT", "DISTINCT", "BETWEEN", "EXISTS",
        "TRANSACTION", "COMMIT", "ROLLBACK", "INDEX", "PRIMARY", "FOREIGN", "REFERENCES", "DEFAULT", "CONSTRAINT", "NULL", "WHEN", "THEN",
        "ELSE", "CASE", "LIKE", "TOP", "OFFSET", "FETCH",
    };

    static readonly HashSet<string> Starters = new(StringComparer.OrdinalIgnoreCase)
    { "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "ALTER", "DROP", "DECLARE", "SET", "EXEC", "EXECUTE", "WITH", "MERGE", "TRUNCATE", "BEGIN", "IF", "WHILE", "PRINT", "RETURN", "USE", "GO", "END", "COMMIT", "ROLLBACK" };

    /// <summary>Bu sözlərdən sonra cədvəl adı gəlir.</summary>
    static readonly HashSet<string> TableAfter = new(StringComparer.OrdinalIgnoreCase) { "FROM", "JOIN", "UPDATE", "INTO", "MERGE", "USING" };

    public static async Task<List<Problem>> Analyze(string text, SqlSession? session, CancellationToken ct)
    {
        var found = Offline(text, session?.Schema);
        if (session == null) return found;
        try
        {
            var errors = await session.Validate(text, ct);
            if (errors != null) found.AddRange(FromServer(text, errors, session.Schema, found));
        }
        catch (Microsoft.Data.SqlClient.SqlException e)
        {
            found.Add(new(0, 0, Severity.Warning, "Serverdə yoxlama alınmadı: " + e.Message, new()));
        }
        catch (InvalidOperationException e)
        {
            found.Add(new(0, 0, Severity.Warning, "Serverdə yoxlama alınmadı: " + e.Message, new()));
        }
        return found;
    }

    public static List<Problem> Offline(string text, SqlSchema? schema)
    {
        var found = new List<Problem>();
        var all = Lexer.Scan(text, Lang.Sql);
        var tokens = all.Where(t => t.Kind != Kind.Comment).ToList();
        string V(int i) => text.Substring(tokens[i].Start, tokens[i].Length);
        bool Sym(int i, string s) => i >= 0 && i < tokens.Count && tokens[i].Kind == Kind.Symbol && V(i) == s;

        // fayldakı yazı üslubu: açar sözlər böyük hərfləmi?
        var keywords = tokens.Where(t => t.Kind == Kind.Keyword).Select(t => text.Substring(t.Start, t.Length)).ToList();
        var upperStyle = keywords.Count == 0 || keywords.Count(k => k == k.ToUpperInvariant()) * 2 >= keywords.Count;
        var defined = Defined(text, tokens);

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var value = V(i);

            if (t.Kind == Kind.Comment) continue;
            if (t.Kind == Kind.Comment || (t.Kind == Kind.String && value.Length > 0 && Unclosed(value)))
            {
                found.Add(new(t.Start, Math.Min(t.Length, 1), Severity.Error, "Dırnaq bağlanmayıb", new()));
                continue;
            }

            // "Users WHRE" ləqəb kimi görünür; ləqəb isə adətən bir neçə dəfə işlənir
            var once = tokens.Count(x => x.Length == t.Length && string.Compare(text, x.Start, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0) == 1;
            if (t.Kind == Kind.Word && value.Length >= 3 && char.IsLetter(value[0]) && (!defined.Contains(value) || once && value == value.ToUpperInvariant() && upperStyle) && schema?.Objects.Any(o =>
                    o.Name.Equals(value, StringComparison.OrdinalIgnoreCase) || o.Columns.Any(c => c.Name.Equals(value, StringComparison.OrdinalIgnoreCase))) != true)
            {
                var previous = i > 0 ? V(i - 1) : ";";
                var atStart = i == 0 || previous == ";" || previous == ")" && LineStart(text, t.Start) || Starters.Contains(previous) && previous.Equals("BEGIN", StringComparison.OrdinalIgnoreCase);
                var matchesStyle = upperStyle ? value == value.ToUpperInvariant() : value == value.ToLowerInvariant();
                var options = Similar.Best(value.ToUpperInvariant(), atStart ? Starters : Clauses, 2);
                if (options.Count > 0 && (atStart || matchesStyle) && !Sym(i - 1, ".") && !Sym(i + 1, "."))
                {
                    var style = options.Select(o => upperStyle ? o : o.ToLowerInvariant()).ToList();
                    found.Add(new(t.Start, t.Length, atStart || value.Length >= 4 ? Severity.Error : Severity.Warning, $"“{value}” açar sözü səhv yazılıb",
                        style.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(t.Start, t.Length, o) }, style.Count == 1)).ToList()));
                    continue;
                }
            }

            if (t.Kind == Kind.Symbol)
            {
                if (value == "=" && Sym(i + 1, "=") && tokens[i + 1].Start == t.Start + 1)
                    found.Add(new(t.Start, 2, Severity.Error, "SQL-də müqayisə tək = ilə yazılır", new() { new Fix("“=” ilə əvəz et", new[] { new Edit(t.Start, 2, "=") }) }));
                else if (value == "&" && Sym(i + 1, "&") && tokens[i + 1].Start == t.Start + 1)
                    found.Add(new(t.Start, 2, Severity.Error, "SQL-də “və” AND ilə yazılır", new() { new Fix("AND ilə əvəz et", new[] { new Edit(t.Start, 2, upperStyle ? "AND" : "and") }) }));
                else if (value == "=" && i + 1 < tokens.Count && V(i + 1).Equals("NULL", StringComparison.OrdinalIgnoreCase) && !(i > 0 && V(i - 1).Equals("SET", StringComparison.OrdinalIgnoreCase)) && !InSetList(tokens, text, i))
                {
                    var before = i > 0 && V(i - 1) == "!" ? 1 : 0;
                    var replacement = before == 1 ? "IS NOT" : "IS";
                    var span = tokens[i].Start - before;
                    found.Add(new(span, tokens[i].Start + 1 - span, Severity.Warning, "“= NULL” heç vaxt doğru olmur, “IS NULL” yazılmalıdır",
                        new() { new Fix($"“{replacement} NULL” yaz", new[] { new Edit(span, tokens[i].Start + 1 - span, upperStyle ? replacement : replacement.ToLowerInvariant()) }) }));
                }
                else if (value == "," && i + 1 < tokens.Count && (V(i + 1).Equals("FROM", StringComparison.OrdinalIgnoreCase) || Sym(i + 1, ")")))
                    found.Add(new(t.Start, 1, Severity.Error, "Bu vergül artıqdır", new() { new Fix("Vergülü sil", new[] { new Edit(t.Start, 1, "") }) }));
            }

            // WHERE x = "Bakı": T-SQL-də "..." ad deməkdir, mətn tək dırnaqla
            if (t.Kind == Kind.Word && value.StartsWith('"') && value.EndsWith('"') && value.Length > 1 && i > 0 && tokens[i - 1].Kind == Kind.Symbol
                && V(i - 1) is "=" or "<>" or ">" or "<" && !(schema?.Objects.Any(o => o.Columns.Any(c => c.Name.Equals(value.Trim('"'), StringComparison.OrdinalIgnoreCase))) ?? false))
            {
                var inner = value[1..^1].Replace("\"\"", "\"").Replace("'", "''");
                found.Add(new(t.Start, t.Length, Severity.Warning, "Mətn tək dırnaqla yazılır: \"...\" sütun adı kimi oxunur",
                    new() { new Fix($"'{inner}' yaz", new[] { new Edit(t.Start, t.Length, $"'{inner}'") }, false) }));
            }
        }

        if (schema != null) found.AddRange(SchemaNames(text, tokens, schema, defined));
        return found;
    }

    static bool Unclosed(string value) => value[^1] != '\'' || value.Length == 1 || value is "N'";

    static bool LineStart(string text, int at)
    {
        for (var i = at - 1; i >= 0 && text[i] != '\n'; i--) if (!char.IsWhiteSpace(text[i])) return false;
        return true;
    }

    /// <summary>UPDATE ... SET a = NULL: təyindir, müqayisə yox.</summary>
    static bool InSetList(List<Token> tokens, string text, int at)
    {
        for (var i = at - 1; i >= 0; i--)
        {
            var word = text.Substring(tokens[i].Start, tokens[i].Length).ToUpperInvariant();
            if (word == "SET") return true;
            if (word is "WHERE" or "ON" or "AND" or "OR" or "WHEN" or "IF" or "SELECT" or "HAVING" or ";" or "CASE") return false;
        }
        return false;
    }

    /// <summary>Faylda yaradılan cədvəl, CTE, ləqəb və dəyişənlər: sxemdə olmasa da mövcuddur.</summary>
    static HashSet<string> Defined(string text, List<Token> tokens)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            var word = text.Substring(tokens[i].Start, tokens[i].Length);
            var next = Unquote(text.Substring(tokens[i + 1].Start, tokens[i + 1].Length));
            if (word.Equals("AS", StringComparison.OrdinalIgnoreCase) || word.Equals("TABLE", StringComparison.OrdinalIgnoreCase)
                || word.Equals("VIEW", StringComparison.OrdinalIgnoreCase) || word.Equals("PROCEDURE", StringComparison.OrdinalIgnoreCase)
                || word.Equals("PROC", StringComparison.OrdinalIgnoreCase) || word.Equals("FUNCTION", StringComparison.OrdinalIgnoreCase)
                || word.Equals("WITH", StringComparison.OrdinalIgnoreCase) || word == ",")
                names.Add(next);
            // FROM dbo.Users u: ləqəb
            if (tokens[i].Kind == Kind.Word && tokens[i + 1].Kind == Kind.Word) names.Add(next);
        }
        // CTE: WITH x AS (...), y AS (...)
        foreach (Match m in Regex.Matches(text, @"(\w+)\s+AS\s*\(", RegexOptions.IgnoreCase)) names.Add(m.Groups[1].Value);
        return names;
    }

    static string Unquote(string name) => name.Length > 1 && name[0] is '[' or '"' ? name[1..^1].Replace("]]", "]").Replace("\"\"", "\"") : name;

    record Reference(int Start, int Length, string? Schema, string Name);

    /// <summary>FROM, JOIN, UPDATE və INTO-dan sonra gələn ad sxemdə yoxdursa.</summary>
    static IEnumerable<Problem> SchemaNames(string text, List<Token> tokens, SqlSchema schema, HashSet<string> defined)
    {
        string V(int i) => text.Substring(tokens[i].Start, tokens[i].Length);
        var aliases = new Dictionary<string, SqlObject>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<Problem>();

        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (!TableAfter.Contains(V(i))) continue;
            var reference = Name(text, tokens, i + 1, out var next);
            if (reference == null || reference.Name.StartsWith('#') || reference.Name.StartsWith('@') || defined.Contains(reference.Name)) continue;
            if (reference.Schema != null && reference.Schema.ToLowerInvariant() is "sys" or "information_schema") continue;
            if (reference.Schema == null && (reference.Name.StartsWith("sys", StringComparison.OrdinalIgnoreCase) || reference.Name.StartsWith("fn_", StringComparison.OrdinalIgnoreCase))) continue;
            // üç hissəli ad başqa bazadır: yoxlamırıq
            if (next < tokens.Count && V(next) == "(") continue;

            var match = schema.Find(reference.Name, reference.Schema).FirstOrDefault(o => o.IsTable);
            if (match != null)
            {
                aliases[reference.Name] = match;
                if (next < tokens.Count && tokens[next].Kind == Kind.Word && !TableAfter.Contains(V(next))) aliases[Unquote(V(next))] = match;
                else if (next + 1 < tokens.Count && V(next).Equals("AS", StringComparison.OrdinalIgnoreCase)) aliases[Unquote(V(next + 1))] = match;
                continue;
            }
            var pool = schema.Objects.Where(o => o.IsTable && (reference.Schema == null || o.Schema.Equals(reference.Schema, StringComparison.OrdinalIgnoreCase))).Select(o => o.Name);
            var options = Similar.Best(reference.Name, pool, 3);
            problems.Add(new(reference.Start, reference.Length, options.Count > 0 ? Severity.Error : Severity.Warning,
                $"“{reference.Name}” cədvəli bazada yoxdur",
                options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(reference.Start, reference.Length, o) }, options.Count == 1)).ToList()));
        }

        // u.Adi: ləqəbin cədvəlində belə sütun yoxdur
        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            if (tokens[i].Kind != Kind.Word || V(i + 1) != "." || tokens[i + 2].Kind is not (Kind.Word or Kind.Keyword)) continue;
            if (i > 0 && V(i - 1) == ".") continue;
            if (!aliases.TryGetValue(Unquote(V(i)), out var table)) continue;
            var column = Unquote(V(i + 2));
            if (column == "*" || table.Columns.Any(c => c.Name.Equals(column, StringComparison.OrdinalIgnoreCase))) continue;
            var options = Similar.Best(column, table.Columns.Select(c => c.Name), 3);
            var t = tokens[i + 2];
            problems.Add(new(t.Start, t.Length, Severity.Error, $"“{table.Name}” cədvəlində “{column}” sütunu yoxdur",
                options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(t.Start, t.Length, o) }, options.Count == 1)).ToList()));
        }
        return problems;
    }

    /// <summary>[dbo].[Users] və ya dbo.Users və ya Users.</summary>
    static Reference? Name(string text, List<Token> tokens, int at, out int next)
    {
        next = at;
        string V(int i) => text.Substring(tokens[i].Start, tokens[i].Length);
        var parts = new List<int>();
        while (next < tokens.Count && tokens[next].Kind is Kind.Word or Kind.Keyword)
        {
            if (tokens[next].Kind == Kind.Keyword && parts.Count == 0) return null;
            parts.Add(next++);
            if (next < tokens.Count && V(next) == "." && tokens[next].Start == tokens[next - 1].Start + tokens[next - 1].Length) next++;
            else break;
        }
        if (parts.Count is 0 or > 2) return null;
        var last = tokens[parts[^1]];
        var raw = V(parts[^1]);
        var quoted = raw[0] is '[' or '"';
        return new(quoted ? last.Start + 1 : last.Start, quoted ? last.Length - 2 : last.Length,
            parts.Count == 2 ? Unquote(V(parts[0])) : null, Unquote(raw));
    }

    /// <summary>Serverin kompilyator xətaları: sətir nömrəsi və adı mətndən tapılır.</summary>
    static IEnumerable<Problem> FromServer(string text, List<SqlServerError> errors, SqlSchema? schema, List<Problem> already)
    {
        var lines = text.Split('\n');
        var offsets = new int[lines.Length + 1];
        for (var i = 0; i < lines.Length; i++) offsets[i + 1] = offsets[i] + lines[i].Length + 1;

        foreach (var e in errors)
        {
            var line = Math.Clamp(e.Line, 1, lines.Length);
            int start = offsets[line - 1], length = lines[line - 1].TrimEnd('\r').Length;
            var name = Regex.Match(e.Message, "'([^']+)'");
            var fixes = new List<Fix>();
            if (name.Success)
            {
                var word = name.Groups[1].Value;
                var at = lines[line - 1].IndexOf(word, StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    start += at;
                    length = word.Length;
                    // 207: sütun adı
                    if (e.Number == 207 && schema != null)
                    {
                        var columns = schema.Objects.SelectMany(o => o.Columns.Select(c => c.Name)).Distinct();
                        var options = Similar.Best(word, columns, 3);
                        fixes.AddRange(options.Select(o => new Fix($"“{o}” ilə əvəz et", new[] { new Edit(start, length, o) }, false)));
                    }
                }
            }
            // eyni yeri oflayn yoxlama artıq göstəribsə təkrarlamırıq
            if (already.Any(p => p.Start <= start && start < p.Start + Math.Max(1, p.Length))) continue;
            yield return new(start, Math.Max(1, length), Severity.Error, $"Server: {e.Message} (Msg {e.Number})", fixes);
        }
    }

    /// <summary>İcradan əvvəl soruşulmalı əməliyyatlar.</summary>
    public static List<string> Risks(string text)
    {
        var risks = new List<string>();
        var tokens = Lexer.Scan(text, Lang.Sql).Where(t => t.Kind is not (Kind.Comment or Kind.String)).ToList();
        string V(int i) => text.Substring(tokens[i].Start, tokens[i].Length).ToUpperInvariant();
        for (var i = 0; i < tokens.Count; i++)
        {
            var word = V(i);
            if (word is "DELETE" or "UPDATE" && !(i > 0 && V(i - 1) is "ON" or "FOR" or "AFTER" or "INSTEAD" or "OF" or ","))
            {
                // ifadənin sonuna qədər WHERE varmı
                var end = i + 1;
                while (end < tokens.Count && !(V(end) is ";" or "GO" || (Starters.Contains(V(end)) && V(end) != "SET" && end > i + 1))) end++;
                var where = Enumerable.Range(i + 1, end - i - 1).Any(j => V(j) is "WHERE" or "CURRENT");
                if (!where) risks.Add($"{word} WHERE-siz: cədvəlin bütün sətirlərinə təsir edəcək");
            }
            else if (word is "DROP" or "TRUNCATE" or "ALTER") risks.Add($"{word} {(i + 1 < tokens.Count ? V(i + 1) : "")}".Trim());
        }
        return risks.Distinct().ToList();
    }
}
