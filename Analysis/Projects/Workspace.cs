using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Sezryn.Analysis.Projects;

/// <param name="Folders">Layihənin və istinad etdiyi layihələrin qovluqları.</param>
public record ProjectInfo(string Name, string FilePath, bool Runnable, int Files, IReadOnlyList<string> Missing, IReadOnlyList<string> Folders)
{
    public bool Complete => Missing.Count == 0;
}

/// <summary>Faylın layihəsini və ProjectReference zəncirini kompilyasiya kimi yaddaşda saxlayır.</summary>
static class Workspace
{
    sealed class Loaded
    {
        public required string Stamp { get; init; }
        public required ProjectInfo Info { get; init; }
        public required CSharpCompilation Compilation { get; init; }   // generator çıxışı olmadan
        public required CSharpParseOptions Parse { get; init; }
        public required Dictionary<string, SyntaxTree> Trees { get; init; }
        public GeneratorDriver? Driver { get; set; }
        public CSharpCompilation? Output { get; set; }                 // asılı layihələr üçün
        public required List<(Loaded Project, CompilationReference Reference)> References { get; init; }
        public (List<string> Key, CSharpCompilation Compilation)? Live { get; set; }
        public Dictionary<string, (string Text, SyntaxTree Tree)> Edited { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    static readonly object Gate = new();
    static readonly ConcurrentDictionary<string, string> Unsaved = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, (long At, ProjectFile File)> Files = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Loaded> Projects = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, (string Stamp, CSharpParseOptions Options, SyntaxTree Tree)> Parsed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Digər tablarda saxlanmamış mətn diskdəkindən üstündür. null: saxlanılıb.</summary>
    public static void SetOpen(string path, string? text)
    {
        path = Path.GetFullPath(path);   // ADMINS~1 kimi qısa adlar açılır
        if (text == null) Unsaved.TryRemove(path, out _);
        else Unsaved[path] = text;
    }

    /// <summary>Digər fayllar kənarda dəyişə bilər: pəncərə aktivləşəndə çağırılır.</summary>
    public static void Invalidate()
    {
        // UI axını gedən analizi gözləməsin
        Task.Run(() => { lock (Gate) Files.Clear(); });
    }

    public static (CSharpCompilation Compilation, SyntaxTree Tree, ProjectInfo Info)? Bind(string text, string path, CancellationToken ct)
    {
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            if (SafePath.Local(Environment.CurrentDirectory, path) is not { } file || Owner(file) is not { } project) return null;

            var loaded = Load(project, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (!loaded.Trees.TryGetValue(file, out var old)) return null;

            var tree = CSharpSyntaxTree.ParseText(text, loaded.Parse, file);
            var compilation = WithEdits(loaded, Unsaved.ToArray(), file);
            // həmin faylın ağacı WithEdits-də toxunulmayıb
            compilation = compilation.ReplaceSyntaxTree(old, tree);
            if (loaded.Driver != null && loaded.Info.Complete)
            {
                loaded.Driver = loaded.Driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out _, ct);
                compilation = (CSharpCompilation)updated;
            }
            return (compilation, tree, loaded.Info);
        }
    }

