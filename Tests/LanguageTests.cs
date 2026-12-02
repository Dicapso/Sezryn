using System.Diagnostics;
using Sezryn.Analysis;
using Sezryn.Analysis.Completion;
using Sezryn.Analysis.Sql;

/// <summary>SQL, PowerShell, XML/XAML, HTML, CSS: səhv nümunələr, düzgün kod, real fayllar, SQL təhlükəsizliyi.</summary>
static class LanguageTests
{
    static int _failed, _passed;

    static void Check(bool ok, string name)
    {
        if (ok) { _passed++; return; }
        _failed++;
        Console.WriteLine("FAIL " + name.Replace("\r", "").Replace("\n", "⏎"));
    }

    const Lang Q = Lang.Sql, PS = Lang.PowerShell, X = Lang.Xml, H = Lang.Html, C = Lang.Css;

    // səhv -> F8 və ya birinci təklifdən sonra gözlənilən
    static readonly (Lang, string, string)[] Broken =
    {
        (Q, "SELCT * FROM Users", "SELECT * FROM Users"),
        (Q, "SELECT * FORM Users WHERE Id = 1", "SELECT * FROM Users WHERE Id = 1"),
        (Q, "SELECT Ad FROM Users WHRE Id = 1", "SELECT Ad FROM Users WHERE Id = 1"),
        (Q, "UPDTAE Users SET Ad = 'Elvin' WHERE Id = 1", "UPDATE Users SET Ad = 'Elvin' WHERE Id = 1"),
        (Q, "select * form users", "select * from users"),
        (Q, "SELECT * FROM Users WHERE Silinib = NULL", "SELECT * FROM Users WHERE Silinib IS NULL"),
        (Q, "SELECT * FROM Users WHERE Ad == 'Elvin'", "SELECT * FROM Users WHERE Ad = 'Elvin'"),
        (Q, "SELECT Id, Ad, FROM Users", "SELECT Id, Ad FROM Users"),
        (Q, "SELECT * FROM Users WHERE Ad = ‘Elvin’", "SELECT * FROM Users WHERE Ad = 'Elvin'"),
        (Q, "SELECT * FROM Users WHERE Id = 1 && Aktiv = 1", "SELECT * FROM Users WHERE Id = 1 AND Aktiv = 1"),
        (Q, "SELECT COUNT(* FROM Users", "SELECT COUNT(*) FROM Users"),
        (PS, "Get-ChildItme -Path C:\\", "Get-ChildItem -Path C:\\"),
        (PS, "$ad = 'Elvin'\r\nWrite-Host $nad", "$ad = 'Elvin'\r\nWrite-Host $ad"),
        (PS, "Write-Hots 'salam'", "Write-Host 'salam'"),
        (PS, "if ($a -eq 1) { Write-Host “bir” }", "if ($a -eq 1) { Write-Host \"bir\" }"),
        (X, "<root><item>1</iten></root>", "<root><item>1</item></root>"),
        (X, "<root><a>Tom & Jerry</a></root>", "<root><a>Tom &amp; Jerry</a></root>"),
        (X, "<Window><Grid></Window>", "<Window><Grid></Grid></Window>"),
        (H, "<html><body><dvi>salam</dvi></body></html>", "<html><body><div>salam</div></body></html>"),
        (H, "<a hrfe=\"/\">link</a>", "<a href=\"/\">link</a>"),
        (H, "<div><span>a</div>", "<div><span>a</span></div>"),
        (H, "<p>a</p><br></br>", "<p>a</p><br>"),
        (H, "<style>p { colr: red; }</style>", "<style>p { color: red; }</style>"),
        (C, "p { colr: red; }", "p { color: red; }"),
        (C, "p { color red; }", "p { color: red; }"),
        (C, "p { margin: 10pz; }", "p { margin: 10px; }"),
        (C, "p { margin: 10 px; }", "p { margin: 10px; }"),
        (C, "p {\r\n  color: red\r\n  margin: 0;\r\n}", "p {\r\n  color: red;\r\n  margin: 0;\r\n}"),
        (C, "@meda (max-width: 600px) { p { color: red; } }", "@media (max-width: 600px) { p { color: red; } }"),
        (C, "p { color: red; }}", "p { color: red; }"),
    };

