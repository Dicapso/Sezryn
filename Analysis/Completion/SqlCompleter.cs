using Sezryn.Analysis.Sql;

namespace Sezryn.Analysis.Completion;

static class SqlCompleter
{
    static readonly string[] Functions =
    {
        "COUNT", "SUM", "AVG", "MIN", "MAX", "GETDATE", "GETUTCDATE", "SYSDATETIME", "DATEADD", "DATEDIFF", "DATEPART", "DATENAME", "EOMONTH",
        "FORMAT", "CAST", "CONVERT", "TRY_CAST", "TRY_CONVERT", "ISNULL", "COALESCE", "NULLIF", "IIF", "LEN", "DATALENGTH", "SUBSTRING", "LEFT",
        "RIGHT", "LTRIM", "RTRIM", "TRIM", "UPPER", "LOWER", "REPLACE", "CHARINDEX", "PATINDEX", "CONCAT", "CONCAT_WS", "STRING_AGG",
        "STRING_SPLIT", "STUFF", "ROUND", "FLOOR", "CEILING", "ABS", "NEWID", "ROW_NUMBER", "RANK", "DENSE_RANK", "NTILE", "LAG", "LEAD",
        "FIRST_VALUE", "LAST_VALUE", "OBJECT_ID", "DB_NAME", "SCOPE_IDENTITY", "@@ROWCOUNT", "@@IDENTITY", "@@ERROR", "@@TRANCOUNT",
        "ERROR_MESSAGE", "ERROR_NUMBER", "ERROR_LINE", "JSON_VALUE", "JSON_QUERY", "OPENJSON", "ISJSON",
    };

    public static CompletionList? Complete(string text, int start, int caret, bool explicitly, SqlSession? session)
    {
        if (Completer.InsideLiteral(text, Lang.Sql, caret) is { Kind: Kind.Comment or Kind.String }) return null;
        var schema = session?.Schema;
        var tokens = Lexer.Scan(text, Lang.Sql);
        var upper = tokens.Where(t => t.Kind == Kind.Keyword).Select(t => text.Substring(t.Start, t.Length)).DefaultIfEmpty("SELECT")
            .Count(k => k == k.ToUpperInvariant()) * 2 >= tokens.Count(t => t.Kind == Kind.Keyword);
        // yazılan söz kiçik hərflədirsə açar sözlər də elə
        var word = text[start..caret];
        if (word.Any(char.IsLetter) && word.Where(char.IsLetter).All(char.IsLower)) upper = false;
        var items = new List<CompletionItem>();

        // a.| : ləqəb və ya cədvəlin sütunları, sxemin cədvəlləri
        if (start > 0 && text[start - 1] == '.')
        {
            var owner = Previous(text, start - 1);
            if (schema == null || owner.Length == 0) return null;
            var table = Resolve(text, tokens, owner, schema);
            if (table != null)
                items.AddRange(table.Columns.Select(c => new CompletionItem(c.Name, ItemKind.Field, 0, () => $"{table.Name}.{c.Name}  {c.Type}{(c.Nullable ? " NULL" : " NOT NULL")}")));
            items.AddRange(schema.Objects.Where(o => o.Schema.Equals(owner, StringComparison.OrdinalIgnoreCase))
                .Select(o => new CompletionItem(o.Name, o.IsTable ? ItemKind.Type : ItemKind.Method, 0, () => $"{o.Schema}.{o.Name}  ({o.Kind})")));
            return items.Count == 0 ? null : new(start, items);
        }

        var typed = text[start..caret];
        if (typed.StartsWith('@'))
        {
            foreach (var t in tokens.Where(t => t.Kind == Kind.Word && text[t.Start] == '@' && t.Start != start))
                items.Add(new(text.Substring(t.Start, t.Length), ItemKind.Variable, 0, () => "bu fayldakı dəyişən"));
            items.AddRange(Functions.Where(f => f.StartsWith("@@")).Select(f => new CompletionItem(f, ItemKind.Method, 1, () => "sistem funksiyası")));
            return new(start, items.DistinctBy(i => i.Label.ToLowerInvariant()).ToList());
        }

        var previous = Previous(text, start).ToUpperInvariant();
        var wantsTable = previous is "FROM" or "JOIN" or "UPDATE" or "INTO" or "TABLE" or "EXEC" or "EXECUTE";

        if (schema != null)
        {
            foreach (var o in schema.Objects)
            {
                if (wantsTable && previous is "EXEC" or "EXECUTE" != (o.Type == "P")) continue;
                var label = o.Schema.Equals("dbo", StringComparison.OrdinalIgnoreCase) ? o.Name : $"{o.Schema}.{o.Name}";
                items.Add(new(label, o.IsTable ? ItemKind.Type : ItemKind.Method, wantsTable ? 0 : 2, () => $"{o.Schema}.{o.Name}  ({o.Kind}, {o.Columns.Count} sütun)"));
            }
            if (!wantsTable)
            {
                // ifadədə işlənən cədvəllərin sütunları birinci
                var used = UsedTables(text, tokens, schema);
                foreach (var table in used)
                    items.AddRange(table.Columns.Select(c => new CompletionItem(c.Name, ItemKind.Field, 0, () => $"{table.Name}.{c.Name}  {c.Type}")));
            }
        }
        if (wantsTable && items.Count > 0) return new(start, items.DistinctBy(i => i.Label).ToList());

        items.AddRange(LexerMore.SqlKeywords.Select(k => new CompletionItem(upper ? k : k.ToLowerInvariant(), ItemKind.Keyword, 1, () => "açar söz")));
        items.AddRange(LexerMore.SqlTypes.Select(k => new CompletionItem(upper ? k : k.ToLowerInvariant(), ItemKind.Type, 3, () => "verilənlər tipi")));
        items.AddRange(Functions.Where(f => !f.StartsWith("@@")).Select(f => new CompletionItem(upper ? f : f.ToLowerInvariant(), ItemKind.Method, 2, () => "funksiya")));
        return new(start, items.DistinctBy(i => i.Label).ToList());
    }