    static ProjectFile? Owner(string file)
    {
        for (var dir = Directory.GetParent(file); dir != null; dir = dir.Parent)
        {
            string[] candidates;
            try { candidates = Directory.GetFiles(dir.FullName, "*.csproj"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            foreach (var candidate in candidates)
            {
                var project = Read(candidate);
                if (project.Compile.Contains(file, StringComparer.OrdinalIgnoreCase)) return project;
            }
        }
        return null;
    }

    static ProjectFile Read(string csproj)
    {
        var now = Environment.TickCount64;
        if (Files.TryGetValue(csproj, out var cached) && now - cached.At < 2000) return cached.File;
        var project = ProjectFile.Read(csproj);
        Files[csproj] = (now, project);
        return project;
    }

    static Loaded Load(ProjectFile p, HashSet<string> chain)
    {
        chain.Add(p.FilePath);
        var missing = new List<string>(p.Missing);
        var children = new Dictionary<string, Loaded>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Dir, ProjectFile.Item Item)>(p.Items("ProjectReference").Select(i => (p.Dir, i)));
        while (queue.TryDequeue(out var next))
        {
            if (string.Equals(next.Item.Meta("ReferenceOutputAssembly"), "false", StringComparison.OrdinalIgnoreCase)) continue;
            var path = SafePath.Local(next.Dir, next.Item.Include);
            if (path != null && children.ContainsKey(path)) continue;
            if (path == null || !File.Exists(path) || !path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || chain.Contains(path))
            {
                missing.Add($"{next.Item.Include} layihəsi oxunmadı");
                continue;
            }
            var file = Read(path);
            var child = Load(file, new HashSet<string>(chain, StringComparer.OrdinalIgnoreCase));
            children[path] = child;
            missing.AddRange(child.Info.Missing);
            // istinadlar keçidlidir
            foreach (var item in file.Items("ProjectReference")) queue.Enqueue((file.Dir, item));
        }

        var stamp = string.Join('\n', p.Inputs.Concat(p.Compile).Concat(p.Xaml).Append(ReferenceResolver.AssetsFile(p)).Select(SafePath.Stamp)
            .Concat(children.Values.Select(c => c.Stamp)));
        if (Projects.TryGetValue(p.FilePath, out var existing) && existing.Stamp == stamp) return existing;
        return Projects[p.FilePath] = Build(p, stamp, children.Values.ToList(), missing);
    }

    static Loaded Build(ProjectFile p, string stamp, List<Loaded> children, List<string> missing)
    {
        var parse = ParseOptions(p);
        var resolver = new ReferenceResolver(p).Resolve();
        missing.AddRange(resolver.Missing);
        if (p.Items("Protobuf").Count > 0) missing.Add("Protobuf kodu build zamanı yaranır");

        var trees = new Dictionary<string, SyntaxTree>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in p.Compile)
        {
            try
            {
                var fileStamp = SafePath.Stamp(file);
                if (!Parsed.TryGetValue(file, out var cached) || cached.Stamp != fileStamp || !cached.Options.Equals(parse))
                {
                    using var stream = File.OpenRead(file);
                    Parsed[file] = cached = (fileStamp, parse, CSharpSyntaxTree.ParseText(SourceText.From(stream), parse, file));
                }
                trees[file] = cached.Tree;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                missing.Add($"{Path.GetFileName(file)} oxunmadı");
            }
        }

        var header = new StringBuilder("// <auto-generated/>\n");
        foreach (var item in p.Items("Using"))
        {
            if (!item.Include.Split('.').All(SyntaxFacts.IsValidIdentifier)) continue;
            var alias = item.Meta("Alias") is { } a && SyntaxFacts.IsValidIdentifier(a) ? a + " = " : "";
            var isStatic = string.Equals(item.Meta("Static"), "true", StringComparison.OrdinalIgnoreCase) ? "static " : "";
            header.AppendLine($"global using {isStatic}{alias}global::{item.Include};");
        }
        foreach (var friend in p.Items("InternalsVisibleTo"))
            header.AppendLine($"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo({SymbolDisplay.FormatLiteral(friend.Include, true)})]");

        var all = trees.Values.Append(CSharpSyntaxTree.ParseText(header.ToString(), parse));
        var references = resolver.References.ToDictionary(r => Path.GetFileNameWithoutExtension(r.Display ?? ""), r => r, StringComparer.OrdinalIgnoreCase);
        var linked = new List<(Loaded, CompilationReference)>();
        foreach (var child in children)
        {
            child.Output ??= WithGenerated(child);
            var reference = child.Output.ToMetadataReference();
            references[child.Output.AssemblyName!] = reference;
            linked.Add((child, reference));
        }

        var compilation = CSharpCompilation.Create(p.AssemblyName, all, references.Values, Options(p));
        if (p.Flag("UseWPF") || !p.IsSdk)
            compilation = compilation.AddSyntaxTrees(XamlStubs.Create(compilation, p.Xaml, missing).Select(s => CSharpSyntaxTree.ParseText(s, parse)));

        var generators = p.IsNetFx && !p.IsSdk ? new List<ISourceGenerator>() : Generators.Load(resolver.Analyzers, missing);
        GeneratorDriver? driver = generators.Count == 0 ? null
            : CSharpGeneratorDriver.Create(generators, parseOptions: parse, optionsProvider: new BuildProperties(p));

        var runnable = p.IsSdk && p.Get("OutputType").ToLowerInvariant() is "exe" or "winexe" || p.IsWeb;
        return new Loaded
        {
            Stamp = stamp,
            Info = new ProjectInfo(Path.GetFileNameWithoutExtension(p.FilePath), p.FilePath, runnable, trees.Count, missing.Distinct().ToList(),
                children.Select(c => Path.GetDirectoryName(c.Info.FilePath)!).Append(p.Dir).ToList()),
            Compilation = compilation,
            Parse = parse,
            Trees = trees,
            Driver = driver,
            References = linked,
        };
    }

    static CSharpCompilation WithEdits(Loaded loaded, KeyValuePair<string, string>[] unsaved, string? except)
    {
        var compilation = loaded.Compilation;
        foreach (var (path, text) in unsaved)
        {
            if (string.Equals(path, except, StringComparison.OrdinalIgnoreCase) || !loaded.Trees.TryGetValue(path, out var old)) continue;
            if (!loaded.Edited.TryGetValue(path, out var edit) || edit.Text != text)
                loaded.Edited[path] = edit = (text, CSharpSyntaxTree.ParseText(text, loaded.Parse, path));
            compilation = compilation.ReplaceSyntaxTree(old, edit.Tree);
        }
        foreach (var (child, reference) in loaded.References)
        {
            if (!compilation.References.Contains(reference)) continue;
            var key = EditKey(child, unsaved);
            if (key.Count == 0) continue;
            if (child.Live is not { } live || !live.Key.SequenceEqual(key))
            {
                var updated = WithEdits(child, unsaved, null);
                if (child.Driver != null)
                {
                    child.Driver = child.Driver.RunGeneratorsAndUpdateCompilation(updated, out var generated, out _);
                    updated = (CSharpCompilation)generated;
                }
                child.Live = live = (key, updated);
            }
            compilation = compilation.ReplaceReference(reference, live.Compilation.ToMetadataReference());
        }
        return compilation;
    }