    static readonly (Lang, string)[] Clean =
    {
        (Q, "-- hesabat\r\nSELECT u.Id, u.[Ad Soyad], COUNT(*) AS Say\r\nFROM dbo.Users AS u\r\nLEFT JOIN Orders o ON o.UserId = u.Id\r\nWHERE u.Ad LIKE N'%Həsən%' AND u.Silinib IS NULL\r\nGROUP BY u.Id, u.[Ad Soyad]\r\nORDER BY Say DESC;"),
        (Q, "DECLARE @x INT = 5;\r\nIF @x > 1\r\nBEGIN\r\n    PRINT 'ok';\r\nEND\r\nGO\r\nUPDATE Users SET Silinib = NULL WHERE Id = @x;"),
        (Q, "WITH Son AS (SELECT TOP 10 * FROM Orders ORDER BY Tarix DESC)\r\nSELECT * FROM Son;\r\nCREATE TABLE #tmp (Id INT);\r\nINSERT INTO #tmp VALUES (1);"),
        (Q, "SELECT 'O''Brien', \"Ad\" FROM Users /* şərh /* iç-içə */ */"),
        (PS, "param([string]$Ad)\r\n$list = Get-ChildItem -Path $PSScriptRoot | Where-Object { $_.Length -gt 0 }\r\nforeach ($f in $list) { Write-Host \"$($f.Name) - $Ad\" }"),
        (PS, "$s = @\"\r\nSalam “dünya”\r\n\"@\r\nWrite-Output $s"),
        (PS, "Get-Process -OutVariable p | Out-Null\r\n$p.Count"),
        (X, "<?xml version=\"1.0\"?>\r\n<!-- şərh -->\r\n<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup><Ad>“Elvin”</Ad></PropertyGroup>\r\n</Project>"),
        (X, "<Window x:Class=\"A.B\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Grid><Button Content=\"&lt;OK&gt;\"/></Grid></Window>"),
        (H, "<!DOCTYPE html>\r\n<html lang=\"az\">\r\n<head><meta charset=\"utf-8\"><title>Test</title>\r\n<style>body { margin: 0; color: #333; }</style></head>\r\n<body>\r\n<ul><li>bir<li>iki</ul>\r\n<p>“Bakı” – A & B\r\n<img src=\"a.png\" alt=\"\">\r\n<my-widget data-id=\"5\" aria-label=\"x\"></my-widget>\r\n<script>if (a < b && c) { x(); }</script>\r\n</body>\r\n</html>"),
        (C, ":root { --ana-reng: #21CEED; }\r\n.kart > h2, #id::before { content: \"→\"; color: var(--ana-reng); margin: 0 auto; transform: rotate(-45deg); }\r\n@media (max-width: 600px) { .kart { display: none !important; } }\r\na:hover { background: url(data:image/png;base64,AAA=) no-repeat; }"),
    };

    public static async Task<int> Run(string folder, string[] realFiles)
    {
        await PowerShellAnalyzer.Commands();
        foreach (var (lang, source, expected) in Broken)
        {
            var found = await Engine.Analyze(source, lang);
            var all = TextEdits.Apply(source, TextEdits.SafeEdits(found));
            var first = found.SelectMany(p => p.Fixes).FirstOrDefault();
            var one = first == null ? source : TextEdits.Apply(source, first.Edits);
            Check(found.Count > 0 && (all == expected || one == expected),
                $"[{lang}] {source} -> {all} :: {string.Join(" | ", found.Select(p => p.Message + " => " + string.Join("/", p.Fixes.Select(f => f.Title))))}");
        }
        foreach (var (lang, source) in Clean)
        {
            var found = await Engine.Analyze(source, lang);
            Check(found.Count == 0, $"[yalançı xəta {lang}] {source[..Math.Min(60, source.Length)]} :: {string.Join(" | ", found.Select(p => Engine.LineAt(source, p.Start) + ":" + p.Message))}");
        }

        Safety();
        Schema();
        await Completion();

        Console.WriteLine($"DİLLƏR KEÇDİ {_passed} / {_passed + _failed}");

        // real, işlək fayllar: hər xəta yalançıdır (xəbərdarlıq ayrıca sayılır)
        foreach (var file in realFiles.Where(File.Exists))
        {
            if (Languages.ForExtension(file) is not { } lang) continue;
            var text = File.ReadAllText(file);
            var watch = Stopwatch.StartNew();
            var found = await Engine.Analyze(text, lang);
            var errors = found.Where(p => p.Severity == Severity.Error).ToList();
            Console.WriteLine($"REAL {lang} {Path.GetFileName(file)}: {errors.Count} xəta, {found.Count - errors.Count} xəbərdarlıq, {watch.ElapsedMilliseconds} ms  "
                              + string.Join(" | ", found.Take(4).Select(p => Engine.LineAt(text, p.Start) + ":" + p.Message)));
        }
        return _failed;
    }

