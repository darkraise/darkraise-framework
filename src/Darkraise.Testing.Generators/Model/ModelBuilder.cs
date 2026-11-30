using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Darkraise.Testing.Generators.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators.Model;

internal static class ModelBuilder
{
    private const string Root = "Darkraise.Testing.";

    // A class can hold tests through an attributed method of its own or one it inherits.
    public static bool MayHoldTests(ClassDeclarationSyntax declaration) =>
        declaration.BaseList is not null
        || declaration.Members.Any(member => member is MethodDeclarationSyntax { AttributeLists.Count: > 0 });

    public static bool MayDefineCollection(SyntaxNode node) => node is ClassDeclarationSyntax { AttributeLists.Count: > 0 };

    // Null when neither the class nor a base type declares a method carrying a test attribute.
    public static TestClassModel? Build(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        Compilation compilation = context.SemanticModel.Compilation;
        if (
            context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol type
            || compilation.GetTypeByMetadataName(Root + "FactAttribute") is not { } fact
        )
            return null;
        Symbols symbols = new(compilation);

        List<(IMethodSymbol Method, AttributeData Attribute)> attributed = [];
        foreach (INamedTypeSymbol declaring in BaseTypesFirst(type))
        {
            List<(IMethodSymbol, AttributeData)> own = [];
            foreach (IMethodSymbol method in declaring.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.MethodKind == MethodKind.Ordinary && TestAttribute(method, fact) is { } attribute)
                    own.Add((method, attribute));
            }
            attributed.AddRange(own.OrderBy(Path, StringComparer.Ordinal).ThenBy(Position));
        }
        if (attributed.Count == 0)
            return null;

        string fullName = FullName(type);
        Construction construction = ConstructionOf(type, symbols);
        bool classRuns = !type.IsAbstract && !IsGeneric(type) && Reachable(type);
        List<TestMethodModel> methods = [];
        foreach ((IMethodSymbol method, AttributeData attribute) in attributed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool isTheory = DerivesFrom(attribute.AttributeClass, symbols.Theory);
            if (
                !classRuns
                || method.IsGenericMethod
                || (!isTheory && method.Parameters.Length > 0)
                || method.Parameters.Any(parameter => parameter.IsParams || parameter.RefKind != RefKind.None)
                || (method.IsAsync && method.ReturnsVoid)
                || !Reachable(method)
                || ReturnOf(method, symbols) is not { } returns
                || (!method.IsStatic && construction == Construction.None)
            )
                continue;

            methods.Add(
                new TestMethodModel(
                    Escape(method.Name),
                    fullName + "." + method.Name,
                    method.IsStatic,
                    returns,
                    Creation(attribute),
                    Traits(method.GetAttributes(), symbols),
                    isTheory,
                    new EquatableArray<string>([.. method.Parameters.Select(parameter => Literals.Type(parameter.Type))]),
                    isTheory ? Sources(method, type, symbols) : new EquatableArray<DataSourceModel>([])
                )
            );
        }