    static List<string> EditKey(Loaded loaded, KeyValuePair<string, string>[] unsaved)
    {
        var key = unsaved.Where(u => loaded.Trees.ContainsKey(u.Key)).OrderBy(u => u.Key).SelectMany(u => new[] { u.Key, u.Value }).ToList();
        foreach (var (child, _) in loaded.References) key.AddRange(EditKey(child, unsaved));
        return key;
    }

    static CSharpCompilation WithGenerated(Loaded loaded)
    {
        if (loaded.Driver == null) return loaded.Compilation;
        loaded.Driver = loaded.Driver.RunGeneratorsAndUpdateCompilation(loaded.Compilation, out var updated, out _);
        return (CSharpCompilation)updated;
    }

    static CSharpParseOptions ParseOptions(ProjectFile p)
    {
        var defines = new List<string> { "TRACE", "DEBUG" };
        defines.AddRange(p.Get("DefineConstants").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var fallback = LanguageVersion.CSharp7_3;

        if (p.IsNetFx) defines.AddRange(new[] { "NETFRAMEWORK", p.Tfm.ToUpperInvariant() });
        else if (p.Tfm.StartsWith("netstandard"))
        {
            defines.AddRange(new[] { "NETSTANDARD", p.Tfm.ToUpperInvariant().Replace('.', '_') });
            if (p.Tfm == "netstandard2.1") fallback = LanguageVersion.CSharp8;
        }
        else if (Regex.Match(p.Tfm, @"^net(\d+)\.0") is { Success: true } match && int.TryParse(match.Groups[1].Value, out var major) && major is >= 5 and < 20)
        {
            defines.AddRange(new[] { "NET", "NETCOREAPP", $"NET{major}_0", "NETCOREAPP2_0_OR_GREATER", "NETCOREAPP3_0_OR_GREATER", "NETCOREAPP3_1_OR_GREATER" });
            for (var v = 5; v <= major; v++) defines.Add($"NET{v}_0_OR_GREATER");
            if (p.Tfm.Contains("-windows")) defines.AddRange(new[] { "WINDOWS", "WINDOWS7_0_OR_GREATER" });
            fallback = major switch { 5 => LanguageVersion.CSharp9, 6 => LanguageVersion.CSharp10, 7 => LanguageVersion.CSharp11, 8 => LanguageVersion.CSharp12, 9 => LanguageVersion.CSharp13, _ => LanguageVersion.Latest };
        }

        var version = p.Get("LangVersion") is { Length: > 0 } text && LanguageVersionFacts.TryParse(text, out var parsed) ? parsed : fallback;
        // NuGet/generator xəbərdarlıqları üçün sənəd şərhləri lazım deyil
        return new CSharpParseOptions(version, preprocessorSymbols: defines.Where(SyntaxFacts.IsValidIdentifier).Distinct());
    }

    static CSharpCompilationOptions Options(ProjectFile p)
    {
        var kind = p.Get("OutputType").ToLowerInvariant() switch
        {
            "exe" => OutputKind.ConsoleApplication,
            "winexe" => OutputKind.WindowsApplication,
            _ => p.IsWeb ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
        };
        var nullable = p.Get("Nullable").ToLowerInvariant() switch
        {
            "enable" => NullableContextOptions.Enable,
            "warnings" => NullableContextOptions.Warnings,
            "annotations" => NullableContextOptions.Annotations,
            _ => NullableContextOptions.Disable,
        };
        var silent = p.Get("NoWarn").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(id => int.TryParse(id, out var n) ? $"CS{n:0000}" : id)
            .Concat(new[] { "CS1701", "CS1702", "CS1705" }).Distinct()
            .Select(id => KeyValuePair.Create(id, ReportDiagnostic.Suppress));

        return new CSharpCompilationOptions(kind,
            nullableContextOptions: nullable,
            allowUnsafe: p.Flag("AllowUnsafeBlocks"),
            warningLevel: p.IsSdk && !p.IsNetFx ? 8 : 4,
            specificDiagnosticOptions: silent,
            assemblyIdentityComparer: DesktopAssemblyIdentityComparer.Default);
    }

    sealed class BuildProperties : AnalyzerConfigOptionsProvider
    {
        readonly Values _global, _none = new(new());

        public BuildProperties(ProjectFile p)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in p.Props) map["build_property." + key] = value;
            map["build_property.RootNamespace"] = p.Get("RootNamespace") is { Length: > 0 } ns ? ns : Path.GetFileNameWithoutExtension(p.FilePath);
            map["build_property.ProjectDir"] = p.Dir + "\\";
            _global = new Values(map);
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _none;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _none;

        sealed class Values : AnalyzerConfigOptions
        {
            readonly Dictionary<string, string> _map;
            public Values(Dictionary<string, string> map) => _map = map;
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => _map.TryGetValue(key, out value);
        }
    }
}