    static string Previous(string text, int at)
    {
        var end = at;
        while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
        var start = end;
        while (start > 0 && (Completer.IsWord(text[start - 1], Lang.Sql) || text[start - 1] is '[' or ']')) start--;
        return text[start..end].Trim('[', ']');
    }

    /// <summary>"u" ləqəbi, "Users" adı və ya "dbo" sxemi.</summary>
    static SqlObject? Resolve(string text, List<Token> tokens, string owner, SqlSchema schema)
    {
        var direct = schema.Find(owner, null).FirstOrDefault(o => o.IsTable);
        if (direct != null) return direct;
        for (var i = 1; i < tokens.Count; i++)
        {
            var word = text.Substring(tokens[i].Start, tokens[i].Length).Trim('[', ']');
            if (!word.Equals(owner, StringComparison.OrdinalIgnoreCase)) continue;
            // "Users u" və ya "Users AS u"
            var j = i - 1;
            if (text.Substring(tokens[j].Start, tokens[j].Length).Equals("AS", StringComparison.OrdinalIgnoreCase) && j > 0) j--;
            var table = text.Substring(tokens[j].Start, tokens[j].Length).Trim('[', ']');
            var found = schema.Find(table, null).FirstOrDefault(o => o.IsTable);
            if (found != null) return found;
        }
        return null;
    }

    static IEnumerable<SqlObject> UsedTables(string text, List<Token> tokens, SqlSchema schema) =>
        tokens.Where(t => t.Kind == Kind.Word)
            .Select(t => text.Substring(t.Start, t.Length).Trim('[', ']'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(w => schema.Find(w, null).Where(o => o.IsTable))
            .Distinct();
}
