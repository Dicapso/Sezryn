using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sezryn.Analysis.Completion;

/// <summary>
/// Kursordakı sözün yerinə müvəqqəti ad qoyulur və Roslyn-dən həmin yerdə nəyin əlçatan olduğu soruşulur.
/// </summary>
static class CSharpCompleter
{
    const string Placeholder = "__kd__";

    static readonly SymbolDisplayFormat DetailFormat = SymbolDisplayFormat.MinimallyQualifiedFormat;

    static readonly string[] Keywords = SyntaxFacts.GetKeywordKinds()
        .Where(k => SyntaxFacts.IsReservedKeyword(k) || k is SyntaxKind.AsyncKeyword or SyntaxKind.AwaitKeyword or SyntaxKind.VarKeyword
            or SyntaxKind.RecordKeyword or SyntaxKind.PartialKeyword or SyntaxKind.GetKeyword or SyntaxKind.SetKeyword or SyntaxKind.InitKeyword
            or SyntaxKind.WhenKeyword or SyntaxKind.YieldKeyword or SyntaxKind.NameOfKeyword or SyntaxKind.RequiredKeyword or SyntaxKind.GlobalKeyword)
        .Select(SyntaxFacts.GetText).Append("var").Append("dynamic")
        .Where(w => w.Length > 1 && !w.StartsWith("__")).Distinct().ToArray();

    record TypeEntry(string Name, string Namespace, bool Attribute);
    // DLL dəyişmir, tipləri bir dəfə yığılır
    static readonly ConditionalWeakTable<MetadataReference, List<TypeEntry>> TypeIndex = new();

    public static CompletionList? Complete(string text, string? path, int start, int caret, bool explicitly, CancellationToken ct)
    {
        if (start < caret && char.IsDigit(text[start])) return null;

        var end = caret;
        while (end < text.Length && Completer.IsWord(text[end])) end++;
        var eol = text.IndexOfAny(new[] { '\r', '\n' }, end);
        // ; olmasa "a." növbəti sətirlə birləşib elan kimi oxunur
        var last = string.IsNullOrWhiteSpace(text[end..(eol < 0 ? text.Length : eol)]);
        var probe = text[..start] + Placeholder + (last ? ";" : "") + text[end..];

        // ucuz yoxlama: şərh, sətir və elan adında layihəni yükləmirik
        var syntax = CSharpSyntaxTree.ParseText(probe, cancellationToken: ct).GetRoot(ct).FindToken(start);
        if (!syntax.IsKind(SyntaxKind.IdentifierToken) || syntax.ValueText != Placeholder) return null;
        if (!explicitly && IsNewName(syntax)) return null;

        var scope = CsScope.Create(probe, path, ct);
        var model = scope.Model;
        var token = scope.Tree.GetRoot(ct).FindToken(start);
        if (token.ValueText != Placeholder) return null;   // #if ilə söndürülüb
        var parent = token.Parent!;
        var outer = parent;
        while (outer.Parent is NameSyntax) outer = outer.Parent;
        var attribute = outer.Parent is AttributeSyntax;

        var items = new Dictionary<string, CompletionItem>();
        var overloads = new Dictionary<string, int>();

        void Add(ISymbol symbol, int priority)
        {
            if (!symbol.CanBeReferencedByName || symbol.Name == Placeholder || symbol.Name.StartsWith('<') || symbol is ILabelSymbol) return;
            if (Hidden(symbol)) return;
            var name = symbol.Name;
            if (attribute && symbol is INamedTypeSymbol type)
            {
                if (!IsAttribute(type)) return;
                if (name.EndsWith("Attribute") && name.Length > 9) name = name[..^9];
            }
            else if (attribute && symbol is not INamespaceSymbol) return;

            overloads[name] = overloads.GetValueOrDefault(name) + 1;
            if (items.ContainsKey(name)) return;
            items[name] = new CompletionItem(name, KindOf(symbol), priority, () =>
            {
                var more = overloads[name] - 1;
                return symbol.ToDisplayString(DetailFormat) + (more > 0 && symbol is IMethodSymbol ? $"   (+{more} variant)" : "");
            });
        }

        var usingAt = 0;

        // a.| A.| N.|
        ExpressionSyntax? left = parent.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == parent => access.Expression,
            QualifiedNameSyntax qualified when qualified.Right == parent => qualified.Left,
            MemberBindingExpressionSyntax binding => binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault(a => a.WhenNotNull.Span.Contains(binding.Span))?.Expression,
            _ => null,
        };

