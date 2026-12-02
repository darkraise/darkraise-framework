using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Darkraise.Testing.Generators.Model;

// Type names as System.Type.ToString() prints them: namespace-qualified metadata names, + between nested types, every
// type argument (the containing types' first) in one bracket, and never a C# keyword.
internal static class RuntimeNames
{
    public static string Of(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => Of(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
            IPointerTypeSymbol pointer => Of(pointer.PointedAtType) + "*",
            IDynamicTypeSymbol => "System.Object",
            INamedTypeSymbol named => Named(named),
            _ => type.Name,
        };

    public static string Namespace(INamespaceSymbol? symbol)
    {
        List<string> parts = [];
        for (INamespaceSymbol? current = symbol; current is { IsGlobalNamespace: false }; current = current.ContainingNamespace)
            parts.Insert(0, current.Name);
        return string.Join(".", parts);
    }

    public static string Nested(INamedTypeSymbol type)
    {
        List<string> parts = [];
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
            parts.Insert(0, current.MetadataName);
        return string.Join("+", parts);
    }

    private static string Named(INamedTypeSymbol type)
    {
        string space = Namespace(type.ContainingNamespace);
        string name = space.Length == 0 ? Nested(type) : space + "." + Nested(type);
        List<ITypeSymbol> arguments = [];
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
            arguments.InsertRange(0, current.TypeArguments);
        return arguments.Count == 0 ? name : name + "[" + string.Join(",", arguments.Select(Of)) + "]";
    }
}
