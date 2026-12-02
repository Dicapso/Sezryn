using System.Diagnostics;
using Sezryn.Analysis;
using Sezryn.Analysis.Completion;
using Sezryn.Editor;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>Tamamlama, axtarış və saxlanmamış tab konteksti.</summary>
static class FeatureTests
{
    static int _failed, _passed;

    static void Check(bool ok, string name)
    {
        if (ok) { _passed++; return; }
        _failed++;
        Console.WriteLine("FAIL " + name.Replace("\r", "").Replace("\n", "⏎"));
    }

    const Lang C = Lang.CSharp, P = Lang.Python, J = Lang.JavaScript, N = Lang.Json;

    // | kursor, want birinci 5 təklifdə, no heç yerdə; want boşdursa siyahı açılmamalıdır
    static readonly (Lang Lang, string Code, string Want, string No)[] Cases =
    {
        (C, "Cons|", "Console", ""),
        (C, "Console.Wri|", "WriteLine", ""),
        (C, "Console.WL|", "WriteLine", ""),
        (C, "Console.|\nvar x = 1;", "", "Equalz"),
        (C, "var list = new List<int>();\nlist.Ad|", "Add", ""),
        (C, "var list = new List<int>();\nlist.Whe|", "Where", ""),
        (C, "var s = \"a\";\ns.Len|\nConsole.Write(1);", "Length", ""),
        (C, "var s = \"a\";\ns.|\nConsole.Write(1);", "", "IsNullOrEmpty"),
        (C, "string.IsN|", "IsNullOrEmpty", "Length"),
        (C, "string? s = null;\nvar n = s?.Len|", "Length", ""),
        (C, "DateTime? d = null;\nvar y = d?.Ye|", "Year", ""),
        (C, "var list = new List<string>();\nvar r = list.Where(x => x.Star|)", "StartsWith", ""),
        (C, "var list = new List<string>();\nvar r = list.Select(x => x.|\n", "", "ReadLine"),
        (C, "System.Colle|", "Collections", ""),
        (C, "using System.Te|", "Text", ""),
        (C, "int count = 1;\nConsole.Write(cou|)", "count", ""),
        (C, "class A { int _total; void F() { _to| } }", "_total", ""),
        (C, "class A { pub| }", "public", ""),
        (C, "class P { public string Ad {get;set;} = \"\"; }\nclass B { P p = new P { A| }; }", "Ad", ""),
        (C, "[Obso|]\nclass A { }", "Obsolete", ""),
        (C, "class A { protected void Salam(){} }\nclass B : A { void F() { base.Sal| } }", "Salam", ""),
        (C, "var day = DayOfWeek.Mon|", "Monday", ""),
        (C, "var b = new StringBui|", "StringBuilder", ""),
        (C, "var arr = new[] { 1 };\narr.Leng|", "Length", ""),
        (C, "int na|", "", "*"),
        (C, "var s = \"Cons|\";", "", "*"),
        (C, "// Cons|", "", "*"),
        (C, "class Ye|", "", "*"),
        (C, "var x = 12|", "", "*"),
        (C, "int a = 1;\nConsole.Write(b|);\nint bal = 2;", "", "bal"),
        (C, "var s = $\"{Math.Ma|}\";", "Max", ""),
        (P, "pri|", "print", ""),
        (P, "import math\nmath.sq|", "sqrt", ""),
        (P, "import os\nos.path.jo|", "join", ""),
        (P, "items = []\nitems.app|", "append", ""),
        (P, "s = 'a'\ns.upp|", "upper", ""),
        (P, "'a,b'.spl|", "split", ""),
        (P, "def f(ad: str):\n    ad.low|", "lower", ""),
        (P, "class A:\n    def __init__(self):\n        self.total = 0\n    def topla(self):\n        self.to|", "total", ""),
        (P, "class A:\n    def salam(self):\n        pass\na = A()\na.sal|", "salam", ""),
        (P, "from math import sq|", "sqrt", ""),
        (P, "import js|", "json", ""),
        (P, "def f():\n    counter = 1\n    cou|", "counter", ""),
        (P, "def f():\n    gizli = 1\ng|", "", "gizli"),
        (P, "for i in ran|", "range", ""),
        (P, "x2 = []\nx2.ext|", "extend", ""),
        (P, "def f():\r\n    ad = 'Elvin'\r\n    ad.tit|\r\n", "title", ""),
        (P, "e = '😀'\npri|", "print", ""),
        (P, "x = 'pri|'", "", "*"),
        (P, "# pri|", "", "*"),
        (P, "def ye|", "", "*"),
        (J, "console.lo|", "log", ""),
        (J, "Math.flo|", "floor", ""),
        (J, "const list = [];\nlist.pu|", "push", ""),
        (J, "const s = 'a';\ns.toUp|", "toUpperCase", ""),
        (J, "const m = new Map();\nm.ge|", "get", ""),
        (J, "class A { constructor() { this.total = 0; }\n salam() { }\n}\nconst a = new A();\na.sal|", "salam", ""),
        (J, "class A { constructor() { this.total = 0; }\n f() {\n  this.to|\n }\n}", "total", ""),
        (J, "const user = { ad: 'Elvin', yas: 30 };\nuser.ya|", "yas", ""),
        (J, "const fs = require('fs');\nfs.readF|", "readFileSync", ""),
        (J, "document.querySel|", "querySelector", ""),
        (J, "const total = 1;\ntot|", "total", ""),
        (J, "fun|", "function", ""),
        (J, "const s = `pri|`", "", "*"),
        (J, "// con|", "", "*"),
        (J, "const ye|", "", "*"),
        (N, "{\"a\": tr|}", "true", ""),
        (N, "[{\"qiymet\": 1}, {\"qi|\"}]", "qiymet", ""),
    };

