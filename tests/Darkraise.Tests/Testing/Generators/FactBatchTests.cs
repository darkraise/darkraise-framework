using System.Globalization;
using System.Reflection;
using Darkraise.Testing.Running;
using Microsoft.CodeAnalysis;

namespace Darkraise.Tests.Testing.Generators;

public sealed class FactBatchTests
{
    [Fact]
    public async Task A_large_class_registers_and_dispatches_in_batches_without_losing_source_or_identity()
    {
        string methods = string.Join(
            "\n",
            Enumerable
                .Range(0, 135)
                .Select(i => string.Create(CultureInfo.InvariantCulture, $"[Fact] public void M{i}() => Log.Add(\"{i}\");"))
        );
        var run = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, "namespace N;\npublic class C {\n" + methods + "\n}");
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        Assert.Contains(run.GeneratedSources, file => file.Text.Contains(".AddPlainFacts(", StringComparison.Ordinal));
        var all = run.Cases!;
        Assert.Equal(135, all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            string method = "M" + i.ToString(CultureInfo.InvariantCulture);
            Assert.Equal("N.C." + method, all[i].Id);
            Assert.Equal(all[i].Id, all[i].DisplayName);
            Assert.Equal(method, all[i].Source!.MethodName);
            Assert.Equal("Source0.cs", all[i].Source!.FilePath);
            Assert.Equal(3 + i, all[i].Source!.Line);
            Assert.Equal("System.Void", all[i].Source!.ReturnType);
        }
        var selected = Filter(run, "C.M63", "N.C.M100", "M134");
        Assert.Equal(["N.C.M63", "N.C.M100", "N.C.M134"], selected.Select(c => c.Id));
        Assert.Equal(3, (await GeneratorHarness.Execute(selected)).Passed);
        Assert.Equal(["63", "100", "134"], run.Log);
    }

    [Fact]
    public async Task Mixed_methods_keep_their_constructor_lifetime_traits_and_output()
    {
        var run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            [Trait("area", "core")]
            public sealed class Example(ITestOutputHelper output)
            {
                private int calls;
                private void Check(string label) { Assert.Equal(1, ++calls); output.WriteLine(label); }
                [Fact] public void @event() => Check("event");
                [Fact] public static void Static() => Log.Add("static");
                [Fact] public void Three() => Check("third");
                [Fact] public void Four() => Check("fourth");
                [Fact, Resource("db")] public void Special() => Check("db");
                [Fact(Skip = "disabled")] public void Disabled() => Assert.Fail("skipped");
                [Fact] public async Task Later() { await Task.Yield(); Check("later"); }
            }
            """
        );
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        var cases = run.Cases!;
        Assert.All(cases, c => Assert.Equal("core", Assert.Single(c.Traits).Value));
        Assert.Equal("db", Assert.Single(cases[4].Resources));
        Assert.Empty(cases[3].Resources);
        var result = await GeneratorHarness.Execute(cases);
        Assert.Equal(6, result.Passed);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(["event\n", "", "third\n", "fourth\n", "db\n", "", "later\n"], result.Results.Select(r => r.Output));
        Assert.Equal(["static"], run.Log);
    }

    [Fact]
    public void Qualified_filters_across_registry_blocks_preserve_partial_matches_and_global_order()
    {
        string classes = string.Join(
            "\n",
            Enumerable
                .Range(0, 80)
                .Select(i =>
                    string.Create(CultureInfo.InvariantCulture, $"public class C{i:D2} {{ [Fact] public void Work() {{ }} }}")
                )
        );
        var run = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, "namespace Suite.Parts;\n" + classes);
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        Assert.Contains(run.GeneratedSources, file => file.Text.Contains(".MatchesGroup(", StringComparison.Ordinal));
        Assert.Equal(
            ["Suite.Parts.C01.Work", "Suite.Parts.C64.Work", "Suite.Parts.C79.Work"],
            Filter(run, "C79.W", "Parts.C01", "64.Work").Select(c => c.Id)
        );
        Assert.Equal(80, Filter(run, "ite.Parts").Count);
        Assert.Equal(80, Filter(run, ".Work").Count);
        Assert.Equal(80, Filter(run, "Work").Count);
    }

    private static List<TestCase> Filter(GeneratorRun run, params string[] names)
    {
        var build = run.Assembly!.GetType("DarkraiseTestRegistry")!
            .GetMethod("BuildForRun", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (List<TestCase>)build.Invoke(null, [names.SelectMany(name => new[] { "--filter", name }).ToArray()])!;
    }
}
