using System.Globalization;
using Darkraise.Tests.Testing.Assertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Darkraise.Tests.Testing.Census;

public sealed class CensusCompletenessTests
{
    private static readonly string[] Exclusions =
    [
        "excluded: not in the surface of spec §3.3",
        "excluded: cannot be written without reflection",
    ];

    private static readonly Lazy<List<CensusRow>> Table = new(ReadTable);

    [Fact]
    public void No_row_is_pending()
    {
        Assert.NotEmpty(Table.Value);
        Assert.Empty(Table.Value.Where(row => row.Status == "pending").Select(row => row.Overload));
        foreach (CensusRow row in Table.Value.Where(row => row.Status.StartsWith("excluded", StringComparison.Ordinal)))
        {
            Assert.Equal((row.Overload, 0), (row.Overload, row.SliceUses));
            Assert.Contains(row.Status, Exclusions);
        }
        Assert.All(Table.Value, row => Assert.True(row.Status == "implemented" || Exclusions.Contains(row.Status), row.Overload));
    }

    [Fact]
    public void Every_implemented_row_exists_with_xunits_parameter_list()
    {
        CSharpCompilation compilation = CallSiteCensus.Compile("Probe", [("a.cs", "class C { }")], []);
        Dictionary<string, string> xunit = PublicMethods(compilation, "Xunit");
        Dictionary<string, string> framework = PublicMethods(compilation, "Darkraise.Testing");

        List<string> problems = [];
        foreach (CensusRow row in Implemented())
        {
            if (!xunit.TryGetValue(row.Overload, out string? xunitReturn))
                problems.Add($"{row.Overload}: no xunit method");
            else if (!framework.TryGetValue(row.Overload, out string? frameworkReturn))
                problems.Add($"{row.Overload}: no framework method");
            else if (xunitReturn != frameworkReturn)
                problems.Add($"{row.Overload}: returns {frameworkReturn}, xunit returns {xunitReturn}");
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void Every_implemented_row_has_a_passing_and_a_failing_case()
    {
        HashSet<string> overloads = [.. Table.Value.Select(row => row.Overload)];
        List<string> problems = [];
        foreach (CensusRow row in Implemented())
        {
            string method = row.Overload[..row.Overload.IndexOfAny(['<', '('])];
            if (
                method.StartsWith("Record.", StringComparison.Ordinal)
                || method is "Assert.Skip" or "Assert.SkipWhen" or "Assert.SkipUnless"
            )
                continue;
            DifferentialCase[] cases = [.. DifferentialCases.All.Where(c => c.Overload == row.Overload)];
            if (method != "Assert.Fail" && !cases.Any(c => c.ExpectPass))
                problems.Add($"{row.Overload}: no passing case");
            if (!cases.Any(c => !c.ExpectPass))
                problems.Add($"{row.Overload}: no failing case");
        }
        foreach (string overload in DifferentialCases.All.Select(c => c.Overload).Distinct().Where(o => !overloads.Contains(o)))
            problems.Add($"{overload}: a case names an overload the table does not hold");

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    // A case names its overload as the constant first argument of DifferentialCases.Case; each assertion call in its
    // arguments that is not itself an argument of another assertion call must bind that overload.
    [Fact]
    public void Differential_cases_bind_the_overload_they_name()
    {
        string folder = Path.Combine(CallSiteCensus.RepositoryRoot(), "tests", "Darkraise.Tests", "Testing", "Assertions");
        List<(string Path, string Text)> sources =
        [
            .. Directory
                .EnumerateFiles(folder, "*.cs")
                .Order(StringComparer.Ordinal)
                .Select(path => (path, File.ReadAllText(path))),
        ];
        CSharpCompilation compilation = CallSiteCensus.Compile("Darkraise.Tests", sources, ["Xunit"]);

        List<string> problems = [];
        HashSet<string> read = new(StringComparer.Ordinal);
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (
                InvocationExpressionSyntax invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            )
            {
                if (
                    model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol { Name: "Case" } method
                    || method.ContainingType.Name != "DifferentialCases"
                )
                    continue;
                ArgumentListSyntax arguments = invocation.ArgumentList;
                if (model.GetConstantValue(arguments.Arguments[0].Expression).Value is not string overload)
                {
                    problems.Add($"{Location(invocation)}: the overload is not a constant");
                    continue;
                }
                read.Add(overload);
                foreach (string side in new[] { "Xunit", "Darkraise.Testing" })
                {
                    string[] bound = [.. OuterAssertions(model, arguments, side)];
                    if (bound.Length == 0)
                        problems.Add($"{Location(invocation)}: no {side} call in a case of {overload}");
                    foreach (string signature in bound.Where(signature => signature != overload))
                        problems.Add($"{Location(invocation)}: {side} binds {signature} in a case of {overload}");
                }
            }
        }

        string[] unread = [.. DifferentialCases.All.Select(c => c.Overload).Distinct().Where(o => !read.Contains(o))];
        Assert.True(unread.Length == 0, "cases built outside DifferentialCases.Case: " + string.Join(", ", unread));
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static IEnumerable<CensusRow> Implemented() => Table.Value.Where(row => row.Status == "implemented");

    private static IEnumerable<string> OuterAssertions(SemanticModel model, ArgumentListSyntax arguments, string namespaceName)
    {
        foreach (InvocationExpressionSyntax call in arguments.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (AssertionSignature(model, call, namespaceName) is not { } signature)
                continue;
            bool nested = call.Ancestors()
                .TakeWhile(node => node != arguments)
                .OfType<ArgumentListSyntax>()
                .Any(list => list.Parent is InvocationExpressionSyntax outer && IsAssertion(model, outer));
            if (!nested)
                yield return signature;
        }
    }

    private static bool IsAssertion(SemanticModel model, InvocationExpressionSyntax call) =>
        AssertionSignature(model, call, "Xunit") is not null || AssertionSignature(model, call, "Darkraise.Testing") is not null;

    private static string? AssertionSignature(SemanticModel model, InvocationExpressionSyntax call, string namespaceName)
    {
        if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol bound)
            return null;
        IMethodSymbol method = (bound.ReducedFrom ?? bound).OriginalDefinition;
        return
            method.ContainingType.Name is "Assert" or "Record"
            && method.ContainingType.ContainingNamespace.ToDisplayString() == namespaceName
            ? CallSiteCensus.Signature(method)
            : null;
    }

    private static Dictionary<string, string> PublicMethods(CSharpCompilation compilation, string namespaceName)
    {
        Dictionary<string, string> methods = new(StringComparer.Ordinal);
        foreach (string typeName in new[] { "Assert", "Record" })
        {
            INamedTypeSymbol type =
                compilation.GetTypeByMetadataName(namespaceName + "." + typeName)
                ?? throw new InvalidOperationException($"{namespaceName}.{typeName} is not referenced");
            foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.MethodKind == MethodKind.Ordinary && method.DeclaredAccessibility == Accessibility.Public)
                    methods.TryAdd(CallSiteCensus.Signature(method), CallSiteCensus.TypeName(method.ReturnType));
            }
        }
        return methods;
    }

