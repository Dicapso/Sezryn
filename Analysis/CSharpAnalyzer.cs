using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sezryn.Analysis;

public static class CSharpAnalyzer
{
    static readonly string[] Keys = SyntaxFacts.GetKeywordKinds().Select(SyntaxFacts.GetText)
        .Where(x => x.Length > 1 && !x.StartsWith("__") && char.IsLetter(x[0])).ToArray();

    static readonly Dictionary<string, string> Foreign = new()
    {
        ["elif"] = "else if", ["None"] = "null", ["nil"] = "null", ["True"] = "true", ["False"] = "false",
        ["print"] = "Console.WriteLine", ["def"] = "void", ["function"] = "void", ["let"] = "var",
        ["boolean"] = "bool", ["and"] = "&&", ["or"] = "||",
    };

    static readonly SyntaxTree GlobalUsings = CSharpSyntaxTree.ParseText(
        "global using System; global using System.Collections.Generic; global using System.IO; " +
        "global using System.Linq; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;");

    /// <summary>Sezryn hansı .NET-də işləyirsə, istifadəçi kodu da onunla yığılır və işləyir.</summary>
    static string Tfm => $"net{Environment.Version.Major}.0";

    /// <summary>Roslyn ilə yığılmış program.dll üçün runtimeconfig.json mətni.</summary>
    public static string RuntimeConfig =>
        "{\"runtimeOptions\":{\"tfm\":\"" + Tfm + "\",\"framework\":{\"name\":\"Microsoft.NETCore.App\",\"version\":\"" + Environment.Version.Major + ".0.0\"}}}";

