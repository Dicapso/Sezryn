using System.Diagnostics;
using Sezryn.Analysis;

const Lang C = Lang.CSharp, P = Lang.Python, J = Lang.JavaScript, N = Lang.Json;
Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.FirstOrDefault() == "--ui") return UiTest.Run(args[1]);
if (args.FirstOrDefault() == "--ui-project") return UiTest.RunProject(args[1], args[2]);
if (args.FirstOrDefault() == "--features") return await FeatureTests.Run(args[1]);
if (args.FirstOrDefault() == "--complete-real") return await FeatureTests.Real(args.Skip(1).ToArray());
if (args.FirstOrDefault() == "--robust") return await RobustnessTests.Run(args[1], args.Skip(2).ToArray());
if (args.FirstOrDefault() == "--languages") return await LanguageTests.Run(args[1], args.Skip(2).ToArray());
if (args.FirstOrDefault() == "--sqlui") return SqlUiTest.Run(args[1]);
if (args.FirstOrDefault() == "--sqllive") return await LiveSqlTests.Run(args[1]);
if (args.FirstOrDefault() == "--sqlui-live") return LiveSqlUiTest.Run(args[1], args[2]);
if (args.FirstOrDefault() == "--repro") return ReproSqlTest.Run(args[1]);
if (args.FirstOrDefault() == "--exec") return await ExecutionTests.Run(args[1]);
if (args.FirstOrDefault() == "--brand") return BrandTest.Run(args[1]);
if (args.FirstOrDefault() == "--session") return SessionTest.Run(args[1]);
if (args.FirstOrDefault() == "--theme") return ThemeTest.Run(args[1]);
if (args.FirstOrDefault() == "--keys") return KeyboardTest.Run(args[1]);
if (args.FirstOrDefault() == "--scenarios") return await ScenarioTests.Run(args[1]);
if (args.FirstOrDefault() == "--projects") return await ProjectTests.Run(args.Skip(1).ToArray());