        if (left != null)
        {
            Members(model, left, parent.Parent is MemberBindingExpressionSyntax, start, Add);
        }
        else if (parent.Parent is AliasQualifiedNameSyntax qualifiedAlias && qualifiedAlias.Name == parent)
        {
            foreach (var symbol in scope.Compilation.GlobalNamespace.GetMembers()) Add(symbol, 1);
        }
        else if (InitializerOwner(model, parent) is { } created)
        {
            // new X { | }
            foreach (var symbol in model.LookupSymbols(start, created))
                if (!symbol.IsStatic && symbol is IPropertySymbol or IFieldSymbol) Add(symbol, 0);
        }
        else
        {
            var typesOnly = parent.Parent is ObjectCreationExpressionSyntax creation && creation.Type == parent
                            || parent.Parent is UsingDirectiveSyntax or BaseTypeSyntax;
            foreach (var symbol in model.LookupSymbols(start))
            {
                // sonra elan olunan lokal hələ görünmür
                if (symbol is ILocalSymbol && symbol.Locations.FirstOrDefault() is { IsInSource: true } at && at.SourceSpan.Start >= start) continue;
                if (typesOnly && symbol is not (INamespaceOrTypeSymbol or IAliasSymbol)) continue;
                Add(symbol, symbol switch
                {
                    ILocalSymbol or IParameterSymbol or IRangeVariableSymbol => 0,
                    _ when symbol is not INamespaceOrTypeSymbol && symbol.Locations.Any(l => l.IsInSource) => 1,
                    INamespaceSymbol => 4,
                    _ => 2,
                });
            }
            if (!attribute)
                foreach (var word in Keywords)
                    items[word] = new CompletionItem(word, ItemKind.Keyword, 1, () => "açar söz");

            if (parent.Parent is not UsingDirectiveSyntax)
            {
                ct.ThrowIfCancellationRequested();
                // using-i olmayan tiplər, seçiləndə using özü əlavə olunur
                var root = (CompilationUnitSyntax)scope.Tree.GetRoot(ct);
                usingAt = root.Usings.FirstOrDefault(u => u.SpanStart < start)?.SpanStart ?? 0;
                var offered = new HashSet<(string, string)>();
                foreach (var entry in Importable(scope.Compilation))
                {
                    if (attribute && !entry.Attribute) continue;
                    var label = attribute && entry.Name.EndsWith("Attribute") ? entry.Name[..^9] : entry.Name;
                    if (label.Length == 0 || items.ContainsKey(label) || !offered.Add((label, entry.Namespace))) continue;
                    items[$"{entry.Namespace}:{label}"] = new CompletionItem(label, ItemKind.Type, 3, () => $"{entry.Namespace}.{entry.Name}", entry.Namespace);
                }
            }
        }

