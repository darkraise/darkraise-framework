using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Darkraise.Testing.Generators.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators.Model;

internal static partial class ModelBuilder
{
    private const string Root = "Darkraise.Testing.";

    // A class or record class can hold tests through an attributed method of its own or one it inherits. A struct's
    // own attributed methods are read only to be reported.
    public static bool MayHoldTests(SyntaxNode node) =>
        AsClass(node) is { } declaration
            ? declaration.BaseList is not null || HasAttributedMethod(declaration)
            : node is StructDeclarationSyntax or RecordDeclarationSyntax && HasAttributedMethod((TypeDeclarationSyntax)node);

    private static bool HasAttributedMethod(TypeDeclarationSyntax declaration) =>
        declaration.Members.Any(member => member is MethodDeclarationSyntax { AttributeLists.Count: > 0 });

    public static bool MayDefineCollection(SyntaxNode node) => AsClass(node) is { AttributeLists.Count: > 0 };

    private static TypeDeclarationSyntax? AsClass(SyntaxNode node) =>
        node switch
        {
            ClassDeclarationSyntax type => type,
            RecordDeclarationSyntax record when !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) => record,
            _ => null,
        };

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
        string arguments = "";
        List<FixtureRequirement> requiredFixtures = [];
        List<TestMethodModel> methods = [];
        List<DiagnosticModel> diagnostics = [];
        // xUnit discovers no test in a struct either; each is reported rather than dropped without a word.
        if (type.TypeKind == TypeKind.Struct)
        {
            foreach ((IMethodSymbol method, _) in attributed)
                diagnostics.Add(
                    DiagnosticModel.Create(
                        Diagnostics.StructTest,
                        method.Locations.FirstOrDefault(),
                        fullName + "." + method.Name
                    )
                );
        }
        // An abstract class runs through its concrete subclasses, which report what they inherit.
        else if (!type.IsAbstract)
        {
            if (IsGeneric(type))
                diagnostics.Add(DiagnosticModel.Create(Diagnostics.GenericClass, type.Locations.FirstOrDefault(), fullName));
            else if (!Reachable(type))
                diagnostics.Add(
                    DiagnosticModel.Create(Diagnostics.Unreachable, type.Locations.FirstOrDefault(), "class", fullName)
                );
            else
            {
                Construction construction = ConstructionOf(type, symbols, fullName, out DiagnosticModel? unconstructible);
                if (construction is Construction.Injected or Construction.WithOutputHelper)
                {
                    var ctor = type.InstanceConstructors.Single(Reachable);
                    List<string> parameters = [];
                    foreach (var parameter in ctor.Parameters)
                    {
                        if (SymbolEqualityComparer.Default.Equals(parameter.Type, symbols.OutputHelper))
                        {
                            parameters.Add("context.TestOutputHelper");
                            continue;
                        }
                        string dependency = parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                        requiredFixtures.Add(
                            new FixtureRequirement(
                                dependency,
                                DiagnosticModel.Create(
                                    Diagnostics.Constructor,
                                    ctor.Locations.FirstOrDefault(),
                                    fullName,
                                    "missing fixture registration for " + dependency
                                )
                            )
                        );
                        parameters.Add("context.GetFixture<" + dependency + ">()");
                    }
                    arguments = string.Join(", ", parameters);
                }
                HashSet<string> duplicated = Duplicates(attributed, diagnostics);
                foreach ((IMethodSymbol method, AttributeData attribute) in attributed)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    bool isTheory = DerivesFrom(attribute.AttributeClass, symbols.Theory);
                    if (duplicated.Contains(method.Name))
                        continue;
                    if (Shape(method, isTheory, symbols) is { } problem)
                    {
                        diagnostics.Add(problem);
                        continue;
                    }
                    if (!method.IsStatic && construction == Construction.None)
                    {
                        if (unconstructible is not null)
                            diagnostics.Add(unconstructible);
                        unconstructible = null;
                        continue;
                    }
                    EquatableArray<DataSourceModel> sources = new([]);
                    if (isTheory)
                    {
                        if (Sources(method, type, symbols, context, diagnostics, cancellationToken) is not { } found)
                            continue;
                        sources = found;
                    }

                    if (Policy(attribute, method) is not { } policy)
                    {
                        diagnostics.Add(
                            DiagnosticModel.Create(
                                Diagnostics.InvalidPolicy,
                                method.Locations.FirstOrDefault(),
                                fullName + "." + method.Name
                            )
                        );
                        continue;
                    }
                    methods.Add(
                        new TestMethodModel(
                            Escape(method.Name),
                            method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            fullName + "." + method.Name,
                            method.IsStatic,
                            ReturnOf(method, symbols)!.Value,
                            policy,
                            !isTheory
                                && attribute.NamedArguments.Length == 0
                                && SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, fact),
                            Resources(method.GetAttributes()),
                            Traits(method.GetAttributes(), symbols),
                            isTheory,
                            new EquatableArray<string>([.. method.Parameters.Select(parameter => Literals.Type(parameter.Type))]),
                            sources,
                            SourceOf(type, method)
                        )
                    );
                }
            }
        }

        ImmutableArray<AttributeData> classAttributes = ClassAttributes(type, symbols);
        ImmutableArray<INamedTypeSymbol> interfaces = type.AllInterfaces;
        return new TestClassModel(
            fullName,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            arguments,
            new([.. requiredFixtures]),
            FixtureTypes(type, "IClassFixture"),
            AssemblyFixtures(type),
            Resources(BaseTypesFirst(type).SelectMany(t => t.GetAttributes())),
            Implements(interfaces, compilation.GetTypeByMetadataName(Root + "IAsyncLifetime")),
            Implements(interfaces, compilation.GetTypeByMetadataName("System.IAsyncDisposable")),
            Implements(interfaces, compilation.GetSpecialType(SpecialType.System_IDisposable)),
            Traits(classAttributes, symbols),
            classAttributes
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, symbols.Collection))
                ?.ConstructorArguments.FirstOrDefault()
                .Value as string,
            new EquatableArray<TestMethodModel>([.. methods]),
            new EquatableArray<DiagnosticModel>([.. diagnostics])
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
        return new CollectionDefinitionModel(name, disable, FixtureTypes(type, "ICollectionFixture"));
    }

    // Use the qualified C# type (including generic parameters). The display id alone
    // would merge an abstract Contract<T> with its concrete subclass Contract.
    public static EquatableArray<TestClassModel> Merge(ImmutableArray<TestClassModel?> models) =>
        new([
            .. models
                .OfType<TestClassModel>()
                .GroupBy(model => model.TypeName, StringComparer.Ordinal)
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

    // Null when a data attribute does not fit or there is none; the diagnostics then say why.
    private static EquatableArray<DataSourceModel>? Sources(
        IMethodSymbol method,
        INamedTypeSymbol type,
        Symbols symbols,
        GeneratorSyntaxContext context,
        List<DiagnosticModel> diagnostics,
        CancellationToken cancellationToken
    )
    {
        string theory = FullName(method.ContainingType) + "." + method.Name;
        List<DataSourceModel> sources = [];
        bool fits = true;
        foreach (AttributeData attribute in method.GetAttributes())
        {
            Location? location = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation();
            DataSourceModel? source;
            string? problem;
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, symbols.InlineData))
            {
                source = InlineRow(attribute, method, context, out problem);
                if (source is null)
                    diagnostics.Add(DiagnosticModel.Create(Diagnostics.InlineRow, location, theory, problem!));
            }
            else if (attribute.AttributeClass?.ToDisplayString() == Root + "CombinatorialDataAttribute")
            {
                if (!Matrix(method, context, sources, out problem))
                {
                    diagnostics.Add(DiagnosticModel.Create(Diagnostics.InlineRow, location, theory, problem!));
                    fits = false;
                }
                continue;
            }
            else if (
                SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, symbols.MemberData)
                || attribute.AttributeClass?.ToDisplayString() == Root + "ClassDataAttribute"
            )
            {
                source = MemberSource(attribute, type, method, context, out string name, out problem);
                if (source is null)
                    diagnostics.Add(DiagnosticModel.Create(Diagnostics.MemberData, location, name, theory, problem!));
            }
            else
                continue;
            if (source is null)
                fits = false;
            else
                sources.Add(source);
        }
        if (fits && sources.Count == 0)
            diagnostics.Add(DiagnosticModel.Create(Diagnostics.NoData, method.Locations.FirstOrDefault(), theory));
        return fits && sources.Count > 0 ? new EquatableArray<DataSourceModel>([.. sources]) : null;
    }

    // Each value is written as the expression generated code assigns to a local of the parameter's type, so the
    // conversion asked about is the one the compiler will apply.
    private static DataSourceModel? InlineRow(
        AttributeData attribute,
        IMethodSymbol method,
        GeneratorSyntaxContext context,
        out string? problem
    )
    {
        problem = null;
        ImmutableArray<IParameterSymbol> parameters = method.Parameters;
        TypedConstant data = attribute.ConstructorArguments.FirstOrDefault();
        // [InlineData(null)] passes a null array, which the attribute reads as one null argument.
        ImmutableArray<TypedConstant> values = data.IsNull ? ImmutableArray<TypedConstant>.Empty : data.Values;
        int count = data.IsNull ? 1 : values.Length;
        if (count != parameters.Length)
        {
            problem = "it has " + Count(count, "value") + " for " + Count(parameters.Length, "parameter");
            return null;
        }
        List<string> arguments = [];
        for (int i = 0; i < count; i++)
        {
            ITypeSymbol target = parameters[i].Type;
            if (!data.IsNull && values[i].Kind == TypedConstantKind.Error)
            {
                problem = "value " + Number(i + 1) + " is not a constant";
                return null;
            }
            string expression = data.IsNull ? Literals.Null(target) : Literals.Of(values[i], target);
            Conversion conversion = context.SemanticModel.ClassifyConversion(
                context.Node.SpanStart,
                SyntaxFactory.ParseExpression(expression),
                target
            );
            if (!conversion.Exists || !conversion.IsImplicit)
            {
                string shown = data.IsNull ? "null" : values[i].ToCSharpString();
                problem = "value " + Number(i + 1) + " (" + shown + ") does not convert to " + target.ToDisplayString();
                return null;
            }
            arguments.Add(expression);
        }
        return new DataSourceModel(new EquatableArray<string>([.. arguments]), null, null);
    }

    // The first shape problem of a method, checked in this order so each shape has one id.
    private static DiagnosticModel? Shape(IMethodSymbol method, bool isTheory, Symbols symbols)
    {
        string name = FullName(method.ContainingType) + "." + method.Name;
        Location? location = method.Locations.FirstOrDefault();
        if (method.IsGenericMethod)
            return DiagnosticModel.Create(Diagnostics.GenericMethod, location, name);
        if (method.IsAsync && method.ReturnsVoid)
            return DiagnosticModel.Create(Diagnostics.AsyncVoid, location, name);
        if (!Reachable(method))
            return DiagnosticModel.Create(Diagnostics.Unreachable, location, "method", name);
        if (ReturnOf(method, symbols) is null)
            return DiagnosticModel.Create(Diagnostics.ReturnType, location, name, method.ReturnType.ToDisplayString());
        if (!isTheory && method.Parameters.Length > 0)
            return DiagnosticModel.Create(Diagnostics.FactParameters, location, name);
        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (
                parameter.IsParams
                || parameter.RefKind != RefKind.None
                || parameter.Type.IsRefLikeType
                || parameter.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer
            )
                return DiagnosticModel.Create(Diagnostics.Parameter, parameter.Locations.FirstOrDefault(), name, parameter.Name);
        }
        return null;
    }

    // Every method of a name used twice is left out, since their ids would collide; each later one is reported.
    private static HashSet<string> Duplicates(
        List<(IMethodSymbol Method, AttributeData Attribute)> attributed,
        List<DiagnosticModel> diagnostics
    )
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        HashSet<string> duplicated = new(StringComparer.Ordinal);
        foreach ((IMethodSymbol method, _) in attributed)
        {
            if (seen.Add(method.Name))
                continue;
            duplicated.Add(method.Name);
            diagnostics.Add(
                DiagnosticModel.Create(
                    Diagnostics.DuplicateName,
                    method.Locations.FirstOrDefault(),
                    FullName(method.ContainingType),
                    method.Name
                )
            );
        }
        return duplicated;
    }

    private static string Count(int count, string noun) => Number(count) + " " + noun + (count == 1 ? "" : "s");

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Roslyn returns directly declared attributes only. Walk outwards so a nearer
    // collection or single-use trait takes precedence over an inherited one.
    private static ImmutableArray<AttributeData> ClassAttributes(INamedTypeSymbol type, Symbols symbols)
    {
        ImmutableArray<AttributeData>.Builder attributes = ImmutableArray.CreateBuilder<AttributeData>();
        HashSet<INamedTypeSymbol> seen = new(SymbolEqualityComparer.Default);
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (AttributeData attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass is not { } kind)
                    continue;
                if (SymbolEqualityComparer.Default.Equals(kind, symbols.Collection))
                {
                    if (seen.Add(kind))
                        attributes.Add(attribute);
                    continue;
                }
                if (!kind.AllInterfaces.Contains(symbols.TraitAttribute, SymbolEqualityComparer.Default))
                    continue;
                (bool inherited, bool multiple) = Usage(kind, symbols);
                if ((SymbolEqualityComparer.Default.Equals(current, type) || inherited) && (multiple || seen.Add(kind)))
                    attributes.Add(attribute);
            }
        }
        return attributes.ToImmutable();
    }

    private static (bool Inherited, bool Multiple) Usage(INamedTypeSymbol kind, Symbols symbols)
    {
        for (INamedTypeSymbol? current = kind; current is not null; current = current.BaseType)
        {
            foreach (AttributeData attribute in current.GetAttributes())
            {
                if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, symbols.AttributeUsage))
                    return (
                        !attribute.NamedArguments.Any(a => a.Key == "Inherited" && a.Value.Value is false),
                        attribute.NamedArguments.Any(a => a.Key == "AllowMultiple" && a.Value.Value is true)
                    );
            }
        }
        return (true, false);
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

    // Problem says why a class that is not static cannot be constructed; it is reported once its first instance test
    // is reached, so a class whose tests are all static stays silent.
    private static Construction ConstructionOf(
        INamedTypeSymbol type,
        Symbols symbols,
        string fullName,
        out DiagnosticModel? problem
    )
    {
        problem = null;
        if (type.IsStatic)
            return Construction.None;
        IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(Reachable)];
        if (constructors.Length != 1)
        {
            problem = DiagnosticModel.Create(
                Diagnostics.Constructor,
                type.Locations.FirstOrDefault(),
                fullName,
                constructors.Length == 0
                    ? "it has no public or internal constructor"
                    : "it has more than one public or internal constructor"
            );
            return Construction.None;
        }
        ImmutableArray<IParameterSymbol> parameters = constructors[0].Parameters;
        if (parameters.Length == 0)
            return Construction.Parameterless;
        if (parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(parameters[0].Type, symbols.OutputHelper))
            return Construction.WithOutputHelper;
        if (
            parameters.All(p => p.Type.IsReferenceType && p.RefKind == RefKind.None)
            && parameters.Count(p => SymbolEqualityComparer.Default.Equals(p.Type, symbols.OutputHelper)) <= 1
        )
            return Construction.Injected;
        problem = DiagnosticModel.Create(
            Diagnostics.Constructor,
            constructors[0].Locations.FirstOrDefault(),
            fullName,
            "its constructor takes a parameter other than one ITestOutputHelper"
        );
        return Construction.None;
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

    private static SourceModel SourceOf(INamedTypeSymbol type, IMethodSymbol method)
    {
        Location? location = method.Locations.FirstOrDefault(candidate => candidate.IsInSource);
        return new SourceModel(
            RuntimeNames.Namespace(type.ContainingNamespace),
            RuntimeNames.Nested(type),
            RuntimeNames.Of(method.ReturnType),
            new EquatableArray<string>([.. method.Parameters.Select(parameter => RuntimeNames.Of(parameter.Type))]),
            location?.SourceTree?.FilePath ?? "",
            location is null ? 0 : location.GetLineSpan().StartLinePosition.Line + 1
        );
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
        public INamedTypeSymbol? AttributeUsage { get; } = compilation.GetTypeByMetadataName("System.AttributeUsageAttribute");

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
