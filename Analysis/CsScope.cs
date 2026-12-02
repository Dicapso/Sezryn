using Sezryn.Analysis.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Sezryn.Analysis;

/// <summary>Yoxlanılan faylın konteksti: tək fayl və ya bütöv layihə.</summary>
sealed class CsScope
{
    public CSharpCompilation Compilation { get; }
    public SyntaxTree Tree { get; }
    public ProjectInfo? Project { get; }
    public SemanticModel Model { get; }
    /// <summary>İstinadlar natamamdırsa yalnız sintaksis yoxlanılır.</summary>
    public bool SyntaxOnly { get; }

    CsScope(CSharpCompilation compilation, SyntaxTree tree, ProjectInfo? project)
    {
        Compilation = compilation;
        Tree = tree;
        Project = project;
        Model = compilation.GetSemanticModel(tree);
        SyntaxOnly = project is { Complete: false };
    }

    public static CsScope Create(string text, string? path, CancellationToken ct)
    {
        if (path != null && Workspace.Bind(text, path, ct) is { } bound) return new(bound.Compilation, bound.Tree, bound.Info);
        var single = CSharpAnalyzer.Compile(text);
        return new(single, single.SyntaxTrees[1], null);
    }

    CsScope With(string text)
    {
        var tree = CSharpSyntaxTree.ParseText(text, (CSharpParseOptions)Tree.Options, Tree.FilePath);
        var compilation = Compilation.ReplaceSyntaxTree(Tree, tree);
        if (Project == null && tree.GetRoot().DescendantNodes().OfType<GlobalStatementSyntax>().Any())
            compilation = compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication));
        return new(compilation, tree, Project);
    }

    public List<Diagnostic> Diagnostics(CancellationToken ct)
    {
        var all = SyntaxOnly ? Tree.GetDiagnostics(ct) : Model.GetDiagnostics(null, ct);
        // tək faylda kompilyasiya səviyyəli xətalar da lazımdır
        if (Project == null) all = Compilation.GetDiagnostics(ct).Where(d => d.Location.SourceTree == Tree);
        return all.Where(d => !d.IsSuppressed && d.Severity >= DiagnosticSeverity.Warning)
            .Where(d => d.Id is not ("CS8632" or "CS1701" or "CS1702" or "CS1705"))
            .Where(d => Compilation.Options.SpecificDiagnosticOptions.GetValueOrDefault(d.Id) != ReportDiagnostic.Suppress)
            .OrderBy(d => d.Location.SourceSpan.Start).ToList();
    }

    /// <summary>Sözü əvəz edəndə xətaların sayı neçə dəyişir. Böyük faylda yalnız həmin metod bağlanır.</summary>
    public int Change(SyntaxToken token, string word, List<Diagnostic> current, CancellationToken ct)
    {
        var next = With(TextEdits.Apply(Tree.GetText(ct).ToString(), new[] { new Edit(token.SpanStart, token.Span.Length, word) }));
        static int Errors(IEnumerable<Diagnostic> list) => list.Count(d => d.Severity == DiagnosticSeverity.Error);

        if (SyntaxOnly) return Errors(next.Tree.GetDiagnostics(ct)) - Errors(current);

        var member = token.Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>()
            .FirstOrDefault(m => m is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or BaseFieldDeclarationSyntax);
        if (Project != null && member != null && !Tree.GetDiagnostics(ct).Any() && !next.Tree.GetDiagnostics(ct).Any())
        {
            var span = member.FullSpan;
            var moved = new TextSpan(span.Start, Math.Max(0, span.Length + word.Length - token.Span.Length));
            return Errors(next.Model.GetDiagnostics(moved, ct)) - Errors(Model.GetDiagnostics(span, ct));
        }
        return Errors(next.Diagnostics(ct)) - Errors(current);
    }

    public int SyntaxErrors(string text) =>
        CSharpSyntaxTree.ParseText(text, (CSharpParseOptions)Tree.Options).GetDiagnostics().Count();
}