    static void Safety()
    {
        Check(!SqlSession.SafeToCompile("SET NOEXEC OFF; DELETE FROM Users"), "NOEXEC OFF olan mətn serverə yoxlamaya getmir");
        Check(!SqlSession.SafeToCompile("set noexec off\r\ndelete from users"), "kiçik hərflə də");
        Check(!SqlSession.SafeToCompile("SET [NOEXEC] OFF"), "mötərizədə də");
        Check(!SqlSession.SafeToCompile("SET PARSEONLY OFF"), "PARSEONLY");
        Check(SqlSession.SafeToCompile("SELECT 'SET NOEXEC OFF' -- NOEXEC\r\n/* NOEXEC */"), "sətir və şərhdəki söz zərərsizdir");

        var batches = SqlSession.Batches("SELECT 1\r\nGO\r\nPRINT 'GO'\r\n/*\r\nGO\r\n*/\r\nSELECT 2\r\ngo 3\r\nSELECT 3");
        Check(batches.Count == 3 && batches[1].Repeat == 3 && batches[1].Text.Contains("/*\r\nGO\r\n*/") && batches[2].Line == 9,
            "GO ayırıcısı: " + string.Join(" | ", batches.Select(b => $"{b.Line}x{b.Repeat}:{b.Text.Trim().Replace("\r\n", "⏎")}")));

        Check(SqlAnalyzer.Risks("DELETE FROM Users").Count == 1, "WHERE-siz DELETE soruşulur");
        Check(SqlAnalyzer.Risks("DELETE FROM Users WHERE Id = 1").Count == 0, "WHERE-li DELETE soruşulmur");
        Check(SqlAnalyzer.Risks("UPDATE Users SET Ad = 'x'").Count == 1, "WHERE-siz UPDATE soruşulur");
        Check(SqlAnalyzer.Risks("UPDATE Users SET Ad = 'x' WHERE Id = 1;\r\nSELECT * FROM Users").Count == 0, "WHERE-li UPDATE soruşulmur");
        Check(SqlAnalyzer.Risks("DROP TABLE Users").Count == 1 && SqlAnalyzer.Risks("TRUNCATE TABLE Users").Count == 1, "DROP və TRUNCATE soruşulur");
        Check(SqlAnalyzer.Risks("SELECT 'DELETE FROM x' -- DROP").Count == 0, "sətir və şərhdəki söz risk deyil");
        Check(SqlAnalyzer.Risks("CREATE TRIGGER t ON Users AFTER DELETE AS SELECT 1").All(r => !r.StartsWith("DELETE")), "trigger-dəki DELETE icra deyil");

        var profile = new SqlProfile { Server = "srv;Database=master", Database = "x';--", Auth = SqlAuth.SqlServer, User = "a", Password = "p;Trusted_Connection=true" };
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(profile.ConnectionString("test"));
        Check(builder.DataSource == "srv;Database=master" && builder.InitialCatalog == "x';--" && !builder.IntegratedSecurity && builder.Password == "p;Trusted_Connection=true",
            "bağlantı sətrinə inyeksiya olmur");
        Check(builder.Encrypt == Microsoft.Data.SqlClient.SqlConnectionEncryptOption.Mandatory && !builder.TrustServerCertificate, "şifrələmə susmaya görə açıqdır");
        Check(profile.ConnectionString("yoxlama") != profile.ConnectionString("icra"), "yoxlama və icra ayrı bağlantı hovuzundadır");
    }

