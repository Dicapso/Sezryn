namespace Sezryn.Analysis.Completion;

public enum ItemKind { Word, Keyword, Method, Property, Field, Event, Type, Namespace, Variable }

/// <param name="Detail">Yalnız seçilən sətir üçün hesablanır.</param>
/// <param name="Namespace">Seçiləndə əlavə olunacaq using.</param>
public record CompletionItem(string Label, ItemKind Kind, int Priority, Func<string> Detail, string? Namespace = null)
{
    /// <summary>Faylda işlənən ad siyahıda yuxarı qalxır.</summary>
    public int Uses { get; set; }
    public string? Note => Namespace == null ? null : $"+ using {Namespace}";
}

public record CompletionList(int Start, List<CompletionItem> Items, int UsingAt = 0);

public static class Completer
{
    public static bool IsWord(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '$'
        || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark;

    public static int WordStart(string text, int at)
    {
        while (at > 0 && IsWord(text[at - 1])) at--;
        return at;
    }

    /// <summary>CSS və PowerShell-də "-", SQL-də "@" və "#" sözün hissəsidir.</summary>
    public static bool IsWord(char c, Lang lang) => lang switch
    {
        Lang.Css or Lang.Html or Lang.Xml => IsWord(c) && c != '$' || c is '-',
        Lang.PowerShell => IsWord(c) || c is '-' or ':',
        Lang.Sql => IsWord(c) && c != '$' || c is '@' or '#',
        _ => IsWord(c),
    };

    public static int WordStart(string text, int at, Lang lang)
    {
        while (at > 0 && IsWord(text[at - 1], lang)) at--;
        return at;
    }

    /// <param name="context">SQL üçün aktiv bağlantı (sxem).</param>
    public static Task<CompletionList?> Complete(string text, Lang lang, string? path, int caret, bool explicitly, CancellationToken ct, object? context = null) => Task.Run(async () =>
    {
        var start = WordStart(text, caret, lang);
        var list = lang switch
        {
            Lang.CSharp => CSharpCompleter.Complete(text, path, start, caret, explicitly, ct),
            Lang.Json => Json(text, start, caret),
            Lang.Sql => SqlCompleter.Complete(text, start, caret, explicitly, context as Sql.SqlSession),
            Lang.PowerShell => PowerShellCompleter.Complete(text, start, caret, explicitly),
            Lang.Xml or Lang.Html => MarkupCompleter.Complete(text, lang, start, caret, explicitly),
            Lang.Css => CssCompleter.Complete(text, start, caret, explicitly),
            _ => await ScriptCompleter.Complete(text, lang, start, caret, explicitly, ct),
        };
        if (list == null) return null;

        var uses = new Dictionary<string, int>();
        foreach (var t in Lexer.Scan(text, lang))
        {
            if (t.Kind is not (Kind.Word or Kind.Keyword) || (t.Start <= caret && caret <= t.Start + t.Length)) continue;
            var word = text.Substring(t.Start, t.Length);
            uses[word] = uses.GetValueOrDefault(word) + 1;
        }
        foreach (var item in list.Items) item.Uses = uses.GetValueOrDefault(item.Label);
        return list;
    }, ct);

    /// <summary>Kursor şərh və ya sətir daxilindədirsə həmin token.</summary>
    internal static Token? InsideLiteral(string text, Lang lang, int at)
    {
        foreach (var token in Lexer.Scan(text, lang))
        {
            if (token.Start >= at) break;
            var end = token.Start + token.Length;
            if (token.Kind is not (Kind.String or Kind.Comment) || at > end) continue;
            if (at < end) return token;

            // tam sonunda: bağlanmayıbsa hələ içindədir
            var value = text.Substring(token.Start, token.Length);
            if (token.Kind == Kind.Comment && !value.EndsWith("*/")) return token;
            if (token.Kind == Kind.String)
            {
                var slashes = 0;
                for (var i = value.Length - 2; i > 0 && value[i] == '\\'; i--) slashes++;
                if (value.Length < 2 || value[^1] != value[0] || slashes % 2 == 1) return token;
            }
        }
        return null;
    }

    static CompletionList Json(string text, int start, int caret)
    {
        var items = new List<CompletionItem>();
        if (InsideLiteral(text, Lang.Json, caret) is { Kind: Kind.String } literal)
        {
            // fayldakı açarlar
            var tokens = Lexer.Scan(text, Lang.Json);
            for (var i = 0; i + 1 < tokens.Count; i++)
            {
                var t = tokens[i];
                if (t.Kind != Kind.String || t.Start == literal.Start || t.Length < 3 || text[tokens[i + 1].Start] != ':') continue;
                var key = text.Substring(t.Start + 1, t.Length - 2);
                if (key.All(IsWord) && items.All(x => x.Label != key)) items.Add(new(key, ItemKind.Property, 0, () => "bu fayldakı açar"));
            }
        }
        else if (InsideLiteral(text, Lang.Json, caret) == null)
        {
            foreach (var word in new[] { "true", "false", "null" }) items.Add(new(word, ItemKind.Keyword, 0, () => "JSON dəyəri"));
        }
        return new(start, items);
    }

    /// <summary>Başlanğıc, sonra camel-case baş hərfləri (WL = WriteLine), sonra daxilində.</summary>
    public static List<CompletionItem> Filter(IReadOnlyList<CompletionItem> items, string typed, int take = 100)
    {
        var found = new List<(CompletionItem Item, int Rank)>();
        foreach (var item in items)
        {
            var rank = Rank(item.Label, typed);
            // using tələb edən tiplər yalnız söz başlayandan sonra
            if (rank < 0 || (item.Namespace != null && (rank > 1 || typed.Length < 2))) continue;
            found.Add((item, rank));
        }
        return found.OrderBy(x => x.Item.Namespace == null ? 0 : 1).ThenBy(x => x.Rank).ThenBy(x => x.Item.Priority == 0 ? 0 : x.Item.Uses > 0 ? 1 : 1 + x.Item.Priority).ThenByDescending(x => x.Item.Uses)
            .ThenBy(x => x.Item.Label, StringComparer.OrdinalIgnoreCase).Take(take).Select(x => x.Item).ToList();
    }

    static int Rank(string label, string typed)
    {
        if (typed.Length == 0 || label.StartsWith(typed, StringComparison.Ordinal)) return 0;
        if (label.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 1;
        if (typed.Length < 2) return -1;

        var matched = 0;
        for (var i = 0; i < label.Length && matched < typed.Length; i++)
        {
            var boundary = i == 0 || char.IsUpper(label[i]) || label[i - 1] == '_';
            if (boundary && char.ToUpperInvariant(label[i]) == char.ToUpperInvariant(typed[matched])) matched++;
        }
        if (matched == typed.Length) return 2;
        return label.Contains(typed, StringComparison.OrdinalIgnoreCase) ? 3 : -1;
    }
}
