using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Testing.Generators.Emit;
using Microsoft.CodeAnalysis;

namespace Darkraise.Testing.Generators.Model;

internal static partial class ModelBuilder
{
    private static EquatableArray<string> FixtureTypes(INamedTypeSymbol type, string marker) =>
        new([
            .. type
                .AllInterfaces.Where(i =>
                    i.Name == marker && i.Arity == 1 && i.ContainingNamespace.ToDisplayString() == "Darkraise.Testing"
                )
                .Select(i => Literals.Type(i.TypeArguments[0])),
        ]);

    private static EquatableArray<string> AssemblyFixtures(INamedTypeSymbol type) =>
        new([
            .. type
                .ContainingAssembly.GetAttributes()
                .Where(a => a.AttributeClass?.ToDisplayString() == Root + "AssemblyFixtureAttribute")
                .Select(a => a.ConstructorArguments.FirstOrDefault().Value)
                .OfType<INamedTypeSymbol>()
                .Select(Literals.Type),
        ]);

    private static EquatableArray<string> Resources(IEnumerable<AttributeData> attributes) =>
        new([
            .. attributes
                .Where(a => a.AttributeClass?.ToDisplayString() == Root + "ResourceAttribute")
                .Select(a => a.ConstructorArguments.FirstOrDefault().Value)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal),
        ]);

    private static string? Policy(AttributeData attribute, IMethodSymbol method)
    {
        string expression = Creation(attribute);
        bool conditional = false;
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == "Retry" && argument.Value.Value is < 0 || argument.Key == "Repeat" && argument.Value.Value is < 1)
                return null;
            if (argument.Key is not ("SkipWhen" or "SkipUnless") || argument.Value.Value is not string name)
                continue;
            if (conditional)
                return null;
            conditional = true;
            var condition = method
                .ContainingType.GetMembers(name)
                .FirstOrDefault(member =>
                    member.IsStatic
                    && Reachable(member)
                    && member switch
                    {
                        IPropertySymbol { GetMethod: { } getter, Type.SpecialType: SpecialType.System_Boolean } => Reachable(
                            getter
                        ),
                        IFieldSymbol { Type.SpecialType: SpecialType.System_Boolean } => true,
                        IMethodSymbol
                        {
                            MethodKind: MethodKind.Ordinary,
                            Arity: 0,
                            Parameters.Length: 0,
                            ReturnType.SpecialType: SpecialType.System_Boolean
                        } => true,
                        _ => false,
                    }
                );
            if (condition is null)
                return null;
            string receiver = method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            string call = receiver + "." + Escape(condition.Name) + (condition is IMethodSymbol ? "()" : "");
            expression =
                "global::Darkraise.Testing.Running.TestClassCases.Conditional("
                + expression
                + ", "
                + (argument.Key == "SkipUnless" ? "!" : "")
                + call
                + ")";
        }
        return expression;
    }

    // Join the collection definitions only after partial declarations are merged. A fixture key
    // includes its scope so the same type in unrelated groups never shares an instance.
    public static TestClassModel BindFixtures(TestClassModel model, EquatableArray<CollectionDefinitionModel> definitions)
    {
        if (model.Methods.Count == 0)
            return model;
        List<string> registrations = [];
        HashSet<string> available = new(StringComparer.Ordinal);
        void Include(string scope, EquatableArray<string> types)
        {
            foreach (string type in types)
            {
                if (available.Add(type))
                    registrations.Add(
                        "new global::Darkraise.Testing.Running.FixtureRegistration("
                            + Literals.String(scope)
                            + ", typeof("
                            + type
                            + "), static () => new "
                            + type
                            + "())"
                    );
            }
        }
        Include("assembly", model.AssemblyFixtures);
        if (model.Collection is { } collection)
            foreach (var definition in definitions.Where(d => d.Name == collection))
                Include("collection:" + collection, definition.Fixtures);
        Include("class:" + model.FullName, model.ClassFixtures);
        if (model.Methods.Any(method => !method.IsStatic))
        {
            foreach (var dependency in model.RequiredFixtures)
            {
                if (!available.Contains(dependency.Type))
                    return model with
                    {
                        Methods = new([.. model.Methods.Where(m => m.IsStatic)]),
                        Diagnostics = new([.. model.Diagnostics, dependency.Missing]),
                    };
            }
        }
        return model with { Registrations = new([.. registrations]) };
    }
}