    static void Schema()
    {
        var schema = new SqlSchema
        {
            Schemas = new() { "dbo" },
            Objects = new()
            {
                new("dbo", "Users", "U", new() { new("Id", "int", false), new("Ad", "nvarchar(50)", true), new("Email", "nvarchar(100)", true) }),
                new("dbo", "Orders", "U", new() { new("Id", "int", false), new("UserId", "int", false), new("Mebleg", "decimal", false) }),
            },
        };
        string Fixed(string sql) => TextEdits.Apply(sql, TextEdits.SafeEdits(SqlAnalyzer.Offline(sql, schema)));
        Check(Fixed("SELECT * FROM Usres") == "SELECT * FROM Users", "sxem: cədvəl adı səhvi");
        Check(Fixed("SELECT u.Emial FROM Users u") == "SELECT u.Email FROM Users u", "sxem: ləqəbin sütunu");
        Check(Fixed("SELECT o.Mebelg FROM dbo.Orders AS o") == "SELECT o.Mebleg FROM dbo.Orders AS o", "sxem: AS ləqəbi və sxem adı");
        Check(SqlAnalyzer.Offline("SELECT * FROM #tmp; SELECT * FROM @t; WITH x AS (SELECT 1 AS a) SELECT * FROM x", schema).Count == 0, "sxem: müvəqqəti və CTE adları");
        Check(SqlAnalyzer.Offline("SELECT Updated, Former FROM Users", schema).All(p => p.Severity != Severity.Error), "sxem: açar sözə oxşar sütun adı xəta deyil");
    }

    static async Task Completion()
    {
        async Task<List<string>> Labels(Lang lang, string source, object? context = null)
        {
            var caret = source.IndexOf('|');
            var text = source.Remove(caret, 1);
            var list = await Completer.Complete(text, lang, null, caret, false, default, context);
            return list == null ? new() : Completer.Filter(list.Items, text[list.Start..caret]).Select(i => i.Label).ToList();
        }
        var session = new SqlSession(new SqlProfile());
        typeof(SqlSession).GetProperty("Schema")!.SetValue(session, new SqlSchema
        {
            Schemas = new() { "dbo" },
            Objects = new() { new("dbo", "Users", "U", new() { new("Id", "int", false), new("Email", "nvarchar(100)", true) }) },
        });

        Check((await Labels(Q, "SEL|")).Contains("SELECT"), "SQL açar söz");
        Check((await Labels(Q, "sel|")).Contains("select"), "SQL kiçik hərf üslubu");
        Check((await Labels(Q, "SELECT * FROM Us|", session)).FirstOrDefault() == "Users", "SQL cədvəl adı");
        Check((await Labels(Q, "SELECT u.Em| FROM Users u", session)).Contains("Email"), "SQL ləqəbin sütunu");
        Check((await Labels(Q, "SELECT u.| FROM Users u", session)).Contains("Email"), "SQL nöqtədən sonra sütunlar");
        Check((await Labels(Q, "SELECT GETD|")).Contains("GETDATE"), "SQL funksiya");
        Check((await Labels(Q, "SELECT 'SEL|'")).Count == 0, "SQL sətir daxilində yox");
        Check((await Labels(H, "<di|")).Contains("div"), "HTML teq");
        Check((await Labels(H, "<div><span></|")).FirstOrDefault() == "span", "HTML bağlayan teq");
        Check((await Labels(H, "<a hr|")).Contains("href"), "HTML atribut");
        Check((await Labels(C, "p { backg| }")).Contains("background"), "CSS xüsusiyyət");
        Check((await Labels(C, "p { display: fl| }")).Contains("flex"), "CSS dəyər");
        Check((await Labels(X, "<root><item/><it|")).Contains("item"), "XML fayldakı element");
        Check((await Labels(PS, "$adSoyad = 1\r\n$ad|")).Contains("$adSoyad"), "PowerShell dəyişən");
        await PowerShellAnalyzerCommands();
        Check((await Labels(PS, "Get-ChildI|")).Contains("Get-ChildItem"), "PowerShell əmr");
    }

    static async Task PowerShellAnalyzerCommands()
    {
        var commands = await PowerShellAnalyzer.Commands();
        Check(commands != null && commands.Contains("Get-ChildItem") && commands.Count > 200, $"PowerShell əmr siyahısı ({commands?.Count})");
    }
}