// səhv kod -> "Hamısını düzəlt" və ya birinci təklifdən sonra gözlənilən kod
var broken = new (Lang, string, string)[]
{
    (C, "Consol.WriteLine(1);", "Console.WriteLine(1);"),
    (C, "Console.WritLine(1);", "Console.WriteLine(1);"),
    (C, "int x = 1\nConsole.Write(x);", "int x = 1;\nConsole.Write(x);"),
    (C, "pubic class A { }", "public class A { }"),
    (C, "class A { int F() { retrun 1; } }", "class A { int F() { return 1; } }"),
    (C, "class A { pubilc void F() { } }", "class A { public void F() { } }"),
    (C, "class A { public statc void F() { } }", "class A { public static void F() { } }"),
    (C, "int i = 0;\nwhlie (i < 3) { i++; }", "int i = 0;\nwhile (i < 3) { i++; }"),
    (C, "stirng s = \"a\";\nConsole.Write(s);", "string s = \"a\";\nConsole.Write(s);"),
    (C, "var count = 1;\nConsole.Write(cuont);", "var count = 1;\nConsole.Write(count);"),
    (C, "var a = new List<int>();\na.Ad(1);", "var a = new List<int>();\na.Add(1);"),
    (C, "foreahc (var i in new[] {1}) { Console.Write(i); }", "foreach (var i in new[] {1}) { Console.Write(i); }"),
    (C, "bool b = True;\nConsole.Write(b);", "bool b = true;\nConsole.Write(b);"),
    (C, "print(1);", "Console.WriteLine(1);"),
    (C, "int x = 1\nConsole.WritLine(x);", "int x = 1;\nConsole.WriteLine(x);"),
    (C, "Console.Write(“salam”);", "Console.Write(\"salam\");"),
    (C, "Console.Write(1)；", "Console.Write(1);"),
    (C, "Cоnsole.Write(1);", "Console.Write(1);"),
    (C, "string s = 'salam';\nConsole.Write(s);", "string s = \"salam\";\nConsole.Write(s);"),
    (C, "float f = 1.5;\nConsole.Write(f);", "float f = 1.5f;\nConsole.Write(f);"),
    (C, "int x = 1;\nif (x = 1) { }", "int x = 1;\nif (x == 1) { }"),
    (C, "var b = new StringBuilder();\nConsole.Write(b);", "using System.Text;\r\nvar b = new StringBuilder();\nConsole.Write(b);"),
    (C, "Console.Write((1 + 2);", "Console.Write((1 + 2));"),
    (P, "pritn(1)", "print(1)"),
    (P, "dfe f():\n    pass", "def f():\n    pass"),
    (P, "def f():\n    retrun 1", "def f():\n    return 1"),
    (P, "improt os", "import os"),
    (P, "for i in range(3)\n    print(i)", "for i in range(3):\n    print(i)"),
    (P, "fro i in range(3):\n    print(i)", "for i in range(3):\n    print(i)"),
    (P, "if 1:\nprint(1)", "if 1:\n    print(1)"),
    (P, "x = 1\nif x = 1:\n    pass", "x = 1\nif x == 1:\n    pass"),
    (P, "a = true", "a = True"),
    (P, "print 'salam'", "print('salam')"),
    (P, "import math\nprint(math.sqtr(4))", "import math\nprint(math.sqrt(4))"),
    (P, "items = []\nitems.apend(1)", "items = []\nitems.append(1)"),
    (P, "count = 1\nprint(cuont)", "count = 1\nprint(count)"),
    (P, "a = b = 1\nif a && b:\n    pass", "a = b = 1\nif a and b:\n    pass"),
    (P, "a = 1\nif a:\n    pass\nelse if a:\n    pass", "a = 1\nif a:\n    pass\nelif a:\n    pass"),
    (P, "print(“Bakı”)", "print(\"Bakı\")"),
    (P, "a = 5 − 2", "a = 5 - 2"),
    (P, "dfe f()\n    retrun 1\npritn(f())", "def f():\n    return 1\nprint(f())"),
    (P, "s = '😀'; pritn(s)", "s = '😀'; print(s)"),
    (P, "pritn(1)\r\npritn(2)\r\n", "print(1)\r\nprint(2)\r\n"),
    (J, "console.lgo(1);", "console.log(1);"),
    (J, "fucntion f() { }", "function f() { }"),
    (J, "cosnt x = 1;", "const x = 1;"),
    (J, "function f() { retrun 1; }", "function f() { return 1; }"),
    (J, "const total = 1;\nconsole.log(totla);", "const total = 1;\nconsole.log(total);"),
    (J, "Math.flor(1.2);", "Math.floor(1.2);"),
    (J, "consle.log(1);", "console.log(1);"),
    (J, "const el = document.getElementByID('a');", "const el = document.getElementById('a');"),
    (J, "let i = 0;\nwhiel (i < 2) { i++; }", "let i = 0;\nwhile (i < 2) { i++; }"),
    (N, "{\"a\": 1,}", "{\"a\": 1}"),
    (N, "{a: ture}", "{\"a\": true}"),
    (N, "{\"a\": 1\n\"b\": 2}", "{\"a\": 1,\n\"b\": 2}"),
    (N, "{'a': None}", "{\"a\": null}"),
};

// düzgün kodda heç bir xəta olmamalıdır
var clean = new (Lang, string)[]
{
    (C, "var ad = \"Elvin “sitat” – test\";\nConsole.WriteLine($\"Salam {ad}\"); // ( şərh"),
    (C, "var s = true;\nConsole.Write($\"a: {(s ? \"—\" : \"…\")} (\");"),
    (C, "var x = 1;\nConsole.Write($@\"C:\\{x} \"\"(\"\" {{ – }}\");"),
    (C, "var r = \"\"\"\n  “xam” ( mətn\n  \"\"\";\nConsole.Write(r + '\"');"),
    (C, "object? o = 1;\nConsole.Write(o?.ToString()?.Length);"),
    (C, "class A { public int Topla(int a, int b) => a + b; }"),
    (C, "var yol = @\"C:\\qovluq\\\";\nConsole.Write(yol);"),
    (C, "var d = new Dictionary<string,int> { [\"a\"] = 1 };\nConsole.Write(d.Count);"),
    (P, "class A:\n    x = 1\n    def f(self, *a, **k):\n        return [i for i in a]\nprint(A().f(1))"),
    (P, "try:\n    pass\nexcept Exception as e:\n    print(e)"),
    (P, "match [1, 2]:\n    case [first, *rest]:\n        print(first, rest)"),
    (P, "import math\nad = 'Elvin – “sitat”'\nprint(ad.upper(), math.pi, (lambda z: z)(1))"),
    (P, "def xal(siyahı):\n    cəm = sum(siyahı)\n    return cəm"),
    (P, "from enum import IntEnum, global_enum\n@global_enum\nclass Ay(IntEnum):\n    YANVAR = 1\nprint(YANVAR)"),
    (J, "const list = [1, 2];\nfor (const item of list) { console.log(item); }"),
    (J, "class A { constructor(value) { this.value = value; } }\nconst r = /[(]+/g;\nconsole.log(new A(r));"),
    (J, "const fs = require('fs');\nconst f = (a, b) => a + b;\nfs.existsSync(`${f(1, 2)}`);"),
    (J, "import path from 'path';\nexport const p = path.join('a', 'b');"),
    (N, "{\"a\": [1, -2.5, 1e-3, true, null], \"b\": {}}"),
};

