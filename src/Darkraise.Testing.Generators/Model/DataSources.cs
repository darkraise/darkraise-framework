using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Darkraise.Testing.Generators.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Darkraise.Testing.Generators.Model;

internal static partial class ModelBuilder
{
    private const string RowHelper = "global::Darkraise.Testing.Running.TheoryRows";

    private static DataSourceModel? MemberSource(
        AttributeData attribute,
        INamedTypeSymbol type,
        IMethodSymbol test,
        GeneratorSyntaxContext context,
        out string name,
        out string? problem
    )
    {
        problem = null;
        ImmutableArray<TypedConstant> args = attribute.ConstructorArguments;
        if (attribute.AttributeClass?.ToDisplayString() == Root + "ClassDataAttribute")
        {
            name = args.FirstOrDefault().Value?.ToString() ?? "";
            if (args.FirstOrDefault().Value is not INamedTypeSymbol source || !CanCreate(source))
            {
                problem = "the class needs an accessible parameterless constructor";
                return null;
            }
            return Rows(
                source,
                "new " + Literals.Type(source) + "()",
                name,
                test,
                context.SemanticModel.Compilation,
                out problem
            );
        }

        name = args.FirstOrDefault().Value as string ?? "";
        INamedTypeSymbol owner =
            attribute.NamedArguments.FirstOrDefault(n => n.Key == "MemberType").Value.Value as INamedTypeSymbol ?? type;
        string arguments =
            args.Length < 2 ? ""
            : args[1].IsNull ? "null!"
            : string.Join(", ", args[1].Values.Select(v => v.IsNull ? "null!" : Literals.Of(v, v.Type)));

        for (INamedTypeSymbol? current = owner; current is not null; current = current.BaseType)
        {
            var members = current.GetMembers(name);
            if (members.Length == 0)
                continue;
            string access = current.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + Escape(name);
            string label = FullName(current) + "." + name;
            if (arguments.Length == 0)
            {
                foreach (ISymbol member in members)
                {
                    if (!member.IsStatic || !Reachable(member))
                        continue;
                    if (member is IFieldSymbol field)
                        return Rows(field.Type, access, label, test, context.SemanticModel.Compilation, out problem);
                    if (member is IPropertySymbol { GetMethod: { } getter } property && Reachable(getter))
                        return Rows(property.Type, access, label, test, context.SemanticModel.Compilation, out problem);
                }
            }
            // Let the C# binder rank every overload, including constant conversions.
            string call = access + "(" + arguments + ")";
            SymbolInfo info = context.SemanticModel.GetSpeculativeSymbolInfo(
                context.Node.SpanStart,
                SyntaxFactory.ParseExpression(call),
                SpeculativeBindingOption.BindAsExpression
            );
            if (info.Symbol is IMethodSymbol { IsStatic: true, IsGenericMethod: false } method && Reachable(method))
                return Rows(method.ReturnType, call, label, test, context.SemanticModel.Compilation, out problem);
            problem = "no unique accessible static overload accepts the arguments";
            return null;
        }
        problem = "no member of that name exists on " + FullName(owner);
        return null;
    }