        ImmutableArray<AttributeData> classAttributes = type.GetAttributes();
        ImmutableArray<INamedTypeSymbol> interfaces = type.AllInterfaces;
        return new TestClassModel(
            fullName,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            construction,
            Implements(interfaces, compilation.GetTypeByMetadataName(Root + "IAsyncLifetime")),
            Implements(interfaces, compilation.GetTypeByMetadataName("System.IAsyncDisposable")),
            Implements(interfaces, compilation.GetSpecialType(SpecialType.System_IDisposable)),
            Traits(classAttributes, symbols),
            classAttributes
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.Collection))
                ?.ConstructorArguments.FirstOrDefault()
                .Value as string,
            new EquatableArray<TestMethodModel>([.. methods])
        );
    }

    public static CollectionDefinitionModel? BuildDefinition(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        if (
            context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol type
            || context.SemanticModel.Compilation.GetTypeByMetadataName(Root + "CollectionDefinitionAttribute")
                is not { } definition
        )
            return null;
        AttributeData? attribute = type.GetAttributes()
            .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, definition));
        if (attribute is null || attribute.ConstructorArguments.FirstOrDefault().Value is not string name)
            return null;
        bool disable = attribute.NamedArguments.Any(n => n.Key == "DisableParallelization" && n.Value.Value is true);
        return new CollectionDefinitionModel(name, disable);
    }

    // One model per class: a partial class is found once per declaration.
    public static EquatableArray<TestClassModel> Merge(ImmutableArray<TestClassModel?> models) =>
        new([
            .. models
                .OfType<TestClassModel>()
                .GroupBy(model => model.FullName, StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(model => model.FullName, StringComparer.Ordinal),
        ]);

    public static EquatableArray<CollectionDefinitionModel> MergeDefinitions(
        ImmutableArray<CollectionDefinitionModel?> definitions
    ) => new([.. definitions.OfType<CollectionDefinitionModel>().Distinct()]);

    private static IEnumerable<INamedTypeSymbol> BaseTypesFirst(INamedTypeSymbol type)
    {
        Stack<INamedTypeSymbol> chain = new();
        for (
            INamedTypeSymbol? current = type;
            current is not null && current.SpecialType != SpecialType.System_Object;
            current = current.BaseType
        )
            chain.Push(current);
        return chain;
    }

    private static EquatableArray<DataSourceModel> Sources(IMethodSymbol method, INamedTypeSymbol type, Symbols symbols)
    {
        List<DataSourceModel> sources = [];
        foreach (AttributeData attribute in method.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, symbols.InlineData))
            {
                if (InlineRow(attribute, method) is { } row)
                    sources.Add(row);
            }
            else if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, symbols.MemberData))
            {
                if (MemberSource(attribute, type) is { } member)
                    sources.Add(member);
            }
        }
        return new EquatableArray<DataSourceModel>([.. sources]);
    }

    private static DataSourceModel? InlineRow(AttributeData attribute, IMethodSymbol method)
    {
        if (attribute.ConstructorArguments.Length != 1)
            return null;
        TypedConstant data = attribute.ConstructorArguments[0];
        ImmutableArray<IParameterSymbol> parameters = method.Parameters;
        // [InlineData(null)] passes a null array, which the attribute reads as one null argument.
        if (data.IsNull)
        {
            return parameters.Length == 1
                ? new DataSourceModel(new EquatableArray<string>([Literals.Null(parameters[0].Type)]), null, null)
                : null;
        }
        ImmutableArray<TypedConstant> values = data.Values;
        if (values.Length != parameters.Length || values.Any(value => value.Kind == TypedConstantKind.Error))
            return null;
        List<string> arguments = [];
        for (int i = 0; i < values.Length; i++)
            arguments.Add(Literals.Of(values[i], parameters[i].Type));
        return new DataSourceModel(new EquatableArray<string>([.. arguments]), null, null);
    }

    private static DataSourceModel? MemberSource(AttributeData attribute, INamedTypeSymbol type)
    {
        if (attribute.ConstructorArguments.FirstOrDefault().Value is not string name)
            return null;
        INamedTypeSymbol owner =
            attribute.NamedArguments.FirstOrDefault(n => n.Key == "MemberType").Value.Value as INamedTypeSymbol ?? type;
        for (INamedTypeSymbol? current = owner; current is not null; current = current.BaseType)
        {
            foreach (ISymbol member in current.GetMembers(name))
            {
                if (!member.IsStatic)
                    continue;
                string access =
                    member.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + Escape(name);
                string? read = member switch
                {
                    IMethodSymbol { Parameters.Length: 0, IsGenericMethod: false } => access + "()",
                    IPropertySymbol { Parameters.Length: 0, GetMethod: not null } => access,
                    IFieldSymbol => access,
                    _ => null,
                };
                if (read is not null)
                    return new DataSourceModel(
                        new EquatableArray<string>([]),
                        read,
                        FullName(member.ContainingType) + "." + name
                    );
            }
        }
        return null;
    }

    private static EquatableArray<string> Traits(ImmutableArray<AttributeData> attributes, Symbols symbols) =>
        new([
            .. attributes
                .Where(attribute =>
                    attribute.AttributeClass?.AllInterfaces.Contains(symbols.TraitAttribute, SymbolEqualityComparer.Default)
                    == true
                )
                .Select(Creation),
        ]);

    // The attribute as a new expression, so the registry can ask the instance what it computes in its constructor.
    private static string Creation(AttributeData attribute)
    {
        INamedTypeSymbol type = attribute.AttributeClass!;
        IMethodSymbol? constructor = attribute.AttributeConstructor;
        List<string> arguments = [];
        for (int i = 0; i < attribute.ConstructorArguments.Length; i++)
            arguments.Add(Literals.Of(attribute.ConstructorArguments[i], constructor?.Parameters[i].Type));
        string text =
            "new " + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "(" + string.Join(", ", arguments) + ")";
        if (attribute.NamedArguments.Length == 0)
            return text;
        List<string> named = [];
        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
        {
            ITypeSymbol? memberType = type.GetMembers(argument.Key).FirstOrDefault() switch
            {
                IPropertySymbol property => property.Type,
                IFieldSymbol field => field.Type,
                _ => argument.Value.Type,
            };
            named.Add(Escape(argument.Key) + " = " + Literals.Of(argument.Value, memberType));
        }
        return text + " { " + string.Join(", ", named) + " }";
    }

    private static AttributeData? TestAttribute(IMethodSymbol method, INamedTypeSymbol fact) =>
        method.GetAttributes().FirstOrDefault(attribute => DerivesFrom(attribute.AttributeClass, fact));

    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol? baseType)
    {
        for (INamedTypeSymbol? current = type; current is not null && baseType is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        }
        return false;
    }

    private static string FullName(INamedTypeSymbol type)
    {
        string name = type.Name;
        for (INamedTypeSymbol? outer = type.ContainingType; outer is not null; outer = outer.ContainingType)
            name = outer.Name + "." + name;
        return type.ContainingNamespace.IsGlobalNamespace ? name : type.ContainingNamespace.ToDisplayString() + "." + name;
    }

    private static bool IsGeneric(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.TypeParameters.Length > 0)
                return true;
        }
        return false;
    }

    // The registry is generated into the same assembly, so internal members are reachable.
    private static bool Reachable(ISymbol symbol)
    {
        for (ISymbol? current = symbol; current is not null and not INamespaceSymbol; current = current.ContainingType)
        {
            if (
                current.DeclaredAccessibility
                is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
            )
                return false;
        }
        return true;
    }

    private static Construction ConstructionOf(INamedTypeSymbol type, Symbols symbols)
    {
        if (type.IsStatic)
            return Construction.None;
        IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(Reachable)];
        if (constructors.Length != 1)
            return Construction.None;
        ImmutableArray<IParameterSymbol> parameters = constructors[0].Parameters;
        if (parameters.Length == 0)
            return Construction.Parameterless;
        return parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(parameters[0].Type, symbols.OutputHelper)
            ? Construction.WithOutputHelper
            : Construction.None;
    }

    private static ReturnKind? ReturnOf(IMethodSymbol method, Symbols symbols)
    {
        if (method.ReturnsVoid)
            return ReturnKind.Void;
        if (SymbolEqualityComparer.Default.Equals(method.ReturnType, symbols.Task))
            return ReturnKind.Task;
        if (SymbolEqualityComparer.Default.Equals(method.ReturnType, symbols.ValueTask))
            return ReturnKind.ValueTask;
        return null;
    }

    private static bool Implements(ImmutableArray<INamedTypeSymbol> interfaces, INamedTypeSymbol? candidate) =>
        candidate is not null && interfaces.Contains(candidate, SymbolEqualityComparer.Default);

    private static string Path((IMethodSymbol Method, AttributeData Attribute) entry) =>
        entry.Method.Locations.FirstOrDefault(location => location.IsInSource)?.SourceTree?.FilePath ?? "";

    private static int Position((IMethodSymbol Method, AttributeData Attribute) entry) =>
        entry.Method.Locations.FirstOrDefault(location => location.IsInSource)?.SourceSpan.Start ?? 0;

    private static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

    private sealed class Symbols(Compilation compilation)
    {
        public INamedTypeSymbol? Theory { get; } = compilation.GetTypeByMetadataName(Root + "TheoryAttribute");

        public INamedTypeSymbol? InlineData { get; } = compilation.GetTypeByMetadataName(Root + "InlineDataAttribute");

        public INamedTypeSymbol? MemberData { get; } = compilation.GetTypeByMetadataName(Root + "MemberDataAttribute");

        public INamedTypeSymbol? TraitAttribute { get; } = compilation.GetTypeByMetadataName(Root + "ITraitAttribute");

        public INamedTypeSymbol? Collection { get; } = compilation.GetTypeByMetadataName(Root + "CollectionAttribute");

        public INamedTypeSymbol? OutputHelper { get; } = compilation.GetTypeByMetadataName(Root + "ITestOutputHelper");

        public INamedTypeSymbol? Task { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");

        public INamedTypeSymbol? ValueTask { get; } = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
    }
}
