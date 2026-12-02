using System.Diagnostics;
using Sezryn.Analysis;

/// <summary>
/// Yığılan real layihələr: 1) hər faylda sıfır xəta olmalıdır,
/// 2) yaddaşda salınan yazı səhvi tapılıb düzəldilməlidir. Fayllara yazmır.
/// </summary>
static class ProjectTests
{
    public static async Task<int> Run(string[] args)
    {
        var mutate = args.Contains("--mutate");
        int bad = 0, files = 0;
        var partial = new List<string>();
        var random = new Random(7);
        int made = 0, detected = 0, offered = 0, first = 0, wrongSafe = 0;
        var editTimes = new List<long>();

        foreach (var csproj in args.Where(a => a.EndsWith(".csproj")))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(csproj))!;
            var sources = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\") && !f.Contains(@"\Backup\")).ToList();
            int errors = 0, warnings = 0, checkedFiles = 0;
            long coldest = 0;
            string? reason = null;

            foreach (var file in sources)
            {
                var text = File.ReadAllText(file);
                var watch = Stopwatch.StartNew();
                var (found, project) = await Engine.AnalyzeFile(text, Lang.CSharp, file);
                coldest = Math.Max(coldest, watch.ElapsedMilliseconds);
                if (project == null || Path.GetFullPath(project.FilePath) != Path.GetFullPath(csproj)) continue;
                files++; checkedFiles++;
                if (!project.Complete) reason = string.Join("; ", project.Missing.Take(3));

                var red = found.Where(p => p.Severity == Severity.Error).ToList();
                errors += red.Count;
                warnings += found.Count - red.Count;
                foreach (var p in red.Take(4))
                    Console.WriteLine($"   ERR {Path.GetFileName(file)}:{Engine.LineAt(text, p.Start)} {p.Message}");
                foreach (var p in found.Where(p => p.Severity == Severity.Warning).Take(2))
                    Console.WriteLine($"   warn {Path.GetFileName(file)}:{Engine.LineAt(text, p.Start)} {p.Message}");

                if (!mutate || !project.Complete || red.Count > 0) continue;
                // üzv adında qonşu iki hərfin yerini dəyişirik
                var tokens = Lexer.Scan(text, Lang.CSharp);
                var spots = Enumerable.Range(1, Math.Max(0, tokens.Count - 1))
                    .Where(i => tokens[i].Kind == Kind.Word && tokens[i].Length >= 5 && text[tokens[i - 1].Start] == '.'
                                && text[tokens[i].Start + 2] != text[tokens[i].Start + 3]
                                && !text[..tokens[i].Start].Split('\n')[^1].TrimStart().StartsWith("namespace"))
                    .OrderBy(_ => random.Next()).Take(3);
                foreach (var i in spots)
                {
                    var t = tokens[i];
                    var word = text.Substring(t.Start, t.Length);
                    var typo = word[..2] + word[3] + word[2] + word[4..];
                    var broken = text[..t.Start] + typo + text[(t.Start + t.Length)..];
                    watch.Restart();
                    var result = (await Engine.AnalyzeFile(broken, Lang.CSharp, file)).Problems;
                    editTimes.Add(watch.ElapsedMilliseconds);
                    if (!result.Any(p => p.Severity == Severity.Error)) continue;   // sətirdəki ad və s.
                    made++;
                    var line = Engine.LineAt(text, t.Start);
                    var here = result.Where(p => Engine.LineAt(broken, p.Start) == line).ToList();
                    if (here.Count > 0) detected++;
                    var fixes = here.SelectMany(p => p.Fixes).ToList();
                    if (fixes.Any(f => TextEdits.Apply(broken, f.Edits) == text)) offered++;
                    if (fixes.Count > 0 && TextEdits.Apply(broken, fixes[0].Edits) == text) first++;
                    else if (fixes.Count == 0 || !fixes.Any(f => TextEdits.Apply(broken, f.Edits) == text))
                        Console.WriteLine($"   MISS {Path.GetFileName(file)}:{line} {word}->{typo} :: {string.Join("/", here.Select(p => p.Message))}");
                    var safe = TextEdits.SafeEdits(result);
                    if (safe.Count > 0 && TextEdits.Apply(broken, safe) != text) { wrongSafe++; Console.WriteLine($"   UNSAFE {Path.GetFileName(file)}:{line} {word}->{typo} :: " + string.Join(" | ", result.Where(p => p.Fixes.Count > 0).Select(p => Engine.LineAt(broken, p.Start) + " " + p.Message + " => " + string.Join("/", p.Fixes.Select(f => f.Title + (f.Safe ? "!" : "")))))); }
                }
            }
            if (reason != null) partial.Add(Path.GetFileName(csproj) + ": " + reason);
            bad += errors;
            Console.WriteLine($"PROJECT {Path.GetFileName(csproj)}: {checkedFiles} fayl, {errors} xəta, {warnings} xəbərdarlıq, ən yavaş {coldest} ms{(reason == null ? "" : ", yalnız sintaksis: " + reason)}");
        }

        Console.WriteLine($"CƏMİ {files} fayl, {bad} xəta, natamam layihə: {partial.Count}");
        if (made > 0)
        {
            editTimes.Sort();
            Console.WriteLine($"MUTASİYA {made}: tapıldı {detected}, düzgün variant təklifdə {offered}, birinci yerdə {first}, F8 səhv düzəltdi {wrongSafe}");
            Console.WriteLine($"REDAKTƏ median {editTimes[editTimes.Count / 2]} ms, p95 {editTimes[editTimes.Count * 95 / 100]} ms, max {editTimes[^1]} ms");
        }
        return bad == 0 ? 0 : 1;
    }
}
