using Darkraise.Testing.Running;
using Microsoft.CodeAnalysis;
using TestResult = Darkraise.Testing.Running.TestResult;

namespace Darkraise.Tests.Testing.Generators;

public sealed class MappingTests
{
    [Fact]
    public async Task Inline_data_is_one_case_per_row()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public class C
            {
                [Theory]
                [InlineData(1, "a")]
                [InlineData(2, null)]
                public void M(long x, string? s) => Log.Add($"{x.GetType().Name} {x} {s ?? "null"}");
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M[0]", "N.C.M[1]"], cases.Select(c => c.Id));
        Assert.Equal(["N.C.M(1, \"a\")", "N.C.M(2, null)"], cases.Select(c => c.DisplayName));

        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.All(summary.Results, r => Assert.Equal(TestOutcome.Passed, r.Outcome));
        Assert.Equal(["Int64 1 a", "Int64 2 null"], run.Log);
    }

    [Fact]
    public async Task A_record_class_holds_tests()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public record R
            {
                [Fact]
                public void M() => Log.Add("record " + (this with { }).GetType().Name);
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.R.M"], cases.Select(c => c.Id));

        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.Equal(TestOutcome.Passed, Assert.Single(summary.Results).Outcome);
        Assert.Equal(["record R"], run.Log);
    }

    [Theory]
    [InlineData("[]", "No data found for N.C.M")]
    [InlineData(
        "[new object[] { 1, 2 }]",
        "MemberData member N.C.Rows threw System.InvalidOperationException: a row holds 2 values for 1 parameters"
    )]
    public async Task A_member_with_no_row_or_a_row_of_another_length_fails_the_method(string rows, string failure)
    {
        GeneratorRun run = Library(
            $$"""
            using System.Collections.Generic;

            namespace N;

            public class C
            {
                public static IEnumerable<object[]> Rows => {{rows}};

                [Theory]
                [MemberData(nameof(Rows))]
                public void M(int x) => Log.Add("ran");
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M"], cases.Select(c => c.Id));

        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        TestResult result = Assert.Single(summary.Results);
        Assert.Equal(TestOutcome.Failed, result.Outcome);
        Assert.StartsWith(failure, result.Message, StringComparison.Ordinal);
        Assert.Empty(run.Log);
    }

    [Fact]
    public async Task Inline_data_converts_at_compile_time()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public enum Color { Red, Green }

            public class C
            {
                [Theory, InlineData(1)]
                public void ToDouble(double x) => Assert.Equal(1.0, x);

                [Theory, InlineData(2)]
                public void ToDecimal(decimal x) => Assert.Equal(2m, x);

                [Theory, InlineData(3), InlineData(null)]
                public void ToNullable(int? x) => Assert.True(x is null or 3);

                [Theory, InlineData(Color.Green)]
                public void ToEnum(Color x) => Assert.Equal(Color.Green, x);

                [Theory, InlineData('c')]
                public void ToChar(char x) => Assert.Equal('c', x);

                [Theory, InlineData(typeof(string))]
                public void ToType(Type x) => Assert.Equal(typeof(string), x);

                [Theory, InlineData(5)]
                public void ToObject(object x) => Assert.Equal(5, x);

                [Theory, InlineData(new int[] { 1, 2 })]
                public void ToArray(int[] x) => Assert.Equal(new[] { 1, 2 }, x);
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(9, cases.Count);
        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.All(summary.Results, r => Assert.True(r.Outcome == TestOutcome.Passed, r.Case.Id + ": " + r.Message));
    }

    [Fact]
    public async Task Member_data_rows_are_read_when_the_registry_is_built()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public class C
            {
                public static TheoryData<int, string> Method() => new() { { 1, "one" }, { 2, "two" } };

                public static IEnumerable<object?[]> Property
                {
                    get
                    {
                        Log.Add("Property read");
                        return [[3, "three"]];
                    }
                }

                [Theory]
                [MemberData(nameof(Method))]
                [MemberData(nameof(Property))]
                public void Both(int n, string s) => Log.Add($"Both {n} {s}");

                [Theory]
                [MemberData(nameof(Other.Field), MemberType = typeof(Other))]
                public void Elsewhere(int n, string s) => Log.Add($"Elsewhere {n} {s}");

                [Theory]
                [InlineData(9, "nine")]
                [MemberData(nameof(Method))]
                public void Mixed(int n, string s) => Log.Add($"Mixed {n} {s}");
            }

            public static class Other
            {
                public static readonly TheoryData<int, string> Field = new() { { 4, "four" } };
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["Property read"], run.Log);
        Assert.Equal(
            ["N.C.Both[0]", "N.C.Both[1]", "N.C.Both[2]", "N.C.Elsewhere[0]", "N.C.Mixed[0]", "N.C.Mixed[1]", "N.C.Mixed[2]"],
            cases.Select(c => c.Id)
        );

        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.All(summary.Results, r => Assert.Equal(TestOutcome.Passed, r.Outcome));
        Assert.Equal(
            ["Both 1 one", "Both 2 two", "Both 3 three", "Elsewhere 4 four", "Mixed 9 nine", "Mixed 1 one", "Mixed 2 two"],
            run.Log.Skip(1)
        );
    }

    [Fact]
    public async Task A_member_that_throws_is_one_failed_case()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public class C
            {
                public static IEnumerable<object?[]> Rows => throw new InvalidOperationException("boom");

                [Theory]
                [MemberData(nameof(Rows))]
                public void M(int x) { }
            }

            public class D
            {
                [Fact]
                public void F() { }
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M", "N.D.F"], cases.Select(c => c.Id));
        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.Equal([TestOutcome.Failed, TestOutcome.Passed], summary.Results.Select(r => r.Outcome));
        Assert.StartsWith(
            "MemberData member N.C.Rows threw System.InvalidOperationException: boom",
            summary.Results[0].Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Traits_come_from_the_method_and_the_class()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
            public sealed class CorpusAttribute : Attribute, ITraitAttribute
            {
                public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Category", "Corpus")];
            }

            [Trait("a", "1")]
            [Corpus]
            public class C
            {
                [Fact]
                [Trait("b", "2")]
                public void M() { }
            }
            """
        );

        TestCase testCase = Assert.Single(Loaded(run));
        KeyValuePair<string, string>[] expected = [new("a", "1"), new("Category", "Corpus"), new("b", "2")];
        Assert.Equal(expected, testCase.Traits);
    }

