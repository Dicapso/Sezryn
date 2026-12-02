namespace Sezryn.Analysis;

/// <summary>SQL, PowerShell, XML/HTML və CSS skanerləri. Hamısı səhvə dözümlüdür.</summary>
static class LexerMore
{
    static HashSet<string> Set(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> SqlKeywords = Set(
        "ADD ALL ALTER AND ANY AS ASC AUTHORIZATION BACKUP BEGIN BETWEEN BREAK BROWSE BULK BY CASCADE CASE CHECK CHECKPOINT CLOSE CLUSTERED " +
        "COALESCE COLLATE COLUMN COMMIT COMPUTE CONSTRAINT CONTAINS CONTINUE CONVERT CREATE CROSS CURRENT CURRENT_DATE CURRENT_TIME " +
        "CURRENT_TIMESTAMP CURRENT_USER CURSOR DATABASE DBCC DEALLOCATE DECLARE DEFAULT DELETE DENY DESC DISTINCT DISTRIBUTED DOUBLE DROP " +
        "ELSE END ERRLVL ESCAPE EXCEPT EXEC EXECUTE EXISTS EXIT EXTERNAL FETCH FILE FILLFACTOR FOR FOREIGN FREETEXT FROM FULL FUNCTION GOTO " +
        "GRANT GROUP HAVING HOLDLOCK IDENTITY IDENTITY_INSERT IDENTITYCOL IF IN INDEX INNER INSERT INTERSECT INTO IS JOIN KEY KILL LEFT LIKE " +
        "LINENO MERGE NATIONAL NOCHECK NONCLUSTERED NOT NULL NULLIF OF OFF OFFSETS ON OPEN OPTION OR ORDER OUTER OVER PERCENT PIVOT PLAN " +
        "PRIMARY PRINT PROC PROCEDURE PUBLIC RAISERROR READ READTEXT RECONFIGURE REFERENCES REPLICATION RESTORE RESTRICT RETURN REVERT REVOKE " +
        "RIGHT ROLLBACK ROWCOUNT ROWGUIDCOL RULE SAVE SCHEMA SELECT SESSION_USER SET SETUSER SHUTDOWN SOME STATISTICS SYSTEM_USER TABLE " +
        "TABLESAMPLE TEXTSIZE THEN TO TOP TRAN TRANSACTION TRIGGER TRUNCATE TRY_CONVERT TSEQUAL UNION UNIQUE UNPIVOT UPDATE UPDATETEXT USE USER " +
        "VALUES VARYING VIEW WAITFOR WHEN WHERE WHILE WITH WRITETEXT GO TRY CATCH THROW OUTPUT OFFSET ROWS FETCH NEXT ONLY APPLY MATCHED " +
        "SOURCE TARGET NOCOUNT XACT_ABORT ANSI_NULLS QUOTED_IDENTIFIER PARTITION ROW_NUMBER RANK DENSE_RANK RETURNS");

    public static readonly HashSet<string> SqlTypes = Set(
        "BIGINT INT SMALLINT TINYINT BIT DECIMAL NUMERIC MONEY SMALLMONEY FLOAT REAL DATE TIME DATETIME DATETIME2 DATETIMEOFFSET SMALLDATETIME " +
        "CHAR VARCHAR NCHAR NVARCHAR TEXT NTEXT BINARY VARBINARY IMAGE UNIQUEIDENTIFIER XML SQL_VARIANT ROWVERSION TIMESTAMP HIERARCHYID " +
        "GEOGRAPHY GEOMETRY SYSNAME MAX");

    public static readonly HashSet<string> PsKeywords = Set(
        "begin break catch class clean continue data define do dynamicparam else elseif end enum exit filter finally for foreach from function " +
        "hidden if in param process return static switch throw trap try until using var while workflow");

    public static readonly HashSet<string> PsOperators = Set(
        "eq ne gt ge lt le like notlike match notmatch contains notcontains in notin replace split join is isnot as and or not xor band bor bxor bnot " +
        "shl shr f ceq cne cgt cge clt cle clike cnotlike cmatch cnotmatch ieq ine ilike imatch creplace ireplace csplit isplit");

    public static List<Token> Scan(string s, Lang lang) => lang switch
    {
        Lang.Sql => Sql(s, 0, null),
        Lang.PowerShell => PowerShell(s, 0, null),
        Lang.Css => Css(s, 0, s.Length),
        _ => Markup(s, lang == Lang.Html),
    };

    static bool At(string s, int i, string v, bool ignoreCase = false) =>
        i + v.Length <= s.Length && string.Compare(s, i, v, 0, v.Length, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;

    static int ToLineEnd(string s, int i)
    {
        while (i < s.Length && s[i] is not ('\r' or '\n')) i++;
        return i;
    }

    /// <summary>Tokenlər arasında vəziyyət yoxdur: istənilən token sərhədindən davam etmək olar.</summary>
    internal static List<Token> Sql(string s, int from, Func<Token, bool>? stop)
    {
        var tokens = new List<Token>();
        for (var i = from; i < s.Length;)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c) && c < 128) { i++; continue; }
            var start = i;
            Kind kind;
            if (At(s, i, "--")) { i = ToLineEnd(s, i); kind = Kind.Comment; }
            else if (At(s, i, "/*"))
            {
                // T-SQL-də blok şərhlər iç-içə ola bilər
                var depth = 0;
                while (i < s.Length)
                {
                    if (At(s, i, "/*")) { depth++; i += 2; }
                    else if (At(s, i, "*/")) { depth--; i += 2; if (depth == 0) break; }
                    else i++;
                }
                kind = Kind.Comment;
            }
            else if (c == '\'' || (c is 'N' or 'n' && i + 1 < s.Length && s[i + 1] == '\''))
            {
                i = Quoted(s, c == '\'' ? i : i + 1, '\'');
                kind = Kind.String;
            }
            else if (c is '[' or '"')
            {
                i = Quoted(s, i, c == '[' ? ']' : '"');
                kind = Kind.Word;
            }
            else if (c is >= '0' and <= '9')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.')) i++;
                kind = Kind.Number;
            }
            else if (char.IsLetter(c) || c is '_' or '@' or '#')
            {
                i++;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '@' or '#' or '$')) i++;
                var word = s[start..i];
                kind = SqlKeywords.Contains(word) || SqlTypes.Contains(word) ? Kind.Keyword : Kind.Word;
            }
            else { i++; kind = Kind.Symbol; }
            var token = new Token(start, i - start, kind);
            tokens.Add(token);
            if (stop != null && stop(token)) break;
        }
        return tokens;
    }

    /// <summary>Bağlayan simvol ikiqatdırsa ('' ]] "") içəridə qalır.</summary>
    static int Quoted(string s, int open, char close)
    {
        for (var i = open + 1; i < s.Length; i++)
        {
            if (s[i] != close) continue;
            if (i + 1 < s.Length && s[i + 1] == close) { i++; continue; }
            return i + 1;
        }
        return s.Length;
    }

    /// <summary>Tokenlər arasında vəziyyət yalnız əvvəlki simvoldur (mətndən oxunur): istənilən token sərhədindən davam etmək olar.</summary>
    internal static List<Token> PowerShell(string s, int from, Func<Token, bool>? stop)
    {
        var tokens = new List<Token>();
        for (var i = from; i < s.Length;)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c) && c < 128) { i++; continue; }
            var start = i;
            var previous = start == 0 ? ' ' : s[start - 1];
            Kind kind;
            if (At(s, i, "<#"))
            {
                var end = s.IndexOf("#>", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                kind = Kind.Comment;
            }
            else if (c == '#') { i = ToLineEnd(s, i); kind = Kind.Comment; }
            else if (c == '@' && i + 1 < s.Length && s[i + 1] is '"' or '\'')
            {
                // here-string: bağlayan "@ sətrin əvvəlində olmalıdır
                var close = "\n" + s[i + 1] + "@";
                var end = s.IndexOf(close, i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + close.Length;
                kind = Kind.String;
            }
            else if (c == '"')
            {
                for (i++; i < s.Length; i++)
                {
                    if (s[i] == '`') { i++; continue; }
                    if (s[i] != '"') continue;
                    if (i + 1 < s.Length && s[i + 1] == '"') { i++; continue; }
                    i++;
                    break;
                }
                i = Math.Min(i, s.Length);
                kind = Kind.String;
            }
            else if (c == '\'') { i = Quoted(s, i, '\''); kind = Kind.String; }
            else if (c == '$')
            {
                i++;
                if (i < s.Length && s[i] == '{')
                {
                    var end = s.IndexOf('}', i);
                    i = end < 0 ? s.Length : end + 1;
                }
                else while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or ':' or '?' or '^' or '$')) i++;
                kind = Kind.Word;
            }
            else if (c == '-' && i + 1 < s.Length && char.IsLetter(s[i + 1]) && (char.IsWhiteSpace(previous) || previous is '(' or '{' or ','))
            {
                // -Path parametri və ya -eq operatoru
                i++;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                kind = PsOperators.Contains(s[(start + 1)..i]) ? Kind.Keyword : Kind.Word;
            }
            else if (c is >= '0' and <= '9')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.')) i++;
                kind = Kind.Number;
            }
            else if (char.IsLetter(c) || c == '_')
            {
                // Get-ChildItem bir sözdür
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] is '_' || (s[i] == '-' && i + 1 < s.Length && char.IsLetter(s[i + 1])))) i++;
                kind = PsKeywords.Contains(s[start..i]) ? Kind.Keyword : Kind.Word;
            }
            else { i++; kind = Kind.Symbol; }
            var token = new Token(start, i - start, kind);
            tokens.Add(token);
            if (stop != null && stop(token)) break;
        }
        return tokens;
    }

    static bool NameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or ':' or '.' or '@';

    /// <summary>Teq daxilindəki ad, atribut və dəyərlər ayrıca; teqlər arasındakı mətn Text.</summary>
    static List<Token> Markup(string s, bool html)
    {
        var tokens = new List<Token>();
        for (var i = 0; i < s.Length;)
        {
            var start = i;
            if (At(s, i, "<!--"))
            {
                var end = s.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 3;
                tokens.Add(new(start, i - start, Kind.Comment));
                continue;
            }
            if (At(s, i, "<![CDATA["))
            {
                var end = s.IndexOf("]]>", i, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 3;
                tokens.Add(new(start, i - start, Kind.String));
                continue;
            }
            if (At(s, i, "<?") || At(s, i, "<!"))
            {
                var end = s.IndexOf('>', i);
                i = end < 0 ? s.Length : end + 1;
                tokens.Add(new(start, i - start, Kind.Keyword));
                continue;
            }
            if (s[i] != '<' || i + 1 >= s.Length || !(char.IsLetter(s[i + 1]) || s[i + 1] is '/' or '_'))
            {
                while (i < s.Length && !(s[i] == '<' && i + 1 < s.Length && (char.IsLetter(s[i + 1]) || s[i + 1] is '/' or '!' or '?' or '_'))) i++;
                if (i == start) i++;
                tokens.Add(new(start, i - start, Kind.Text));
                continue;
            }

            // teq
            var closing = s[i + 1] == '/';
            tokens.Add(new(i, closing ? 2 : 1, Kind.Symbol));
            i += closing ? 2 : 1;
            var nameStart = i;
            while (i < s.Length && NameChar(s[i])) i++;
            var name = s[nameStart..i];
            if (i > nameStart) tokens.Add(new(nameStart, i - nameStart, Kind.Keyword));

            while (i < s.Length && s[i] != '>' && !(s[i] == '<' && i > nameStart))
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                var at = i;
                if (c is '"' or '\'')
                {
                    var end = s.IndexOf(c, i + 1);
                    i = end < 0 ? s.Length : end + 1;
                    tokens.Add(new(at, i - at, Kind.String));
                }
                else if (NameChar(c))
                {
                    while (i < s.Length && NameChar(s[i])) i++;
                    tokens.Add(new(at, i - at, Kind.Word));
                }
                else { i++; tokens.Add(new(at, 1, Kind.Symbol)); }
            }
            if (i < s.Length && s[i] == '>') { tokens.Add(new(i, 1, Kind.Symbol)); i++; }

            // script və style məzmunu HTML deyil
            if (html && !closing && name.ToLowerInvariant() is "script" or "style" && s[i - 1] == '>' && s[i - 2] != '/')
            {
                var end = s.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                if (end < 0) end = s.Length;
                if (end > i)
                {
                    if (name.Equals("style", StringComparison.OrdinalIgnoreCase)) tokens.AddRange(Css(s, i, end));
                    else tokens.Add(new(i, end - i, Kind.Text));
                }
                i = end;
            }
        }
        return tokens;
    }

    static bool LineStartAt(string s, int at)
    {
        for (var i = at - 1; i >= 0 && s[i] != '\n'; i--) if (!char.IsWhiteSpace(s[i])) return false;
        return true;
    }

    /// <summary>@media daxilində "a:hover {" seçicidir: ";"-dan əvvəl "{" gəlir.</summary>
    static bool Selector(string s, int colon, int to)
    {
        for (var i = colon + 1; i < to; i++)
        {
            if (s[i] is ';' or '}') return false;
            if (s[i] == '{') return true;
        }
        return false;
    }

    /// <summary>[from, to) aralığı; HTML-in style teqi üçün də işlədilir.</summary>
    public static List<Token> Css(string s, int from, int to)
    {
        var tokens = new List<Token>();
        var depth = 0;
        var value = false;   // ":"-dan sonra, ";"-a qədər
        for (var i = from; i < to;)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c) && c < 128) { i++; continue; }
            var start = i;
            Kind kind;
            if (c == '/' && i + 1 < to && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, to - i - 2, StringComparison.Ordinal);
                i = end < 0 ? to : end + 2;
                kind = Kind.Comment;
            }
            else if (c is '"' or '\'')
            {
                for (i++; i < to && s[i] != c && s[i] is not ('\r' or '\n'); i++)
                    if (s[i] == '\\') i++;
                i = Math.Min(i + 1, to);
                kind = Kind.String;
            }
            else if (At(s, i, "url(", true) && i + 4 < to && s[i + 4] is not ('"' or '\''))
            {
                var end = s.IndexOf(')', i, to - i);
                i = end < 0 ? to : end + 1;
                kind = Kind.String;
            }
            else if (c == '#' && (value || i + 1 < to && char.IsDigit(s[i + 1])))
            {
                for (i++; i < to && char.IsLetterOrDigit(s[i]); i++) { }
                kind = Kind.Number;
            }
            else if (char.IsDigit(c) || (c == '.' && i + 1 < to && char.IsDigit(s[i + 1])) || (c == '-' && value && i + 1 < to && char.IsDigit(s[i + 1])))
            {
                for (i++; i < to && (char.IsLetterOrDigit(s[i]) || s[i] is '.' or '%'); i++) { }
                kind = Kind.Number;
            }
            else if (char.IsLetter(c) || c is '_' or '-' or '@' or '!')
            {
                for (i++; i < to && (char.IsLetterOrDigit(s[i]) || s[i] is '_' or '-'); i++) { }
                var next = i;
                while (next < to && s[next] is ' ' or '\t') next++;
                var property = depth > 0 && (!value || LineStartAt(s, start)) && next < to && s[next] == ':' && !(s[start] == '-' && s[start + 1] == '-')
                               && !Selector(s, next, to);
                if (property) value = false;
                kind = property || c is '@' or '!' ? Kind.Keyword : Kind.Word;
            }
            else
            {
                i++;
                kind = Kind.Symbol;
                if (c == '{') { depth++; value = false; }
                else if (c == '}') { depth = Math.Max(0, depth - 1); value = false; }
                else if (c == ';') value = false;
                else if (c == ':' && depth > 0) value = true;
            }
            tokens.Add(new(start, i - start, kind));
        }
        return tokens;
    }
}