int passed = 0, failed = 0;
void Report(bool ok, string detail)
{
    if (ok) { passed++; return; }
    failed++;
    Console.WriteLine("FAIL " + detail.Replace("\r", "").Replace("\n", "⏎"));
}

var times = new Dictionary<Lang, List<long>>();
foreach (var (lang, source, expected) in broken)
{
    var watch = Stopwatch.StartNew();
    var found = await Engine.Analyze(source, lang);
    if (!times.ContainsKey(lang)) times[lang] = new();
    times[lang].Add(watch.ElapsedMilliseconds);

    var all = TextEdits.Apply(source, TextEdits.SafeEdits(found));
    var first = found.SelectMany(p => p.Fixes).FirstOrDefault();
    var one = first == null ? source : TextEdits.Apply(source, first.Edits);
    Report(found.Count > 0 && (all == expected || one == expected),
        $"[{lang}] {source} -> {all} :: {string.Join(" | ", found.Select(p => p.Message + " => " + string.Join("/", p.Fixes.Select(f => f.Title))))}");
}
foreach (var (lang, source) in clean)
{
    var found = await Engine.Analyze(source, lang);
    Report(found.Count == 0, $"[yalançı xəta {lang}] {source} :: {string.Join(" | ", found.Select(p => p.Message))}");
}
// kodlaşdırma: oxunan fayl eyni baytlarla geri yazılmalıdır
foreach (var (name, bytes) in new (string, byte[])[]
{
    ("UTF-8", "Salam, dünya ə\r\n"u8.ToArray()),
    ("UTF-8 BOM", [0xEF, 0xBB, 0xBF, .. "ə ş ğ\n"u8.ToArray()]),
    ("UTF-16 LE BOM", [0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes("ə x = 1;\r\n")]),
    ("UTF-16 BE BOM", [0xFE, 0xFF, .. System.Text.Encoding.BigEndianUnicode.GetBytes("ə x = 1;\r\n")]),
    ("UTF-16 LE", System.Text.Encoding.Unicode.GetBytes("int x = 1;\r\nvar y = 2;\r\n")),
    ("Windows-", [(byte)'a', (byte)'b', 0xE7, (byte)'d', (byte)'\n']),
})
{
    var (text, encoding) = Sezryn.Editor.TextFile.Decode(bytes);
    Report(Sezryn.Editor.TextFile.Name(encoding).StartsWith(name) && Sezryn.Editor.TextFile.Encode(text, encoding).SequenceEqual(bytes),
        $"[kodlaşdırma] {name}: {Sezryn.Editor.TextFile.Name(encoding)} “{text}”");
}
Report(Throws<InvalidDataException>(() => Sezryn.Editor.TextFile.Decode([0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x01])), "[kodlaşdırma] ikili fayl açılmır");
Report(Throws<System.Text.EncoderFallbackException>(() => Sezryn.Editor.TextFile.Encode("ab ə 😀", Sezryn.Editor.TextFile.Legacy)),
    "[kodlaşdırma] köhnə kod səhifəsində olmayan simvol səssizcə ? olmur");