    public static async Task<int> Run(string folder)
    {
        var times = new Dictionary<Lang, List<long>>();
        foreach (var (lang, source, want, no) in Cases)
        {
            var caret = source.IndexOf('|');
            var text = source.Remove(caret, 1);
            var watch = Stopwatch.StartNew();
            var list = await Completer.Complete(text, lang, null, caret, false, default);
            if (!times.ContainsKey(lang)) times[lang] = new();
            times[lang].Add(watch.ElapsedMilliseconds);

            var shown = list == null ? new() : Completer.Filter(list.Items, text[list.Start..caret]);
            var names = shown.Select(i => i.Label).ToList();
            if (no == "*") Check(names.Count == 0, $"siyahı açılmamalıdır: {source} -> {string.Join(",", names.Take(6))}");
            else
            {
                if (want.Length > 0) Check(names.Take(5).Contains(want), $"{source} -> {want} yoxdur: {string.Join(",", names.Take(6))}");
                else Check(names.Count > 0, $"siyahı boşdur: {source}");
                if (no.Length > 0) Check(!names.Contains(no), $"{source} -> {no} olmamalıdır");
            }
        }

        var code = "var b = new StringBui";
        var completed = (await Completer.Complete(code, C, null, code.Length, false, default))!;
        var builder = Completer.Filter(completed.Items, "StringBui").First(i => i.Label == "StringBuilder");
        Check(builder.Namespace == "System.Text", "using-siz tip öz using-i ilə gəlir");

        SearchTests();
        await UnsavedTabs(folder);

        Console.WriteLine($"FUNKSİYA KEÇDİ {_passed} / {_passed + _failed}");
        foreach (var (lang, ms) in times) Console.WriteLine($"tamamlama {lang}: median {ms.Order().ElementAt(ms.Count / 2)} ms, max {ms.Max()} ms");
        return _failed;
    }

