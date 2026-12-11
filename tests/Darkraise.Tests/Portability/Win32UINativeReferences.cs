using System.Text;
using System.Text.RegularExpressions;
using Darkraise.DependencyInjection;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Tests.Portability;

internal sealed record NativeReferenceCount(
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Files,
    IReadOnlyList<string> Unresolved
);

internal static class Win32UINativeReferences
{
    private const string Direct2DFolder = "Graphics/Direct2D/";

    internal static IReadOnlyList<string> DeclarationHomes { get; } =
    [
        "Core/NativeMethods*.cs",
        "Core/NativeConstants.cs",
        "Core/NativeStructs*.cs",
        "Core/OleInterfaces.cs",
        "Core/VirtualKeys.cs",
        Direct2DFolder,
    ];

    internal static IReadOnlyList<string> PlatformFolders { get; } =
    ["Platform/Windows/", "Automation/", "AutomationApp/", "Imaging/"];

    internal static bool IsCounted(string relativePath) =>
        relativePath.EndsWith(".cs", StringComparison.Ordinal)
        && !Matches(DeclarationHomes, relativePath)
        && !Matches(PlatformFolders, relativePath);

    internal static NativeReferenceCount CountDirectory(string win32uiRoot)
    {
        List<(string Path, string Text)> sources = [];
        foreach (string file in Directory.EnumerateFiles(win32uiRoot, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(win32uiRoot, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.Split('/').Any(segment => segment is "bin" or "obj"))
                continue;
            sources.Add((relative, File.ReadAllText(file)));
        }
        sources.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return Count(sources);
    }

    internal static NativeReferenceCount Count(IReadOnlyList<(string Path, string Text)> sources)
    {
        CSharpParseOptions parseOptions = new(LanguageVersion.Latest, preprocessorSymbols: CallSiteCensus.PreprocessorSymbols);
        StringBuilder usings = new();
        foreach (string name in CallSiteCensus.ImplicitUsings)
            usings.Append("global using global::").Append(name).Append(";\n");

        List<SyntaxTree> sourceTrees = sources
            .Select(source => CSharpSyntaxTree.ParseText(source.Text, parseOptions, source.Path))
            .ToList();
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Win32UINativeReferences",
            [CSharpSyntaxTree.ParseText(usings.ToString(), parseOptions, "GlobalUsings.g.cs"), .. sourceTrees],
            References(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe: true,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        HashSet<string> nativeTypeNames = new(StringComparer.Ordinal);
        foreach (SyntaxTree tree in sourceTrees.Where(tree => Matches(DeclarationHomes, tree.FilePath)))
        {
            foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
            {
                if (node is BaseTypeDeclarationSyntax type)
                    nativeTypeNames.Add(type.Identifier.ValueText);
                else if (node is DelegateDeclarationSyntax @delegate)
                    nativeTypeNames.Add(@delegate.Identifier.ValueText);
            }
        }

        SortedDictionary<string, IReadOnlyDictionary<string, int>> files = new(StringComparer.Ordinal);
        SortedSet<string> unresolved = new(StringComparer.Ordinal);
        foreach (SyntaxTree tree in sourceTrees.Where(tree => IsCounted(tree.FilePath)))
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            SortedDictionary<string, int> counts = new(StringComparer.Ordinal);
            foreach (SimpleNameSyntax name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                // Roslyn binds an implicit `var` to the inferred type, which the code never names.
                if (name is IdentifierNameSyntax { IsVar: true })
                    continue;
                SymbolInfo info = model.GetSymbolInfo(name);
                ISymbol? symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                if (symbol is null)
                {
                    if (IsNativeUnbound(model, name, nativeTypeNames))
                        unresolved.Add($"{tree.FilePath}: {name.Identifier.ValueText}");
                    continue;
                }
                if (Category(symbol) is { } category)
                    counts[category] = counts.GetValueOrDefault(category) + 1;
            }
            if (counts.Count > 0)
                files[tree.FilePath] = counts;
        }

        return new NativeReferenceCount(files, [.. unresolved]);
    }

    private static string? Category(ISymbol symbol)
    {
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced })
            symbol = reduced;
        symbol = symbol.OriginalDefinition;
        if (HomeOf(symbol) is not { } home)
            return null;

        string? kind = symbol switch
        {
            INamedTypeSymbol type => type.IsStatic ? null : "type",
            IMethodSymbol method => method.IsStatic || method.IsExtern ? "pinvoke" : null,
            IFieldSymbol field => field.IsConst || field.IsStatic ? "constant" : null,
            IPropertySymbol property => property.IsStatic ? "constant" : null,
            _ => null,
        };
        if (kind is null)
            return null;
        return home.StartsWith(Direct2DFolder, StringComparison.Ordinal) ? "direct2d" : kind;
    }

    private static string? HomeOf(ISymbol symbol) =>
        symbol
            .Locations.Where(location => location.IsInSource)
            .Select(location => location.SourceTree!.FilePath)
            .FirstOrDefault(path => Matches(DeclarationHomes, path));

    private static bool IsNativeUnbound(SemanticModel model, SimpleNameSyntax name, HashSet<string> nativeTypeNames)
    {
        if (nativeTypeNames.Contains(name.Identifier.ValueText))
            return true;
        ExpressionSyntax? left = name.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == name => access.Expression,
            QualifiedNameSyntax qualified when qualified.Right == name => qualified.Left,
            _ => null,
        };
        return left is not null
            && model.GetSymbolInfo(left).Symbol is INamedTypeSymbol type
            && HomeOf(type.OriginalDefinition) is not null;
    }

    private static bool Matches(IReadOnlyList<string> patterns, string path) =>
        patterns.Any(pattern =>
            pattern.EndsWith('/')
                ? path.StartsWith(pattern, StringComparison.Ordinal)
                : Regex.IsMatch(path, "^" + Regex.Escape(pattern).Replace(@"\*", "[^/]*") + "$")
        );

    private static IEnumerable<MetadataReference> References()
    {
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => string.Equals(Path.GetDirectoryName(path), runtimeDirectory, StringComparison.Ordinal))
            .Append(typeof(ServiceContainer).Assembly.Location)
            .Select(path => MetadataReference.CreateFromFile(path));
    }
}
