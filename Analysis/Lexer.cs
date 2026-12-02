namespace Sezryn.Analysis;

/// <param name="Text">XML/HTML-də teqlər arasındakı adi mətn: simvol yoxlaması ona toxunmur.</param>
public enum Kind { Word, Keyword, Number, String, Comment, Symbol, Text }
public record Token(int Start, int Length, Kind Kind);

/// <summary>Rəngləmə və simvol yoxlaması üçün səhvə dözümlü skaner.</summary>
public static class Lexer
{
    static HashSet<string> Set(string words) => words.Split(' ').ToHashSet();

    static readonly Dictionary<Lang, HashSet<string>> Keywords = new()
    {
        [Lang.CSharp] = Set("abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long namespace new null object operator out override params private protected public readonly record ref return sbyte sealed set short sizeof static string struct switch this throw true try typeof uint ulong unsafe ushort using var virtual void volatile while"),
        [Lang.Python] = Set("False None True and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield self"),
        [Lang.JavaScript] = Set("async await break case catch class const continue debugger default delete do else export extends false finally for from function if import in instanceof let new null of return static super switch this throw true try typeof undefined var void while yield"),
        [Lang.Json] = Set("true false null"),
    };

    public static List<Token> Scan(string s, Lang lang) =>
        lang >= Lang.Sql ? LexerMore.Scan(s, lang) : Scan(s, lang, 0, '\0', null);

    /// <summary>Bu dillərdə tokenlər arasında skanerin vəziyyəti yalnız mövqe və <see cref="LastOf"/>-dur, ona görə hissə-hissə skan etmək olar.</summary>
    /// <remarks>XML, HTML və CSS-də vəziyyət var (teqin içi, script/style, blok dərinliyi): onlar fonda tam skan olunur.</remarks>
    public static bool Resumable(Lang lang) => lang <= Lang.PowerShell;

    /// <summary>Tokendən sonra skanerin yadda saxladığı simvol (JS-də "/" regex-dir, yoxsa bölmə). Şərhlər onu dəyişmir.</summary>
    public static char LastOf(Kind kind, char first) => kind == Kind.Symbol ? first : 'a';