        return items.Count == 0 ? null : new CompletionList(start, items.Values.ToList(), usingAt);
    }

    static void Members(SemanticModel model, ExpressionSyntax left, bool value, int at, Action<ISymbol, int> add)
    {
        if (left is BaseExpressionSyntax)
        {
            foreach (var symbol in model.LookupBaseMembers(at)) add(symbol, 0);
            return;
        }

        var bound = model.GetSymbolInfo(left).Symbol;
        var type = model.GetTypeInfo(left).Type;
        if (bound == null && (type == null || type.TypeKind == TypeKind.Error))
        {
            // yarımçıq kodda ifadə tip kimi oxunub: ifadə kimi bağla
            var expression = SyntaxFactory.ParseExpression(left.ToString());
            bound = model.GetSpeculativeSymbolInfo(at, expression, SpeculativeBindingOption.BindAsExpression).Symbol;
            type = model.GetSpeculativeTypeInfo(at, expression, SpeculativeBindingOption.BindAsExpression).Type;
        }
        if (bound is IAliasSymbol alias) bound = alias.Target;

        if (!value && left is IdentifierNameSyntax simple && bound is not (INamespaceOrTypeSymbol or null))
        {
            // "Visibility.|": xüsusiyyətin adı tipinin adı ilə eynidir, hər ikisi keçərlidir
            var name = simple.Identifier.ValueText;
            foreach (var same in model.LookupNamespacesAndTypes(at, name: name).OfType<INamedTypeSymbol>())
                foreach (var symbol in model.LookupStaticMembers(at, same)) add(symbol, 0);
        }
        if (!value && bound is INamespaceSymbol space)
        {
            foreach (var symbol in model.LookupNamespacesAndTypes(at, space)) add(symbol, 0);
            return;
        }
        if (!value && bound is INamedTypeSymbol or ITypeParameterSymbol)
        {
            var owner = (ITypeSymbol)bound;
            foreach (var symbol in model.LookupStaticMembers(at, owner)) add(symbol, 0);
            foreach (var nested in model.LookupNamespacesAndTypes(at, owner)) add(nested, 1);
            return;
        }

        type ??= bound switch
        {
            ILocalSymbol s => s.Type, IParameterSymbol s => s.Type, IFieldSymbol s => s.Type, IPropertySymbol s => s.Type, _ => null,
        };
        if (value && type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];
        if (type == null || type.TypeKind == TypeKind.Error) return;

        foreach (var symbol in model.LookupSymbols(at, type, includeReducedExtensionMethods: true))
        {
            if (symbol is INamedTypeSymbol || symbol.IsStatic && symbol is not IMethodSymbol { MethodKind: MethodKind.ReducedExtension }) continue;
            var common = symbol.ContainingType?.SpecialType == SpecialType.System_Object;
            add(symbol, common ? 2 : symbol is IMethodSymbol { MethodKind: MethodKind.ReducedExtension } ? 1 : 0);
        }
    }

    static ITypeSymbol? InitializerOwner(SemanticModel model, SyntaxNode name)
    {
        var node = name.Parent is AssignmentExpressionSyntax assign && assign.Left == name ? assign : name;
        if (node.Parent is InitializerExpressionSyntax { Parent: WithExpressionSyntax with }) return model.GetTypeInfo(with.Expression).Type;
        if (node.Parent is not InitializerExpressionSyntax { Parent: BaseObjectCreationExpressionSyntax creation }) return null;
        var type = model.GetTypeInfo(creation).Type ?? model.GetTypeInfo(creation).ConvertedType;
        // new List<int> { x } kolleksiyadır, adi siyahı lazımdır
        return type == null || type.TypeKind == TypeKind.Error || type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable) ? null : type;
    }

    static bool IsNewName(SyntaxToken token) => token.Parent switch
    {
        VariableDeclaratorSyntax v => v.Identifier == token,
        // "f(x" yarımçıq lambda parametri kimi oxuna bilər
        ParameterSyntax p => p.Identifier == token && p.Type != null,
        MethodDeclarationSyntax m => m.Identifier == token && !m.Modifiers.Any(SyntaxKind.OverrideKeyword),
        PropertyDeclarationSyntax p => p.Identifier == token && !p.Modifiers.Any(SyntaxKind.OverrideKeyword),
        BaseTypeDeclarationSyntax or EnumMemberDeclarationSyntax or ForEachStatementSyntax or SingleVariableDesignationSyntax
            or CatchDeclarationSyntax or LocalFunctionStatementSyntax or DelegateDeclarationSyntax or TypeParameterSyntax or FromClauseSyntax => true,
        IdentifierNameSyntax { Parent: BaseNamespaceDeclarationSyntax } => true,
        _ => false,
    };

    static bool Hidden(ISymbol symbol)
    {
        if (symbol.Locations.Any(l => l.IsInSource)) return false;
        foreach (var attribute in symbol.GetAttributes())
            if (attribute.AttributeClass?.Name == "EditorBrowsableAttribute" && attribute.ConstructorArguments.Length == 1
                && attribute.ConstructorArguments[0].Value is 1) return true;   // Never
        return false;
    }

    static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var t = type.BaseType; t != null; t = t.BaseType)
            if (t.Name == "Attribute" && t.ContainingNamespace?.Name == "System") return true;
        return false;
    }

    static ItemKind KindOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol => ItemKind.Method,
        IPropertySymbol => ItemKind.Property,
        IFieldSymbol => ItemKind.Field,
        IEventSymbol => ItemKind.Event,
        INamespaceSymbol => ItemKind.Namespace,
        ITypeSymbol => ItemKind.Type,
        IAliasSymbol { Target: INamespaceSymbol } => ItemKind.Namespace,
        IAliasSymbol => ItemKind.Type,
        _ => ItemKind.Variable,
    };

    static IEnumerable<TypeEntry> Importable(CSharpCompilation compilation)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly) continue;
            List<TypeEntry> entries;
            if (reference is CompilationReference) entries = Collect(assembly.GlobalNamespace, false);
            else if (!TypeIndex.TryGetValue(reference, out entries!))
            {
                entries = Collect(assembly.GlobalNamespace, false);
                TypeIndex.AddOrUpdate(reference, entries);
            }
            foreach (var entry in entries) yield return entry;
        }
        foreach (var entry in Collect(compilation.Assembly.GlobalNamespace, true)) yield return entry;
    }

    static List<TypeEntry> Collect(INamespaceSymbol root, bool own)
    {
        var result = new List<TypeEntry>();
        var queue = new Queue<INamespaceSymbol>(new[] { root });
        while (queue.TryDequeue(out var space))
        {
            if (!space.IsGlobalNamespace)
            {
                var name = space.ToDisplayString();
                if (name.StartsWith("Internal") || name.Contains(".Internal")) continue;
                foreach (var type in space.GetTypeMembers())
                {
                    var visible = type.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Public
                                  || own && type.DeclaredAccessibility == Microsoft.CodeAnalysis.Accessibility.Internal;
                    if (visible && type.CanBeReferencedByName && type.Name != Placeholder && !Hidden(type))
                        result.Add(new(type.Name, name, IsAttribute(type)));
                }
            }
            foreach (var child in space.GetNamespaceMembers()) queue.Enqueue(child);
        }
        return result;
    }
}
