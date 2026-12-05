using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Darkraise.Tests.Testing.Generators;

public sealed class IncrementalTests
{
    private const string A = "namespace N; public class A { [Fact] public void M() { } }";
    private const string B = "namespace N; public class B { [Fact] public void M() { } }";
    private const string InX = "namespace N; [Collection(\"X\")] public class B { [Fact] public void M() { } }";
    private const string Base = "namespace N; public abstract class Base { [Fact] public void Bad<T>() { } }";
    private const string TwoDerived = "namespace N; public class D1 : Base { } public class D2 : Base { }";

    private const string HintA = "DarkraiseTests._N_0_A.g.cs";
    private const string HintB = "DarkraiseTests._N_0_B.g.cs";
    private const string HintRegistry = "DarkraiseTestRegistry.g.cs";

    [Fact]
    public void An_edit_to_one_class_regenerates_that_class_alone()
    {
        IReadOnlyList<GeneratorRunResult> runs = GeneratorHarness.RunIncrementally(
            [("a.cs", A), ("b.cs", B)],
            ("a.cs", "namespace N; public class A { [Fact] public void M() { } [Fact] public void Added() { } }")
        );

        // An output the driver did not run again keeps the text it produced before.
        Dictionary<string, SourceText> before = Sources(runs[0]);
        Dictionary<string, SourceText> after = Sources(runs[1]);
        Assert.Equal([HintRegistry, HintA, HintB], before.Keys.Order(StringComparer.Ordinal));
        Assert.Same(before[HintB], after[HintB]);
        Assert.Same(before[HintRegistry], after[HintRegistry]);
        Assert.NotSame(before[HintA], after[HintA]);
        Assert.Contains("\"N.A.Added\"", after[HintA].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_base_class_problem_is_reported_once_for_all_the_classes_that_inherit_it()
    {
        GeneratorRunResult run = GeneratorHarness.RunIncrementally([("base.cs", Base), ("derived.cs", TwoDerived)])[0];

        Diagnostic diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("DRTEST001", diagnostic.Id);
        Assert.Equal("base.cs", diagnostic.Location.GetLineSpan().Path);
    }

    public static TheoryData<string, (string Path, string? Text)[]> Edits() =>
        new()
        {
            { "a class is added before another", [("a2.cs", "namespace N; public class A2 { [Fact] public void M() { } }")] },
            { "a class is removed", [("a.cs", null)] },
            { "every test is removed", [("a.cs", "namespace N; public class A { }"), ("b.cs", null)] },
            { "a test comes back", [("a.cs", "namespace N; public class A { }"), ("b.cs", null), ("a.cs", A)] },
            {
                "a method becomes one the registry cannot run",
                [("a.cs", "namespace N; public class A { [Fact] public void M<T>() { } }")]
            },
            { "a problem is fixed", [("a.cs", "namespace N; public class A { [Fact] public void M<T>() { } }"), ("a.cs", A)] },
            {
                "a class joins a collection that runs alone",
                [("b.cs", InX), ("x.cs", "[CollectionDefinition(\"X\", DisableParallelization = true)] public class X { }")]
            },
            {
                "a collection stops running alone",
                [
                    ("b.cs", InX),
                    ("x.cs", "[CollectionDefinition(\"X\", DisableParallelization = true)] public class X { }"),
                    ("x.cs", "[CollectionDefinition(\"X\")] public class X { }"),
                ]
            },
            {
                "a base class gains a problem two classes inherit",
                [("base.cs", "namespace N; public abstract class Base { }"), ("derived.cs", TwoDerived), ("base.cs", Base)]
            },
            {
                "a partial class gains a second file",
                [
                    ("a2.cs", "namespace N; public partial class A { [Fact] public void Late() { } }"),
                    ("a.cs", "namespace N; public partial class A { [Fact] public void M() { } }"),
                ]
            },
        };

    [Theory]
    [MemberData(nameof(Edits))]
    public void A_run_after_edits_gives_what_a_first_run_over_the_edited_files_gives(
        string name,
        (string Path, string? Text)[] edits
    )
    {
        (string Path, string Text)[] files = [("a.cs", A), ("b.cs", B)];
        Dictionary<string, string> edited = files.ToDictionary(file => file.Path, file => file.Text);
        foreach ((string path, string? text) in edits)
        {
            if (text is null)
                edited.Remove(path);
            else
                edited[path] = text;
        }

        GeneratorRunResult incremental = GeneratorHarness.RunIncrementally(files, edits)[^1];
        GeneratorRunResult first = GeneratorHarness.RunIncrementally([.. edited.Select(file => (file.Key, file.Value))])[0];

        Assert.Equal((name, Texts(first)), (name, Texts(incremental)));
        Assert.Equal((name, Problems(first)), (name, Problems(incremental)));
    }

    private static Dictionary<string, SourceText> Sources(GeneratorRunResult run) =>
        run.GeneratedSources.ToDictionary(source => source.HintName, source => source.SourceText);

    private static string Texts(GeneratorRunResult run) =>
        string.Join(
            "\n",
            run.GeneratedSources.OrderBy(source => source.HintName, StringComparer.Ordinal)
                .Select(source => "// " + source.HintName + "\n" + source.SourceText)
        );

    private static string Problems(GeneratorRunResult run) =>
        string.Join("\n", run.Diagnostics.Select(diagnostic => diagnostic.ToString()).Order(StringComparer.Ordinal));
}