    /// <summary>
    /// <paramref name="from"/> mövqeyindən (token sərhədi) skan edir; <paramref name="stop"/> true qaytaranda
    /// həmin token daxil olmaqla dayanır. Yalnız <see cref="Resumable"/> dillər üçün.
    /// </summary>
    /// <param name="last">JS-də regex ilə bölməni ayırmaq üçün əvvəlki tokenin <see cref="LastOf"/>-u, mətnin başında '\0'.</param>
    public static List<Token> Scan(string s, Lang lang, int from, char last, Func<Token, bool>? stop)
    {
        if (lang == Lang.Sql) return LexerMore.Sql(s, from, stop);
        if (lang == Lang.PowerShell) return LexerMore.PowerShell(s, from, stop);
        var tokens = new List<Token>();
        var keys = Keywords[lang];
        bool At(int i, string v) => string.CompareOrdinal(s, i, v, 0, v.Length) == 0;

        for (var i = from; i < s.Length;)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c) && c < 128) { i++; continue; }
            var start = i;
            Kind kind;

            if ((lang == Lang.Python && c == '#') || (lang != Lang.Python && At(i, "//")))
            {
                while (i < s.Length && s[i] is not ('\r' or '\n')) i++;
                kind = Kind.Comment;
            }
            else if (lang != Lang.Python && At(i, "/*"))
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                kind = Kind.Comment;
            }
            else if (lang == Lang.JavaScript && c == '`')
            {
                i = SkipTemplate(s, i + 1);
                kind = Kind.String;
            }
            else if (lang == Lang.CSharp && c == '"')
            {
                i = SkipCSharpString(s, i);
                kind = Kind.String;
            }
            else if (c is '"' or '\'')
            {
                var triple = lang is Lang.Python && At(i, new string(c, 3));
                i += triple ? 3 : 1;
                while (i < s.Length)
                {
                    if (triple && At(i, new string(c, 3))) { i += 3; break; }
                    if (!triple && s[i] == c) { i++; break; }
                    if (!triple && s[i] is '\r' or '\n') break;
                    i += s[i] == '\\' ? 2 : 1;
                }
                i = Math.Min(i, s.Length);
                kind = Kind.String;
            }
            else if (lang == Lang.JavaScript && c == '/' && (last == '\0' || "(,=:[!&|?{};".Contains(last)))
            {
                var inClass = false;
                for (i++; i < s.Length && s[i] is not ('\r' or '\n'); i++)
                {
                    if (s[i] == '\\') { i++; continue; }
                    if (s[i] == '[') inClass = true;
                    else if (s[i] == ']') inClass = false;
                    else if (s[i] == '/' && !inClass) { i++; break; }
                }
                i = Math.Min(i, s.Length);
                kind = Kind.String;
            }
            else if (c is >= '0' and <= '9')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '.')) i++;
                kind = Kind.Number;
            }
            else if (char.IsLetter(c) || c == '_' || (c == '$' && lang == Lang.JavaScript))
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || (s[i] == '$' && lang == Lang.JavaScript))) i++;
                kind = keys.Contains(s[start..i]) ? Kind.Keyword : Kind.Word;
            }
            else { i++; kind = Kind.Symbol; }

            if (kind != Kind.Comment) last = LastOf(kind, c);
            var token = new Token(start, i - start, kind);
            tokens.Add(token);
            if (stop != null && stop(token)) break;
        }
        return tokens;
    }

    // adi, @, $ və xam sətirlər; $"{(x ? "—" : "")}" kimi iç-içə də
    static int SkipCSharpString(string s, int quote)
    {
        bool verbatim = false;
        var dollars = 0;
        for (var p = quote - 1; p >= 0 && s[p] is '$' or '@'; p--)
            if (s[p] == '@') verbatim = true; else dollars++;

        var quotes = 1;
        while (quote + quotes < s.Length && s[quote + quotes] == '"') quotes++;
        if (quotes >= 3 && !verbatim)
        {
            var end = s.IndexOf(new string('"', quotes), quote + quotes, StringComparison.Ordinal);
            return end < 0 ? s.Length : end + quotes;
        }

        var depth = 0;
        for (var i = quote + 1; i < s.Length;)
        {
            var c = s[i];
            if (c is '\r' or '\n' && !verbatim) return i;
            var doubled = i + 1 < s.Length && s[i + 1] == c;
            if (depth > 0)
            {
                if (c == '"') { i = SkipCSharpString(s, i); continue; }
                if (c == '\'')
                {
                    // '"' və '}' simvol literalları
                    var close = i + 1 < s.Length && s[i + 1] == '\\' ? i + 3 : i + 2;
                    if (close < s.Length && s[close] == '\'') { i = close + 1; continue; }
                }
                if (c == '{') depth++;
                else if (c == '}') depth--;
            }
            else if (c == '"')
            {
                if (!verbatim || !doubled) return i + 1;
                i++;
            }
            else if (c == '\\' && !verbatim) i++;
            else if (c == '{' && dollars > 0)
            {
                if (doubled) i++; else depth = 1;
            }
            i++;
        }
        return s.Length;
    }

    // `a${x ? `b` : ''}` kimi iç-içə şablonlar
    static int SkipTemplate(string s, int i)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i++];
            if (c == '\\') i++;
            else if (c == '$' && depth == 0 && i < s.Length && s[i] == '{') { depth = 1; i++; }
            else if (c == '`')
            {
                if (depth == 0) return i;
                i = SkipTemplate(s, i);
            }
            else if (depth > 0 && c == '{') depth++;
            else if (depth > 0 && c == '}') depth--;
        }
        return s.Length;
    }
}