    static void SearchTests()
    {
        string Replace(string text, string query, string with, SearchOptions options)
        {
            var found = Search.Find(text, query, options);
            return TextEdits.Apply(text, Enumerable.Range(0, found.Matches.Count).Select(i => Search.Replacement(found, i, with)));
        }
        SearchOptions plain = new(false, false, false), exact = new(true, false, false), word = new(false, true, false), regex = new(false, false, true);

        Check(Replace("Ad ad AD", "ad", "x", plain) == "x x x", "hərf fərqsiz");
        Check(Replace("Ad ad AD", "ad", "x", exact) == "Ad x AD", "hərf fərqli");
        Check(Replace("ad adlar _ad ad.", "ad", "x", word) == "x adlar _ad x.", "tam söz");
        Check(Replace("siyahı siyahılar", "siyahı", "list", word) == "list siyahılar", "Azərbaycan hərfləri");
        Check(Replace("a.b axb", "a.b", "Z", plain) == "Z axb", "adi axtarışda nöqtə regex deyil");
        Check(Replace("a b", "b", "$1\\n", plain) == "a $1\\n", "adi əvəzdə $ və \\ olduğu kimi");
        Check(Replace("bir\r\niki\r\nüç", "$", ";", regex) == "bir;\r\niki;\r\nüç;", "regex $ CRLF ilə");
        Check(Replace("bir\r\niki\r\n", @"r\ni", "X", regex) == "biXki\r\n", "regex \\n CRLF tapır");
        Check(Replace("a=1\r\nb=2", @"^(\w)=(\d)", "$2=$1", regex) == "1=a\r\n2=b", "regex qrupları");
        Check(Replace("a,b", ",", @",\n", regex) == "a,\r\nb", "əvəzdə \\n");
        Check(Search.Find("abc", "(", regex).Error != null, "səhv regex çökdürmür");
        var watch = Stopwatch.StartNew();
        var heavy = Search.Find(new string('a', 40) + "!", "(a+)+$", regex);
        Check(heavy.Error != null && heavy.Matches.Count == 0 && watch.ElapsedMilliseconds < 2000, "ağır regex dayandırılır");
    }

    static async Task UnsavedTabs(string folder)
    {
        var root = Path.Combine(folder, "tabs " + Guid.NewGuid().ToString("N")[..6]);
        string Put(string relative, string text)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }
        string Project(string extra) =>
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup>{extra}</ItemGroup></Project>";

        Put("Alt/Alt.csproj", Project(""));
        var bottom = Put("Alt/Dib.cs", "namespace Alt; public class Dib { }");
        Put("Lib/Lib.csproj", Project("<ProjectReference Include=\"..\\Alt\\Alt.csproj\" />"));
        var lib = Put("Lib/Orta.cs", "namespace Lib; public class Orta { }");
        Put("App/App.csproj", Project("<ProjectReference Include=\"..\\Lib\\Lib.csproj\" />"));
        var same = Put("App/Yan.cs", "namespace App; public class Yan { }");
        const string main = "namespace App; class Main { void F() { new Yan().A(); new Lib.Orta().B(); new Alt.Dib().C(); } }";
        var file = Put("App/Main.cs", main);

        async Task<int> Errors() => (await Engine.AnalyzeFile(main, C, file)).Problems.Count(p => p.Severity == Severity.Error);

        Check(await Errors() == 3, "diskdəki halda 3 xəta");
        Sezryn.Analysis.Projects.Workspace.SetOpen(same, "namespace App; public class Yan { public void A() { } }");
        Check(await Errors() == 2, "eyni layihədəki saxlanmamış tab");
        Sezryn.Analysis.Projects.Workspace.SetOpen(lib, "namespace Lib; public class Orta { public void B() { } }");
        Check(await Errors() == 1, "istinad layihədəki saxlanmamış tab");
        Sezryn.Analysis.Projects.Workspace.SetOpen(bottom, "namespace Alt; public class Dib { public void C() { } }");
        Check(await Errors() == 0, "iki pillə aşağıdakı saxlanmamış tab");

