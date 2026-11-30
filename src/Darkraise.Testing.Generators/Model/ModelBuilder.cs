using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Testing.Generators.Model;

internal static class ModelBuilder
{
    public const string FactAttributeName = "Darkraise.Testing.FactAttribute";
    public const string TheoryAttributeName = "Darkraise.Testing.TheoryAttribute";

    public static bool HasAttributedMethod(ClassDeclarationSyntax declaration) =>
        declaration.Members.Any(member => member is MethodDeclarationSyntax { AttributeLists.Count: > 0 });

    // Null when the class declares no method carrying a test attribute.
    public static TestClassModel? Build(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        Compilation compilation = context.SemanticModel.Compilation;
        if (
            context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol type
            || compilation.GetTypeByMetadataName(FactAttributeName) is not { } fact
        )
            return null;
        INamedTypeSymbol? theory = compilation.GetTypeByMetadataName(TheoryAttributeName);

        List<(IMethodSymbol Method, AttributeData Attribute)> attributed = [];
        foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.MethodKind == MethodKind.Ordinary && TestAttribute(method, fact) is { } attribute)
                attributed.Add((method, attribute));
        }
        if (attributed.Count == 0)
            return null;

        string fullName = FullName(type);
        Construction construction = ConstructionOf(type, compilation);
        bool classRuns = !type.IsAbstract && !IsGeneric(type) && Reachable(type);
        List<TestMethodModel> methods = [];
        foreach (
            (IMethodSymbol method, AttributeData attribute) in attributed.OrderBy(Path, StringComparer.Ordinal).ThenBy(Position)
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (
                !classRuns
                || DerivesFrom(attribute.AttributeClass, theory)
                || method.IsGenericMethod
                || method.Parameters.Length > 0
                || (method.IsAsync && method.ReturnsVoid)
                || !Reachable(method)
                || ReturnOf(method, compilation) is not { } returns
                || (!method.IsStatic && construction == Construction.None)
            )
                continue;

            string id = fullName + "." + method.Name;
            methods.Add(
                new TestMethodModel(
                    Escape(method.Name),
                    id,
                    method.IsStatic,
                    returns,
                    Named<string>(attribute, "DisplayName") ?? id,
                    Named<string>(attribute, "Skip"),
                    Named<int>(attribute, "Timeout")
                )
            );
        }

        ImmutableArray<INamedTypeSymbol> interfaces = type.AllInterfaces;
        return new TestClassModel(
            fullName,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            construction,
            Implements(interfaces, compilation.GetTypeByMetadataName("Darkraise.Testing.IAsyncLifetime")),
            Implements(interfaces, compilation.GetTypeByMetadataName("System.IAsyncDisposable")),
            Implements(interfaces, compilation.GetSpecialType(SpecialType.System_IDisposable)),
            new EquatableArray<TestMethodModel>([.. methods])
        );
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

    private static Construction ConstructionOf(INamedTypeSymbol type, Compilation compilation)
    {
        if (type.IsStatic)
            return Construction.None;
        IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(Reachable)];
        if (constructors.Length != 1)
            return Construction.None;
        ImmutableArray<IParameterSymbol> parameters = constructors[0].Parameters;
        if (parameters.Length == 0)
            return Construction.Parameterless;
        INamedTypeSymbol? helper = compilation.GetTypeByMetadataName("Darkraise.Testing.ITestOutputHelper");
        return parameters.Length == 1 && SymbolEqualityComparer.Default.Equals(parameters[0].Type, helper)
            ? Construction.WithOutputHelper
            : Construction.None;
    }

    private static ReturnKind? ReturnOf(IMethodSymbol method, Compilation compilation)
    {
        if (method.ReturnsVoid)
            return ReturnKind.Void;
        if (
            SymbolEqualityComparer.Default.Equals(
                method.ReturnType,
                compilation.GetTypeByMetadataName("System.Threading.Tasks.Task")
            )
        )
            return ReturnKind.Task;
        if (
            SymbolEqualityComparer.Default.Equals(
                method.ReturnType,
                compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask")
            )
        )
            return ReturnKind.ValueTask;
        return null;
    }

    private static bool Implements(ImmutableArray<INamedTypeSymbol> interfaces, INamedTypeSymbol? candidate) =>
        candidate is not null && interfaces.Contains(candidate, SymbolEqualityComparer.Default);

    private static T? Named<T>(AttributeData attribute, string name)
    {
        foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
        {
            if (argument.Key == name && argument.Value.Value is T value)
                return value;
        }
        return default;
    }

    private static string Path((IMethodSymbol Method, AttributeData Attribute) entry) =>
        entry.Method.Locations.FirstOrDefault(location => location.IsInSource)?.SourceTree?.FilePath ?? "";

    private static int Position((IMethodSymbol Method, AttributeData Attribute) entry) =>
        entry.Method.Locations.FirstOrDefault(location => location.IsInSource)?.SourceSpan.Start ?? 0;

    private static string Escape(string name) => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
}
