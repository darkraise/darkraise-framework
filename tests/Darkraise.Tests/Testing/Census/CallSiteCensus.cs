using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Tests.Testing.Census;

internal sealed record CallSite(string Path, int Ordinal, string Signature);

internal static class CallSiteCensus
{
    internal static readonly string[] ImplicitUsings =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Threading",
        "System.Threading.Tasks",
    ];

    internal static readonly string[] PreprocessorSymbols =
    [
        "NET",
        "NETCOREAPP",
        "NET11_0",
        "NET5_0_OR_GREATER",
        "NET6_0_OR_GREATER",
        "NET7_0_OR_GREATER",
        "NET8_0_OR_GREATER",
        "NET9_0_OR_GREATER",
        "NET10_0_OR_GREATER",
        "NET11_0_OR_GREATER",
        "RELEASE",
    ];

    private static readonly string[] SdkGenerators =
    [
        "System.Text.RegularExpressions.Generator.dll",
        "System.Text.Json.SourceGeneration.dll",
    ];

    private static readonly HashSet<string> UnqualifiedNamespaces = new(StringComparer.Ordinal)
    {
        "Xunit",
        "Xunit.Sdk",
        "Darkraise.Testing",
    };

    public static CSharpCompilation Compile(
        string assemblyName,
        IReadOnlyList<(string Path, string Text)> sources,
        IReadOnlyList<string> globalUsings,
        bool withSdkGenerators = false
    )
    {
        CSharpParseOptions parseOptions = new(LanguageVersion.CSharp15, preprocessorSymbols: PreprocessorSymbols);
        StringBuilder usings = new();
        foreach (string name in ImplicitUsings.Concat(globalUsings))
            usings.Append("global using global::").Append(name).Append(";\n");

        List<SyntaxTree> trees = [CSharpSyntaxTree.ParseText(usings.ToString(), parseOptions, "GlobalUsings.g.cs")];
        trees.AddRange(sources.Select(source => CSharpSyntaxTree.ParseText(source.Text, parseOptions, source.Path)));

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName,
            trees,
            References(assemblyName),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: true,
                specificDiagnosticOptions: assemblyName == "Darkraise.Tests"
                    ? new Dictionary<string, ReportDiagnostic> { ["DRDATA001"] = ReportDiagnostic.Suppress }
                    : null
            )
        );

        List<Diagnostic> diagnostics = [];
        if (withSdkGenerators)
        {
            CSharpGeneratorDriver
                .Create(LoadSdkGenerators(), parseOptions: parseOptions)
                .RunGeneratorsAndUpdateCompilation(compilation, out Compilation generated, out var generatorDiagnostics);
            compilation = (CSharpCompilation)generated;
            diagnostics.AddRange(generatorDiagnostics);
        }

        diagnostics.AddRange(compilation.GetDiagnostics());
        Diagnostic? error = diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        if (error is not null)
            throw new InvalidOperationException($"The compilation of {assemblyName} has an error: {error}");
        return compilation;
    }

    public static IReadOnlyList<CallSite> Sites(CSharpCompilation compilation, string namespaceName)
    {
        List<CallSite> sites = [];
        foreach (SyntaxTree tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, StringComparer.Ordinal))
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            int ordinal = 0;
            foreach (
                InvocationExpressionSyntax invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            )
            {
                if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol bound)
                    continue;
                IMethodSymbol method = (bound.ReducedFrom ?? bound).OriginalDefinition;
                INamedTypeSymbol type = method.ContainingType;
                if (type.Name is not ("Assert" or "Record") || type.ContainingNamespace.ToDisplayString() != namespaceName)
                    continue;
                sites.Add(new CallSite(tree.FilePath, ordinal++, Signature(method)));
            }
        }
        return sites;
    }

    public static IReadOnlyList<(string Signature, int Uses)> Count(CSharpCompilation compilation, string namespaceName) =>
        Sites(compilation, namespaceName)
            .GroupBy(site => site.Signature, StringComparer.Ordinal)
            .Select(group => (group.Key, group.Count()))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToList();

    public static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    internal static string Signature(IMethodSymbol method)
    {
        StringBuilder text = new();
        text.Append(method.ContainingType.Name).Append('.').Append(method.Name);
        if (method.TypeParameters.Length > 0)
            text.Append('<').Append(string.Join(", ", method.TypeParameters.Select(p => p.Name))).Append('>');
        text.Append('(').Append(string.Join(", ", method.Parameters.Select(Parameter))).Append(')');
        return text.ToString();
    }

    private static string Parameter(IParameterSymbol parameter)
    {
        string modifier = parameter.RefKind switch
        {
            RefKind.Ref => "ref ",
            RefKind.Out => "out ",
            RefKind.In => "in ",
            RefKind.RefReadOnlyParameter => "ref readonly ",
            _ => "",
        };
        return (parameter.IsParams ? "params " : "") + modifier + TypeName(parameter.Type);
    }

    internal static string TypeName(ITypeSymbol type)
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                return parameter.Name;
            case IArrayTypeSymbol array:
                return TypeName(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]";
            case IPointerTypeSymbol pointer:
                return TypeName(pointer.PointedAtType) + "*";
            case IDynamicTypeSymbol:
                return "dynamic";
            case INamedTypeSymbol named:
                if (Keyword(named) is { } keyword)
                    return keyword;
                if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                    return TypeName(named.TypeArguments[0]) + "?";
                string name = named.ContainingType is { } outer
                    ? TypeName(outer) + "." + named.Name
                    : Qualifier(named) + named.Name;
                return named.TypeArguments.Length == 0
                    ? name
                    : name + "<" + string.Join(", ", named.TypeArguments.Select(TypeName)) + ">";
            default:
                return type.ToDisplayString();
        }
    }

    private static string Qualifier(INamedTypeSymbol type)
    {
        INamespaceSymbol ns = type.ContainingNamespace;
        if (ns.IsGlobalNamespace)
            return "";
        string name = ns.ToDisplayString();
        return UnqualifiedNamespaces.Contains(name) ? "" : name + ".";
    }

    private static string? Keyword(INamedTypeSymbol type)
    {
        if (type.IsNativeIntegerType)
            return type.SpecialType == SpecialType.System_IntPtr ? "nint" : "nuint";
        return type.SpecialType switch
        {
            SpecialType.System_Object => "object",
            SpecialType.System_String => "string",
            SpecialType.System_Boolean => "bool",
            SpecialType.System_Char => "char",
            SpecialType.System_SByte => "sbyte",
            SpecialType.System_Byte => "byte",
            SpecialType.System_Int16 => "short",
            SpecialType.System_UInt16 => "ushort",
            SpecialType.System_Int32 => "int",
            SpecialType.System_UInt32 => "uint",
            SpecialType.System_Int64 => "long",
            SpecialType.System_UInt64 => "ulong",
            SpecialType.System_Single => "float",
            SpecialType.System_Double => "double",
            SpecialType.System_Decimal => "decimal",
            SpecialType.System_Void => "void",
            _ => null,
        };
    }

    private static List<MetadataReference> References(string assemblyName)
    {
        Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase);
        string trusted = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "";
        foreach (string path in trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            paths.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        foreach (string path in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!paths.ContainsKey(name) && IsManaged(path))
                paths.Add(name, path);
        }

        return paths
            .Where(entry =>
                !string.Equals(entry.Key, "Darkraise.Tests", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(entry.Key, assemblyName, StringComparison.OrdinalIgnoreCase)
            )
            .Select(entry => (MetadataReference)MetadataReference.CreateFromFile(entry.Value))
            .ToList();
    }

    private static bool IsManaged(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using PEReader reader = new(stream);
        return reader.HasMetadata && reader.GetMetadataReader().IsAssembly;
    }

    private static List<ISourceGenerator> LoadSdkGenerators()
    {
        string root = Ancestor(typeof(object).Assembly.Location, 4);
        string packs = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");
        if (!Directory.Exists(packs))
            throw new InvalidOperationException($"The reference pack directory was not found: {packs}");
        string? version = Directory
            .EnumerateDirectories(packs)
            .Select(Path.GetFileName)
            .Where(name => name!.StartsWith("11.", StringComparison.Ordinal) && Version.TryParse(name.Split('-')[0], out _))
            .OrderBy(name => Version.Parse(name!.Split('-')[0]))
            .LastOrDefault();
        if (version is null)
            throw new InvalidOperationException($"No 11.* reference pack was found in {packs}");

        string analyzers = Path.Combine(packs, version, "analyzers", "dotnet", "cs");
        List<ISourceGenerator> generators = [];
        foreach (string file in SdkGenerators)
        {
            string path = Path.Combine(analyzers, file);
            if (!File.Exists(path))
                throw new InvalidOperationException($"The SDK generator was not found: {path}");
            foreach (Type type in LoadableTypes(Assembly.LoadFrom(path)))
            {
                if (type.IsAbstract || type.GetCustomAttribute<GeneratorAttribute>() is null)
                    continue;
                object instance = Activator.CreateInstance(type, nonPublic: true)!;
                generators.Add(
                    instance switch
                    {
                        IIncrementalGenerator incremental => incremental.AsSourceGenerator(),
                        ISourceGenerator source => source,
                        _ => throw new InvalidOperationException($"{type.FullName} is not a generator"),
                    }
                );
            }
        }
        return generators;
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException partial)
        {
            return partial.Types.OfType<Type>();
        }
    }

    private static string Ancestor(string path, int levels)
    {
        string current = path;
        for (int i = 0; i < levels; i++)
            current =
                Path.GetDirectoryName(current) ?? throw new InvalidOperationException($"{path} has no ancestor {levels} up");
        return current;
    }
}