    private static string Location(SyntaxNode node)
    {
        FileLinePositionSpan span = node.GetLocation().GetLineSpan();
        return $"{Path.GetFileName(span.Path)}:{span.StartLinePosition.Line + 1}";
    }

    private static List<CensusRow> ReadTable()
    {
        string readme = Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise.Testing", "README.md");
        string[] lines = File.ReadAllLines(readme);
        int heading = Array.IndexOf(lines, "## Assertion census");
        if (heading < 0)
            throw new InvalidOperationException("the README has no census heading");

        List<CensusRow> rows = [];
        foreach (
            string line in lines
                .Skip(heading + 1)
                .SkipWhile(line => !line.StartsWith('|'))
                .TakeWhile(line => line.StartsWith('|'))
        )
        {
            string[] cells = [.. line.Trim('|').Split('|').Select(cell => cell.Trim())];
            if (cells[0] == "Overload" || cells[0].StartsWith("---", StringComparison.Ordinal))
                continue;
            rows.Add(
                new CensusRow(
                    cells[0].Trim('`'),
                    int.Parse(cells[1], CultureInfo.InvariantCulture),
                    int.Parse(cells[2], CultureInfo.InvariantCulture),
                    cells[3]
                )
            );
        }
        return rows;
    }

    private sealed record CensusRow(string Overload, int CoreUses, int SliceUses, string Status);
}