// hissə-hissə skan: təsadüfi redaktələrdən sonra tokenlər tam skanla eyni olmalıdır
foreach (var (lang, seed) in new[]
{
    (C, "class A\r\n{\r\n    /* blok\r\n       şərh */ string s = $\"x {a} y\"; var r = @\"c:\\d\"\"e\";\r\n    // sətir\r\n    int M() => 1 + 2;\r\n    var raw = \"\"\"\r\n      xam\r\n      \"\"\";\r\n}\r\n"),
    (P, "def f(x):\n    '''sənəd\n    sətri'''\n    return x  # şərh\ns = \"a\\\"b\"\n"),
    (J, "const a = b / c / d;\nconst r = /[/]x/g.test(s);\nconst t = `a ${x ? `b` : ''} c`;\n/* çox\nsətir */ f(a, /re/);\n"),
    (N, "{\"a\": [1, 2.5, true, null], \"b\": \"x\\\"y\"}\n"),
    (Lang.Sql, "SELECT N'ə''x', [a]]b], \"c\" FROM t -- şərh\r\n/* xarici /* daxili */ */ WHERE @x = 1.5 AND #t IS NULL;\r\n"),
    (Lang.PowerShell, "<# blok #>\r\n$x = Get-ChildItem -Path 'a''b' | Where { $_.Length -gt 1 } # şərh\r\n$s = @\"\r\nyaz $x\r\n\"@\r\nWrite-Host \"a`\"b\" ${env:PATH}\r\n"),
})
{
    var random = new Random(7);
    string[] pieces = ["\"", "'", "/*", "*/", "//", "\n", "\r\n", "`", "${", "}", "{", "/", "#", "x", " ", "\"\"\"", "'''", "@", "$", "1", "(", "=", "\\", "--", "<#", "#>", "@\"", "\"@", "-", "N'", "[", "]"];
    var text = string.Concat(Enumerable.Repeat(seed, 6));
    // kiçik pəncərə: pəncərənin sonunda kəsilən tokenlər və pəncərənin böyüməsi də yoxlanır
    Sezryn.Editor.TokenList.Window = 40;
    var list = new Sezryn.Editor.TokenList();
    list.Reset(Lexer.Scan(text, lang));
    var bad = "";
    for (var round = 0; round < 1500 && bad == ""; round++)
    {
        var offset = random.Next(text.Length + 1);
        var removed = random.Next(4) == 0 ? Math.Min(random.Next(1, 8), text.Length - offset) : 0;
        var inserted = random.Next(5) == 0 ? "" : pieces[random.Next(pieces.Length)];
        if (removed == 0 && inserted.Length == 0) continue;
        text = text.Remove(offset, removed).Insert(offset, inserted);
        list.Update(new ICSharpCode.AvalonEdit.Document.StringTextSource(text), lang, offset, removed, inserted.Length);
        if (round % 97 == 0) list.Materialize();
        var full = Lexer.Scan(text, lang);
        if (!list.SequenceEqual(full))
        {
            var d = Enumerable.Range(0, Math.Min(full.Count, list.Count)).FirstOrDefault(i => full[i] != list[i]);
            bad = $" (redaktə {round}: {offset}, -{removed}, +“{inserted}”, say {list.Count}/{full.Count}, #{d}: {list.ElementAtOrDefault(d)} ≠ {full.ElementAtOrDefault(d)}, uzunluq {text.Length})";
        }
    }
    Report(bad == "", $"[hissəli skan] {lang}: təsadüfi redaktələrdən sonra tokenlər tam skanla eynidir{bad}");
}

static bool Throws<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (T) { return true; }
}

Console.WriteLine($"KEÇDİ {passed} / {passed + failed}");
foreach (var (lang, ms) in times) Console.WriteLine($"{lang}: median {ms.Order().ElementAt(ms.Count / 2)} ms, max {ms.Max()} ms");

// arqument kimi verilən real, işlək fayllar: çıxan hər xəta yalançıdır
foreach (var file in args.Where(File.Exists))
{
    var lang = Path.GetExtension(file) switch { ".py" => P, ".json" => N, ".cs" => C, _ => J };
    var watch = Stopwatch.StartNew();
    var found = await Engine.Analyze(File.ReadAllText(file), lang);
    Console.WriteLine($"REAL {Path.GetFileName(file)}: {found.Count} tapıntı, {watch.ElapsedMilliseconds} ms  {string.Join(" | ", found.Take(5).Select(p => Engine.LineAt(File.ReadAllText(file), p.Start) + ":" + p.Message))}");
}
return failed == 0 ? 0 : 1;