    private static bool CanCreate(INamedTypeSymbol type) =>
        type is { IsAbstract: false, IsUnboundGenericType: false }
        && Reachable(type)
        && type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && Reachable(c));

    private static DataSourceModel? Rows(
        ITypeSymbol type,
        string read,
        string label,
        IMethodSymbol test,
        Compilation compilation,
        out string? problem
    )
    {
        problem = null;
        if (
            type is INamedTypeSymbol { Arity: 1, Name: "Task" or "ValueTask" } task
            && task.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks"
        )
        {
            type = task.TypeArguments[0];
            read = RowHelper + ".Await(() => " + read + (task.Name == "ValueTask" ? ".AsTask()" : "") + ")";
        }
        IEnumerable<INamedTypeSymbol> candidates = type.AllInterfaces;
        if (type is INamedTypeSymbol named)
            candidates = new[] { named }.Concat(candidates);

        foreach (INamedTypeSymbol sequence in candidates)
        {
            if (
                sequence.Arity != 1
                || sequence.Name is not ("IEnumerable" or "IAsyncEnumerable")
                || sequence.ContainingNamespace.ToDisplayString() != "System.Collections.Generic"
            )
                continue;
            ITypeSymbol item = sequence.TypeArguments[0];
            bool metadata =
                item is INamedTypeSymbol { Name: "TheoryDataRow" }
                && item.ContainingNamespace.ToDisplayString() == "Darkraise.Testing";
            if (!metadata && item is not IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Object })
                continue;
            INamedTypeSymbol? typed =
                metadata ? (INamedTypeSymbol)item
                : type is INamedTypeSymbol { Name: "TheoryData" } data
                && data.ContainingNamespace.ToDisplayString() == "Darkraise.Testing"
                    ? data
                : null;
            if (typed is { Arity: > 0 })
            {
                if (typed.Arity != test.Parameters.Length)
                {
                    problem = $"the provider supplies {typed.Arity} columns for {test.Parameters.Length} parameters";
                    return null;
                }
                for (int i = 0; i < typed.Arity; i++)
                {
                    if (!compilation.ClassifyCommonConversion(typed.TypeArguments[i], test.Parameters[i].Type).IsImplicit)
                    {
                        problem = $"column {i + 1} of type {typed.TypeArguments[i]} cannot convert to {test.Parameters[i].Type}";
                        return null;
                    }
                }
            }
            string element = metadata ? "global::Darkraise.Testing.TheoryDataRow" : "object?[]";
            bool async = sequence.Name == "IAsyncEnumerable";
            string expr = async
                ? RowHelper
                    + ".Collect<"
                    + element
                    + ">(() => "
                    + read
                    + ", static row => "
                    + (metadata ? "row.Snapshot()" : "(object?[])row.Clone()")
                    + ")"
                : "(global::System.Collections.Generic.IEnumerable<" + element + ">)(object)" + read;
            return new DataSourceModel(
                default,
                expr,
                label,
                metadata,
                async,
                typed is null ? default : new EquatableArray<string>([.. typed.TypeArguments.Select(Literals.Type)])
            );
        }
        problem = "expected a sequence of object[] or TheoryDataRow values";
        return null;
    }

    private static bool Matrix(
        IMethodSymbol method,
        GeneratorSyntaxContext context,
        List<DataSourceModel> sources,
        out string? problem
    )
    {
        problem = null;
        List<string[]> rows = [Array.Empty<string>()];
        foreach (var parameter in method.Parameters)
        {
            var values = parameter
                .GetAttributes()
                .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Root + "ValuesAttribute");
            if (values is null)
            {
                problem = "missing Values for " + parameter.Name;
                return false;
            }
            TypedConstant data = values.ConstructorArguments[0];
            string[] expressions = data.IsNull
                ? [Literals.Null(parameter.Type)]
                : [.. data.Values.Select(v => Literals.Of(v, parameter.Type))];
            if (expressions.Length == 0 || (long)rows.Count * expressions.Length > 4096)
            {
                problem = "a combination must yield between 1 and 4096 rows";
                return false;
            }
            foreach (string expression in expressions)
            {
                if (
                    !context
                        .SemanticModel.ClassifyConversion(
                            context.Node.SpanStart,
                            SyntaxFactory.ParseExpression(expression),
                            parameter.Type
                        )
                        .IsImplicit
                )
                {
                    problem = "a choice cannot convert to " + parameter.Type;
                    return false;
                }
            }
            rows = [.. rows.SelectMany(row => expressions.Select(value => (string[])[.. row, value]))];
        }
        foreach (string[] row in rows)
            sources.Add(new DataSourceModel(new EquatableArray<string>(row), null, null));
        return true;
    }
}