    static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var packs = Path.GetFullPath(Path.Combine(runtime, "../../../packs/Microsoft.NETCore.App.Ref"));
        var refs = Directory.Exists(packs)
            ? Directory.GetDirectories(packs, $"{Environment.Version.Major}.*").OrderByDescending(x => x).Select(x => Path.Combine(x, "ref", Tfm)).FirstOrDefault(Directory.Exists)
            : null;
        var files = refs != null
            ? Directory.GetFiles(refs, "*.dll")
            : ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(';').Where(x => x.StartsWith(runtime)).ToArray();
        return files.Select(x => (MetadataReference)MetadataReference.CreateFromFile(x)).ToArray();
    });

    public static CSharpCompilation Compile(string text, bool run = false)
    {
        var tree = CSharpSyntaxTree.ParseText(text);
        var exe = run || tree.GetRoot().DescendantNodes().OfType<GlobalStatementSyntax>().Any();
        return CSharpCompilation.Create("program", new[] { GlobalUsings, tree }, References.Value,
            new CSharpCompilationOptions(exe ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary));
    }

    /// <summary>Sintaksis səhvi semantik səhvləri gizlədir, ona görə virtual düzəldib təkrar yoxlayırıq.</summary>
    public static List<Problem> Analyze(string text, string? path, CancellationToken ct, out Projects.ProjectInfo? project)
    {
        var scope = CsScope.Create(text, path, ct);
        project = scope.Project;
        var found = Pass(text, scope, ct);
        var edits = TextEdits.SafeEdits(found);
        if (edits.Count == 0) return found;

        int Map(int pos) => Math.Clamp(TextEdits.ToOriginal(pos, edits), 0, text.Length);
        var repaired = TextEdits.Apply(text, edits);
        foreach (var p in Pass(repaired, CsScope.Create(repaired, path, ct), ct))
        {
            int start = Map(p.Start), end = Map(p.Start + p.Length);
            if (p.Fixes.Count == 0 || found.Any(f => f.Start < Math.Max(end, start + 1) && start < f.End)) continue;
            found.Add(new(start, Math.Max(0, end - start), p.Severity, p.Message, p.Fixes.Select(f => f with
            {
                Edits = f.Edits.Select(e => { var a = Map(e.Start); return new Edit(a, Math.Max(0, Map(e.Start + e.Length) - a), e.Text); }).ToArray()
            }).ToList()));
        }
        return found;
    }

    static List<Problem> Pass(string text, CsScope scope, CancellationToken ct)
    {
        var (compilation, tree, model) = (scope.Compilation, scope.Tree, scope.Model);
        var all = scope.Diagnostics(ct);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lines = tree.GetText().Lines;
        int LineOf(Diagnostic d) => lines.GetLineFromPosition(d.Location.SourceSpan.Start).LineNumber;

        // using səhvdirsə aşağıdakı xətalar onun nəticəsidir: avtomatik yalnız using düzəlir
        var usings = tree.GetRoot().DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<UsingDirectiveSyntax>().ToList();
        var brokenUsing = all.Any(d => d.Severity == DiagnosticSeverity.Error && usings.Any(u => u.Span.Contains(d.Location.SourceSpan.Start)));
        var syntax = tree.GetDiagnostics(ct).Select(d => (d.Id, d.Location.SourceSpan)).ToHashSet();
        var result = new List<Problem>();
        var typoLines = new HashSet<int>();
        var budget = 50;   // namizədlər kompilyasiya ilə yoxlanır

        // 1. Yazı səhvləri: bir səhv söz adətən bir neçə kompilyator xətası doğurur
        foreach (var group in all.Where(d => d.Severity == DiagnosticSeverity.Error).GroupBy(LineOf))
        {
            ct.ThrowIfCancellationRequested();
            var syntaxError = group.Any(d => d.Id != "CS1002" && syntax.Contains((d.Id, d.Location.SourceSpan)));
            foreach (var token in tree.GetRoot().DescendantTokens(lines[group.Key].Span).Where(t => lines[group.Key].Span.Contains(t.SpanStart)))
            {
                if (!token.IsKind(SyntaxKind.IdentifierToken) || token.IsMissing) continue;
                var word = token.Text;
                var direct = group.FirstOrDefault(d =>
                    d.Id is "CS0103" or "CS0246" or "CS0234" or "CS1061" or "CS0117" or "CS0426" or "CS0122" or "CS5001" &&
                    d.Location.SourceSpan.IntersectsWith(token.Span) && d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains($"'{word}"));
                if (direct == null && !syntaxError) continue;

                var options = new List<string>();
                if (Foreign.TryGetValue(word, out var known)) options.Add(known);
                if (direct == null) options.AddRange(Similar.Best(word, Keys));
                else
                {
                    var pool = Names(model, token);
                    if (token.Parent?.Parent is AttributeSyntax || token.Parent?.Parent?.Parent is AttributeSyntax)
                        pool = pool.SelectMany(n => n.EndsWith("Attribute") && n.Length > 9 ? new[] { n[..^9], n } : new[] { n });
                    var member = token.Parent?.Parent is MemberAccessExpressionSyntax m && m.Name.Identifier == token;
                    options.AddRange(Similar.Best(word, member ? pool : pool.Concat(Keys), 6));
                }

                var ranked = new List<(string Word, int Errors, int Order)>();
                foreach (var option in options.Distinct())
                {
                    ct.ThrowIfCancellationRequested();
                    if (budget-- <= 0 || clock.ElapsedMilliseconds > 1500)
                    {
                        // yoxlanmağa vaxt qalmadı: təklif var, F8 toxunmur
                        if (direct != null) ranked.Add((option, 0, ranked.Count));
                        continue;
                    }
                    var change = scope.Change(token, option, all, ct);
                    if (change < 0 || (direct != null && change == 0)) ranked.Add((option, change, ranked.Count));
                }

                var fixes = ranked.OrderBy(x => x.Errors).ThenBy(x => x.Order).Take(3)
                    .Select(x => new Fix($"“{x.Word}” ilə əvəz et", new Edit[] { new(token.SpanStart, token.Span.Length, x.Word) }, x.Errors < 0 && (!brokenUsing || usings.Any(u => u.Span.Contains(token.SpanStart))))).ToList();

                if (!brokenUsing && direct?.Id is "CS0103" or "CS0246")
                {
                    var spaces = compilation.GetSymbolsWithMetadata(word).Distinct().Take(3).ToList();
                    var top = ((CompilationUnitSyntax)tree.GetRoot()).Usings.FirstOrDefault()?.SpanStart ?? 0;
                    fixes.InsertRange(0, spaces.Select(ns => new Fix($"using {ns}; əlavə et", new Edit[] { new(top, 0, $"using {ns};\r\n") }, spaces.Count == 1)));
                }
                if (fixes.Count == 0) continue;

                result.Add(new(token.SpanStart, token.Span.Length, Severity.Error, $"“{word}” tanınmır, yazı səhvi ola bilər", fixes));
                typoLines.Add(group.Key);
                break;
            }
        }

        // 2. Qalan kompilyator xətaları
        foreach (var d in all)
        {
            if (typoLines.Contains(LineOf(d))) continue;
            var span = d.Location.SourceSpan;
            int s = span.Start, n = span.Length;
            var at = n > 0 ? text.Substring(s, n) : "";
            var fixes = new List<Fix>();
            void Add(string title, int start, int length, string value, bool safe = true) =>
                fixes.Add(new(title, new Edit[] { new(start, length, value) }, safe));
            void Insert(string value, bool safe = true)
            {
                var previous = s;
                while (previous > 0 && char.IsWhiteSpace(text[previous - 1])) previous--;
                Add($"“{value}” əlavə et", previous, 0, value, safe);
            }

            switch (d.Id)
            {
                case "CS1002": Insert(";"); break;
                case "CS1026": Insert(")", false); break;
                case "CS1003" when d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("',' expected"):
                    // sətir sonunda parser vergül istəyir, əslində ; unudulub
                    var before = s;
                    while (before > 0 && char.IsWhiteSpace(text[before - 1])) before--;
                    var after = before;
                    while (after < text.Length && text[after] is ' ' or '\t') after++;
                    if ((after == text.Length || text[after] is '\r' or '\n')
                        && scope.SyntaxErrors(TextEdits.Apply(text, new[] { new Edit(before, 0, ";") })) < scope.SyntaxErrors(text)) { Insert(";"); result.Add(new(s, Math.Max(1, n), Severity.Error, Messages.CSharp("CS1002", ""), fixes)); continue; }
                    else Insert(",", false);
                    break;
                case "CS1012":
                    var end = text.IndexOf('\'', s + 1);
                    var eol = text.IndexOf('\n', s);
                    if (end > s && (eol < 0 || end < eol)) Add("Cüt dırnaqla yaz", s, end - s + 1, $"\"{text[(s + 1)..end]}\"");
                    break;
                case "CS0029" when d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).EndsWith("to 'string'"): Add(".ToString() əlavə et", s, n, $"({at}).ToString()", false); break;
                case "CS0029" when d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).EndsWith("to 'bool'") && at.Contains('='):
                    Add("Müqayisə üçün == yaz", s + at.IndexOf('='), 1, "=="); break;
                case "CS0664": Add("f / m şəkilçisi əlavə et", s + n, 0, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture).Contains("'decimal'") ? "m" : "f"); break;
            }
            var severity = d.Severity == DiagnosticSeverity.Error ? Severity.Error : Severity.Warning;
            result.Add(new(s, Math.Max(1, n), severity, Messages.CSharp(d.Id, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)), fixes));
        }
        return result;
    }

    static IEnumerable<string> Names(SemanticModel model, SyntaxToken token)
    {
        INamespaceOrTypeSymbol? owner = null;
        if (token.Parent?.Parent is MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax } b && b.Name.Identifier == token)
            return model.LookupBaseMembers(token.SpanStart).Select(x => x.Name);
        if (token.Parent?.Parent is MemberAccessExpressionSyntax m && m.Name.Identifier == token)
            owner = model.GetSymbolInfo(m.Expression).Symbol as INamespaceOrTypeSymbol ?? model.GetTypeInfo(m.Expression).Type;
        else if (token.Parent?.Parent is MemberBindingExpressionSyntax binding
                 && binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault(a => a.WhenNotNull.Span.Contains(binding.Span)) is { } access)
        {
            owner = model.GetTypeInfo(access.Expression).Type;
            if (owner is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
                owner = nullable.TypeArguments[0] as INamespaceOrTypeSymbol;
        }
        else if (token.Parent?.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax creation } } assign
                 && assign.Left == token.Parent)
            owner = model.GetTypeInfo(creation).Type;
        else if (token.Parent?.Parent is QualifiedNameSyntax q && q.Right.Identifier == token)
            owner = model.GetSymbolInfo(q.Left).Symbol as INamespaceOrTypeSymbol;
        return model.LookupSymbols(token.SpanStart, owner, includeReducedExtensionMethods: true).Select(x => x.Name);
    }

    static IEnumerable<string> GetSymbolsWithMetadata(this CSharpCompilation compilation, string name)
    {
        if (!char.IsUpper(name[0])) yield break;
        var queue = new Queue<INamespaceSymbol>(new[] { compilation.GlobalNamespace });
        while (queue.TryDequeue(out var ns))
        {
            var display = ns.ToDisplayString();
            if (!ns.IsGlobalNamespace && ns.GetTypeMembers(name).Any(t => compilation.IsSymbolAccessibleWithin(t, compilation.Assembly))) yield return display;
            foreach (var child in ns.GetNamespaceMembers())
                if (child.Name is not "Internal") queue.Enqueue(child);
        }
    }
}
