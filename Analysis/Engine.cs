namespace Sezryn.Analysis;

public record Analyzed(List<Problem> Problems, Projects.ProjectInfo? Project);

public static class Engine
{
    public static async Task<List<Problem>> Analyze(string text, Lang lang, CancellationToken ct = default) =>
        (await AnalyzeFile(text, lang, null, ct)).Problems;

    /// <param name="path">Verilirsə, C# faylı öz layihəsinin kontekstində yoxlanılır.</param>
    /// <param name="context">SQL üçün aktiv bağlantı.</param>
    public static Task<Analyzed> AnalyzeFile(string text, Lang lang, string? path, CancellationToken ct = default, object? context = null) => Task.Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(text)) return new Analyzed(new List<Problem>(), null);
        Projects.ProjectInfo? project = null;

        // Simvolları virtual düzəldirik ki, bir səhv simvol qalan xətaları gizlətməsin
        var symbols = SymbolChecker.Check(text, lang);
        var edits = TextEdits.SafeEdits(symbols);
        foreach (var p in symbols.Where(p => p.Repair && p.Fixes.Count > 0))
            if (!edits.Any(e => p.Fixes[0].Edits.Any(x => x.Start == e.Start))) edits.AddRange(p.Fixes[0].Edits);
        var repaired = TextEdits.Apply(text, edits);

        var found = lang switch
        {
            Lang.CSharp => CSharpAnalyzer.Analyze(repaired, path, ct, out project),
            Lang.Json => JsonAnalyzer.Analyze(repaired),
            Lang.Sql => await Sql.SqlAnalyzer.Analyze(repaired, context as Sql.SqlSession, ct),
            Lang.PowerShell => await PowerShellAnalyzer.Analyze(repaired, ct),
            Lang.Xml => Markup.MarkupAnalyzer.Analyze(repaired, false),
            Lang.Html => Markup.MarkupAnalyzer.Analyze(repaired, true),
            Lang.Css => Markup.CssAnalyzer.Analyze(repaired),
            _ => await ScriptAnalyzer.Analyze(repaired, lang, ct),
        };

        int Map(int pos) => Math.Clamp(TextEdits.ToOriginal(pos, edits), 0, text.Length);
        var result = new List<Problem>(symbols);
        foreach (var p in found)
        {
            var start = Map(p.Start);
            var line = LineAt(text, start);
            // mötərizə xətasının törətdiyi təkrar xəta
            if (p.Fixes.Count == 0 && symbols.Any(s => LineAt(text, s.Start) == line)) continue;
            result.Add(p with
            {
                Start = start,
                Length = Math.Max(0, Map(p.Start + p.Length) - start),
                Fixes = p.Fixes.Select(f => f with
                {
                    Edits = f.Edits.Select(e => { var a = Map(e.Start); return new Edit(a, Math.Max(0, Map(e.Start + e.Length) - a), e.Text); }).ToArray()
                }).ToList(),
            });
        }
        var advised = result.Select(p => p.Advice != null ? p : p with { Advice = Advice.For(lang, p.Message) });
        return new Analyzed(advised.OrderBy(p => p.Start).ToList(), project);
    }, ct);

    public static int LineAt(string text, int pos) => text.AsSpan(0, Math.Min(pos, text.Length)).Count('\n') + 1;
}