        var typing = main.Replace("new Lib.Orta().B();", "new Lib.Orta().");
        var at = typing.IndexOf("Orta().", StringComparison.Ordinal) + 7;
        var list = await Completer.Complete(typing, C, file, at, false, default);
        Check(list != null && list.Items.Any(i => i.Label == "B"), "tamamlama saxlanmamış metodu görür");

        foreach (var path in new[] { same, lib, bottom }) Sezryn.Analysis.Projects.Workspace.SetOpen(path, null);
        Check(await Errors() == 3, "tab bağlananda diskdəki hal qayıdır");
    }

    /// <summary>Real kodda adı silib ilk iki hərflə tamamlamanı yoxlayır. Fayllara yazmır.</summary>
    public static async Task<int> Real(string[] projects)
    {
        var random = new Random(11);
        var times = new List<long>();
        int total = 0, top1 = 0, top5 = 0, listed = 0, dotted = 0, dottedListed = 0, crashes = 0;

        foreach (var csproj in projects)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(csproj))!;
            foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(@"\obj\") || file.Contains(@"\bin\") || file.Contains(@"\Backup\") || file.Contains(@"\app\")) continue;
                var text = File.ReadAllText(file);
                var names = CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Where(n => n.Identifier.Text.Length >= 3 && n.Identifier.Text is not ("var" or "nameof" or "global" or "dynamic")
                                && n.Parent is not (NameColonSyntax or NameEqualsSyntax) && !n.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Any(ns => ns.Name.Span.Contains(n.Span)))
                    .OrderBy(_ => random.Next()).Take(8);

                var index = 0;
                foreach (var name in names)
                {
                    var word = name.Identifier.Text;
                    var start = name.SpanStart;
                    var dot = start > 0 && text[start - 1] == '.';
                    var typed = dot && index % 4 == 0 ? "" : word[..2];
                    // yarısı sətir sonunda yazılır, yarısı mövcud kodun içində
                    var end = start + name.Span.Length;
                    var tail = end;
                    if (index++ % 2 == 0)
                    {
                        var eol = text.IndexOfAny(new[] { '\r', '\n' }, end);
                        var rest = text[end..(eol < 0 ? text.Length : eol)];
                        if (rest.Count(c => c == '{') == rest.Count(c => c == '}')) tail = eol < 0 ? text.Length : eol;
                    }
                    var edited = text[..start] + typed + text[tail..];
                    try
                    {
                        var watch = Stopwatch.StartNew();
                        var list = await Completer.Complete(edited, C, file, start + typed.Length, false, default);
                        times.Add(watch.ElapsedMilliseconds);
                        total++;
                        if (dot) dotted++;
                        var all = list == null ? new() : Completer.Filter(list.Items, typed, int.MaxValue).Select(i => i.Label).ToList();
                        var at = all.IndexOf(word);
                        if (at < 0 && word.EndsWith("Attribute")) at = all.IndexOf(word[..^9]);
                        if (at < 0)
                        {
                            Console.WriteLine($"   YOX {Path.GetFileName(file)}:{Engine.LineAt(text, start)} {word} [{(tail == end ? "orta" : "son")}] :: {text[(start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1)..end].Trim()}");
                            continue;
                        }
                        listed++;
                        if (dot) dottedListed++;
                        if (typed.Length == 0 || at == 0) top1++;
                        if (typed.Length == 0 || at < 5) top5++;
                    }
                    catch (Exception e)
                    {
                        crashes++;
                        Console.WriteLine($"   ÇÖKDÜ {Path.GetFileName(file)}: {e.Message}");
                    }
                }
            }
        }
        times.Sort();
        Console.WriteLine($"TAMAMLAMA {total}: siyahıda {listed}, ilk 5-də {top5}, birinci {top1}; nöqtədən sonra {dottedListed}/{dotted}; çökmə {crashes}");
        Console.WriteLine($"VAXT median {times[times.Count / 2]} ms, p95 {times[times.Count * 95 / 100]} ms, max {times[^1]} ms");
        return crashes;
    }
}