    [Fact]
    public void A_fact_subclass_is_asked_at_registry_build()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public static class Flags
            {
                public static string Reason = "from the field";
            }

            public sealed class SkipIfAttribute : FactAttribute
            {
                public SkipIfAttribute(string prefix) => Skip = prefix + Flags.Reason;
            }

            public class C
            {
                [SkipIf("skipped: ")]
                public void A() { }

                [Fact(Skip = "s", DisplayName = "shown", Timeout = 30000)]
                public void B() { }

                [Fact]
                public void Plain() { }
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.A", "N.C.B", "N.C.Plain"], cases.Select(c => c.Id));
        Assert.Equal("skipped: from the field", cases[0].Skip);
        Assert.Equal(("s", "shown", TimeSpan.FromSeconds(30)), (cases[1].Skip, cases[1].DisplayName, cases[1].Timeout));
        Assert.Equal((null, "N.C.Plain", null), (cases[2].Skip, cases[2].DisplayName, cases[2].Timeout));
    }

    [Fact]
    public void A_collection_is_a_resource()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            [Collection("X")]
            public class A
            {
                [Fact]
                public void M() { }
            }

            [Collection("X")]
            public class B
            {
                [Fact]
                public void M() { }
            }

            public class C
            {
                [Fact]
                public void M() { }
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.A", "N.B", "N.C"], cases.Select(c => c.Group));
        Assert.Equal(["X"], cases[0].Resources);
        Assert.Equal(["X"], cases[1].Resources);
        Assert.Empty(cases[2].Resources);
        Assert.All(cases, c => Assert.False(c.RunsAlone));
    }

    [Fact]
    public void A_non_parallel_collection_definition_runs_its_cases_alone()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            [Collection("X")]
            public class A
            {
                [Fact]
                public void M() { }

                [Fact]
                public void N() { }
            }

            [Collection("Y")]
            public class B
            {
                [Fact]
                public void M() { }
            }
            """,
            """
            namespace Definitions;

            [CollectionDefinition("X", DisableParallelization = true)]
            public class XDefinition;

            [CollectionDefinition("Y")]
            public class YDefinition;
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal([true, true, false], cases.Select(c => c.RunsAlone));
    }

    [Fact]
    public async Task An_inherited_test_runs_once_per_concrete_class()
    {
        GeneratorRun run = Library(
            """
            namespace N;

            public abstract class Base
            {
                [Fact]
                public void Inherited() => Log.Add(GetType().Name);

                [Theory]
                [InlineData(1)]
                [InlineData(2)]
                public void Row(int x) => Log.Add(GetType().Name);
            }

            public class Derived1 : Base
            {
                [Fact]
                public void Own() => Log.Add(GetType().Name);
            }

            public class Derived2 : Base
            {
                [Fact]
                public void Own() => Log.Add(GetType().Name);
            }

            public abstract class GenericBase<T>
            {
                [Fact]
                public void Generic() => Log.Add(GetType().Name);
            }

            public class Closed : GenericBase<int>;
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(
            [
                "N.Closed.Generic",
                "N.Derived1.Inherited",
                "N.Derived1.Row[0]",
                "N.Derived1.Row[1]",
                "N.Derived1.Own",
                "N.Derived2.Inherited",
                "N.Derived2.Row[0]",
                "N.Derived2.Row[1]",
                "N.Derived2.Own",
            ],
            cases.Select(c => c.Id)
        );
        Assert.DoesNotContain(cases, c => c.Id.StartsWith("N.Base.", StringComparison.Ordinal));
        Assert.DoesNotContain(cases, c => c.Id.StartsWith("N.GenericBase", StringComparison.Ordinal));

        foreach (TestCase testCase in cases)
        {
            string concrete = testCase.Id.Split('.')[1];
            Assert.Equal("N." + concrete, testCase.Group);
            TestRunSummary summary = await GeneratorHarness.Execute([testCase]);
            Assert.Equal(TestOutcome.Passed, Assert.Single(summary.Results).Outcome);
            Assert.Equal(concrete, run.Log[^1]);
        }
    }

    private static GeneratorRun Library(params string[] sources) =>
        GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, sources);

    private static List<TestCase> Loaded(GeneratorRun run)
    {
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        Assert.NotNull(run.Cases);
        return run.Cases;
    }
}
