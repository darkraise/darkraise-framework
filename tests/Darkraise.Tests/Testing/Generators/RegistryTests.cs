using System.Text.RegularExpressions;
using Darkraise.Testing.Generators;
using Darkraise.Testing.Running;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using FrameworkFact = Darkraise.Testing.FactAttribute;
using FrameworkTheory = Darkraise.Testing.TheoryAttribute;
using TestResult = Darkraise.Testing.Running.TestResult;

namespace Darkraise.Tests.Testing.Generators;

public sealed class RegistryTests
{
    [Fact]
    public async Task A_fact_is_one_case()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class C
            {
                [Fact]
                public void M() { }

                [Fact]
                public void F() => Assert.Fail("no");
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M", "N.C.F"], cases.Select(c => c.Id));
        Assert.All(
            cases,
            c =>
            {
                Assert.Equal("N.C", c.Group);
                Assert.Empty(c.Resources);
                Assert.Empty(c.Traits);
            }
        );

        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed], summary.Results.Select(r => r.Outcome));
        Assert.Equal("Assert.Fail() Failure: no", FirstLine(summary.Results[1].Message));
    }

    [Fact]
    public void Classes_are_in_ordinal_order_and_methods_in_source_order()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            (
                "classes.cs",
                """
                namespace N
                {
                    public class b
                    {
                        [Fact] public void Y() { }
                        [Fact] public void X() { }
                    }

                    public class B
                    {
                        [Fact] public void Y() { }
                        [Fact] public void X() { }
                    }
                }

                namespace M
                {
                    public class z
                    {
                        [Fact] public void Y() { }
                        [Fact] public void X() { }
                    }
                }
                """
            ),
            ("p2.cs", "namespace P; public partial class Q { [Fact] public void Late() { } }"),
            ("p1.cs", "namespace P; public partial class Q { [Fact] public void Early() { } }")
        );

        Assert.Equal(
            ["M.z.Y", "M.z.X", "N.B.Y", "N.B.X", "N.b.Y", "N.b.X", "P.Q.Early", "P.Q.Late"],
            Loaded(run).Select(c => c.Id)
        );
    }

    [Fact]
    public async Task Each_case_gets_a_new_instance_and_its_lifetime_in_order()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public sealed class L : IAsyncLifetime
            {
                public L() => Log.Add("ctor");

                public ValueTask InitializeAsync()
                {
                    Log.Add("init");
                    return default;
                }

                [Fact]
                public void First() => Log.Add("First");

                [Fact]
                public void Second()
                {
                    Log.Add("Second");
                    throw new InvalidOperationException("boom");
                }

                public ValueTask DisposeAsync()
                {
                    Log.Add("dispose");
                    return default;
                }
            }

            public sealed class D : IDisposable
            {
                [Fact]
                public void One() => Log.Add("One");

                [Fact]
                public void Two() => Log.Add("Two");

                public void Dispose() => Log.Add("Dispose");
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        TestRunSummary summary = await GeneratorHarness.Execute([.. cases.Where(c => c.Group == "N.L")]);
        Assert.Equal(["ctor", "init", "First", "dispose", "ctor", "init", "Second", "dispose"], run.Log);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Failed], summary.Results.Select(r => r.Outcome));
        Assert.Equal("System.InvalidOperationException: boom", FirstLine(summary.Results[1].Message));

        summary = await GeneratorHarness.Execute([.. cases.Where(c => c.Group == "N.D")]);
        Assert.Equal(["One", "Dispose", "Two", "Dispose"], run.Log.Skip(8));
        Assert.All(summary.Results, r => Assert.Equal(TestOutcome.Passed, r.Outcome));
    }

    [Fact]
    public async Task A_dispose_that_throws_after_a_failed_test_keeps_both_failures()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public sealed class D : IDisposable
            {
                [Fact]
                public void Fails() => throw new InvalidOperationException("the test failed");

                [Fact]
                public void Passes() { }

                public void Dispose() => throw new InvalidOperationException("the dispose failed");
            }
            """
        );

        TestRunSummary summary = await GeneratorHarness.Execute(Loaded(run));

        TestResult fails = summary.Results.Single(r => r.Case.Id == "N.D.Fails");
        Assert.Equal(TestOutcome.Failed, fails.Outcome);
        Assert.Contains("the test failed", fails.Message, StringComparison.Ordinal);
        Assert.Contains("the dispose failed", fails.Message, StringComparison.Ordinal);
        TestResult passes = summary.Results.Single(r => r.Case.Id == "N.D.Passes");
        Assert.Equal(TestOutcome.Failed, passes.Outcome);
        Assert.Contains("the dispose failed", passes.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Static_methods_need_no_instance()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class S
            {
                public S() => Log.Add("ctor");

                [Fact]
                public static void M() { }
            }
            """
        );

        TestRunSummary summary = await GeneratorHarness.Execute(Loaded(run));
        Assert.Equal(TestOutcome.Passed, Assert.Single(summary.Results).Outcome);
        Assert.Empty(run.Log);
    }

    [Fact]
    public async Task The_output_helper_reaches_the_constructor()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public sealed class O(ITestOutputHelper output)
            {
                [Fact]
                public void M() => output.WriteLine("hello");
            }
            """
        );

        TestRunSummary summary = await GeneratorHarness.Execute(Loaded(run));
        TestResult result = Assert.Single(summary.Results);
        Assert.Equal(TestOutcome.Passed, result.Outcome);
        Assert.Equal("hello\n", result.Output);
    }

    [Fact]
    public async Task Task_and_value_task_methods_are_awaited()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class A
            {
                [Fact]
                public async Task T()
                {
                    await Task.Yield();
                    throw new InvalidOperationException("t");
                }

                [Fact]
                public async ValueTask V()
                {
                    await Task.Yield();
                    throw new InvalidOperationException("v");
                }
            }
            """
        );

        TestRunSummary summary = await GeneratorHarness.Execute(Loaded(run));
        Assert.Equal([TestOutcome.Failed, TestOutcome.Failed], summary.Results.Select(r => r.Outcome));
        Assert.Equal(
            ["System.InvalidOperationException: t", "System.InvalidOperationException: v"],
            summary.Results.Select(r => FirstLine(r.Message))
        );
    }

    [Fact]
    public void An_application_gets_a_main_and_a_library_does_not()
    {
        const string fact = "namespace N; public class C { [Fact] public void M() { } }";

        GeneratorRun application = GeneratorHarness.Run(OutputKind.ConsoleApplication, fact);
        Loaded(application);
        IMethodSymbol? entry = application.Compilation.GetEntryPoint(CancellationToken.None);
        Assert.NotNull(entry);
        Assert.Equal(("DarkraiseTestProgram", "Main"), (entry.ContainingType.Name, entry.Name));

        GeneratorRun own = GeneratorHarness.Run(
            OutputKind.ConsoleApplication,
            fact,
            "namespace N; public static class Program { public static int Main() => 0; }"
        );
        Loaded(own);
        Assert.DoesNotContain(own.GeneratedSources, s => DeclaresProgram(s.Text));
        Assert.Equal("Program", own.Compilation.GetEntryPoint(CancellationToken.None)?.ContainingType.Name);

        GeneratorRun library = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, fact);
        Loaded(library);
        Assert.NotEmpty(library.GeneratedSources);
        Assert.DoesNotContain(library.GeneratedSources, s => DeclaresProgram(s.Text));
    }

    [Fact]
    public void The_generated_main_passes_code_4_to_exit()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.ConsoleApplication,
            "namespace N; public class C { [Fact] public void M() { } }"
        );
        Assert.Empty(run.Errors);

        string text = Assert.Single(run.GeneratedSources, s => DeclaresProgram(s.Text)).Text;
        MethodDeclarationSyntax main = CSharpSyntaxTree
            .ParseText(text)
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Main");

        AwaitExpressionSyntax awaited = Assert.Single(main.DescendantNodes().OfType<AwaitExpressionSyntax>());
        Assert.Equal(
            "Darkraise.Testing.Running.TestHost.RunAsync(args, DarkraiseTestRegistry.BuildForRun(args))",
            Plain(awaited.Expression)
        );

        IfStatementSyntax branch = Assert.Single(main.DescendantNodes().OfType<IfStatementSyntax>());
        BinaryExpressionSyntax condition = Assert.IsType<BinaryExpressionSyntax>(branch.Condition);
        Assert.Equal(SyntaxKind.EqualsExpression, condition.Kind());
        Assert.Equal("4", condition.Right.ToString());
        Assert.Contains(
            branch.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>(),
            call => Plain(call) == "System.Environment.Exit(4)"
        );
        Assert.Single(
            main.DescendantNodes().OfType<InvocationExpressionSyntax>(),
            call => Plain(call).EndsWith("Exit(4)", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_platform_project_gets_the_platform_main()
    {
        const string fact = "namespace N; public class C { [Fact] public void M() { } }";
        const string extensions = """
            namespace App
            {
                static class SelfRegisteredExtensions
                {
                    public static void AddSelfRegisteredExtensions(
                        this Microsoft.Testing.Platform.Builder.ITestApplicationBuilder b,
                        string[] a
                    ) { }
                }
            }
            """;

        GeneratorRun registered = GeneratorHarness.Run(OutputKind.ConsoleApplication, platform: true, fact, extensions);
        GeneratorRun bare = GeneratorHarness.Run(OutputKind.ConsoleApplication, platform: true, fact);
        GeneratorRun entryPoint = GeneratorHarness.Run(
            OutputKind.ConsoleApplication,
            platform: true,
            fact,
            "internal static class MicrosoftTestingPlatformEntryPoint { }"
        );

        Assert.Empty(registered.Errors);
        Assert.Equal(
            "global::Darkraise.Testing.Platform.DarkraisePlatform.RunAsync(args, global::DarkraiseTestRegistry.BuildForRun(args), "
                + "global::App.SelfRegisteredExtensions.AddSelfRegisteredExtensions)",
            PlatformMain(registered)
        );
        Assert.Equal("DarkraiseTestProgram", registered.Compilation.GetEntryPoint(CancellationToken.None)?.ContainingType.Name);
        Assert.Empty(bare.Errors);
        Assert.Equal(
            "global::Darkraise.Testing.Platform.DarkraisePlatform.RunAsync(args, global::DarkraiseTestRegistry.BuildForRun(args), null)",
            PlatformMain(bare)
        );
        Diagnostic diagnostic = Assert.Single(entryPoint.GeneratorDiagnostics);
        Assert.Equal("DRTEST014", diagnostic.Id);
        Assert.Equal(
            "Set GenerateTestingPlatformEntryPoint to false: the platform's own entry point leaves no Main for the test registry",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
        );
        Assert.DoesNotContain(entryPoint.GeneratedSources, s => DeclaresProgram(s.Text));
    }

    private static string PlatformMain(GeneratorRun run)
    {
        string text = Assert.Single(run.GeneratedSources, s => DeclaresProgram(s.Text)).Text;
        MethodDeclarationSyntax main = CSharpSyntaxTree
            .ParseText(text)
            .GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Main");
        return Assert.IsType<ArrowExpressionClauseSyntax>(main.ExpressionBody).Expression.ToString();
    }

    [Fact]
    public void An_xunit_compilation_gets_no_output()
    {
        GeneratorRun xunit = GeneratorHarness.RunWith(
            new TestRegistryGenerator(),
            "Xunit",
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class C
            {
                [Fact]
                public void M() { }

                [Theory]
                [InlineData(1)]
                public void T(int value) => Assert.Equal(1, value);
            }
            """
        );
        Assert.Empty(xunit.Errors);
        Assert.Empty(xunit.GeneratedSources);
        Assert.Empty(xunit.GeneratorDiagnostics);

        GeneratorRun plain = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            "namespace N; public class C { public void M() { } }"
        );
        Assert.Empty(plain.Errors);
        Assert.Empty(plain.GeneratedSources);
        Assert.Empty(plain.GeneratorDiagnostics);
    }

    [Fact]
    public async Task Internal_tests_are_cases()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            "namespace N; internal class C { [Fact] internal void M() { } }"
        );

        TestCase testCase = Assert.Single(Loaded(run));
        Assert.Equal("N.C.M", testCase.Id);
        TestRunSummary summary = await GeneratorHarness.Execute([testCase]);
        Assert.Equal(TestOutcome.Passed, Assert.Single(summary.Results).Outcome);
    }

    // Every registration is compiled when a host starts; a delegate cached per fact costs a static field and a
    // class-initialization check each, which a suite of 20,000 facts pays for in its start time under the JIT.
    [Fact]
    public void A_fact_adds_no_cached_delegate_field()
    {
        static int DelegateFields(int facts)
        {
            string methods = string.Concat(Enumerable.Range(0, facts).Select(i => $"[Fact] public void M{i}() {{ }} "));
            GeneratorRun run = GeneratorHarness.Run(
                OutputKind.DynamicallyLinkedLibrary,
                "namespace N; public class C { " + methods + "}"
            );
            Assert.Equal(facts, Loaded(run).Count);
            Type registry = run.Assembly!.GetType("DarkraiseTestRegistry")!;
            return Nested(registry)
                .SelectMany(type =>
                    type.GetFields(
                        System.Reflection.BindingFlags.Static
                            | System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.NonPublic
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                )
                .Count(field => typeof(Delegate).IsAssignableFrom(field.FieldType));
        }

        static IEnumerable<Type> Nested(Type type) =>
            new[] { type }.Concat(
                type.GetNestedTypes(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    .SelectMany(Nested)
            );

        Assert.Equal(DelegateFields(1), DelegateFields(20));
    }

    [Fact]
    public void A_case_carries_its_source()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            (
                "T.cs",
                """
                namespace Ns;

                public class Outer
                {
                    public class Inner
                    {
                        [Theory, MemberData(nameof(Rows))] public System.Threading.Tasks.Task Method(string a, int[] b, System.Collections.Generic.List<int> c) => System.Threading.Tasks.Task.CompletedTask;

                        public static System.Collections.Generic.IEnumerable<object[]> Rows() =>
                            new[] { new object[] { "x", new[] { 1 }, new System.Collections.Generic.List<int> { 2 } } };
                    }
                }
                """
            )
        );

        TestSource source = Assert.Single(Loaded(run)).Source!;
        Assert.NotNull(source);
        Assert.Equal("Ns", source.Namespace);
        Assert.Equal("Outer+Inner", source.TypeName);
        Assert.Equal("Method", source.MethodName);
        Assert.Equal(
            ["System.String", "System.Int32[]", "System.Collections.Generic.List`1[System.Int32]"],
            source.ParameterTypes
        );
        Assert.Equal("System.Threading.Tasks.Task", source.ReturnType);
        Assert.Equal("T.cs", source.FilePath);
        Assert.Equal(7, source.Line);
    }

    [Fact]
    public void A_theory_row_shares_its_method_source()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class C
            {
                [Theory]
                [InlineData(1)]
                [InlineData(2)]
                public void M(int value) { }
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M[0]", "N.C.M[1]"], cases.Select(c => c.Id));
        TestSource first = cases[0].Source!;
        TestSource second = cases[1].Source!;
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.Namespace, second.Namespace);
        Assert.Equal(first.TypeName, second.TypeName);
        Assert.Equal(first.MethodName, second.MethodName);
        Assert.Equal(first.ParameterTypes, second.ParameterTypes);
        Assert.Equal(first.ReturnType, second.ReturnType);
        Assert.Equal(first.FilePath, second.FilePath);
        Assert.Equal(first.Line, second.Line);
        Assert.Equal(["System.Int32"], first.ParameterTypes);
        Assert.Equal("System.Void", first.ReturnType);
    }

    [Fact]
    public void An_inherited_test_names_the_concrete_class()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            (
                "B.cs",
                """
                public abstract class Base
                {
                    [Fact]
                    public void Check() { }
                }
                """
            ),
            ("D.cs", "public class Derived : Base { }")
        );

        TestSource source = Assert.Single(Loaded(run)).Source!;
        Assert.NotNull(source);
        Assert.Equal("", source.Namespace);
        Assert.Equal("Derived", source.TypeName);
        Assert.Equal("Check", source.MethodName);
        Assert.Empty(source.ParameterTypes);
        Assert.Equal("B.cs", source.FilePath);
        Assert.Equal(4, source.Line);
    }

    [Fact]
    public async Task A_derived_attribute_calling_the_caller_info_constructor_builds_a_case()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            using System.Runtime.CompilerServices;

            namespace N;

            public sealed class ProbeFactAttribute : FactAttribute
            {
                public ProbeFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
                    : base(sourceFilePath, sourceLineNumber)
                {
                    Skip = "probe";
                }
            }

            public class C
            {
                [ProbeFact]
                public void M() { }
            }
            """
        );

        TestCase only = Assert.Single(Loaded(run));
        Assert.Equal("probe", only.Skip);
        TestRunSummary summary = await GeneratorHarness.Execute([only]);
        Assert.Equal([TestOutcome.Skipped], summary.Results.Select(r => r.Outcome));
    }

    [Fact]
    public void The_caller_info_constructor_records_file_and_line()
    {
        FrameworkFact fact = new("a.cs", 7);
        Assert.Equal("a.cs", fact.SourceFilePath);
        Assert.Equal(7, fact.SourceLineNumber);

        FrameworkFact unknown = new(null, 0);
        Assert.Null(unknown.SourceFilePath);
        Assert.Null(unknown.SourceLineNumber);

        FrameworkTheory theory = new();
        Assert.Null(theory.Skip);
        Assert.Null(theory.DisplayName);
        Assert.Equal(0, theory.Timeout);
    }

    [Fact]
    public async Task A_member_built_by_a_spread_yields_one_case_per_value()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            namespace N;

            public class C
            {
                public static TheoryData<string> Rows() => [.. new[] { "a", "b" }];

                [Theory]
                [MemberData(nameof(Rows))]
                public void M(string s) => Assert.True(s is "a" or "b", s);
            }
            """
        );

        List<TestCase> cases = Loaded(run);
        Assert.Equal(["N.C.M[0]", "N.C.M[1]"], cases.Select(c => c.Id));
        TestRunSummary summary = await GeneratorHarness.Execute(cases);
        Assert.Equal([TestOutcome.Passed, TestOutcome.Passed], summary.Results.Select(r => r.Outcome));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Generic_and_concrete_classes_with_the_same_name_are_distinct(bool first)
    {
        const string parent = "public abstract class Contract<T> { [Fact] public void Inherited() { } }";
        const string child = "public class Contract : Contract<int> { [Fact] public void Own() { } }";
        GeneratorRun run = GeneratorHarness.Run(OutputKind.DynamicallyLinkedLibrary, first ? parent + child : child + parent);
        Assert.Equal(["Contract.Inherited", "Contract.Own"], Loaded(run).Select(c => c.Id));
    }

    [Fact]
    public async Task Inherited_calls_preserve_the_declaring_type_and_virtual_dispatch()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            public abstract class Base<T>
            {
                [Fact] public void Check() => Log.Add("base");
                [Fact] public static void StaticCheck() => Log.Add(typeof(T).Name);
                [Fact] public virtual void Virtual() => Log.Add("wrong");
            }
            public sealed class Derived : Base<int>
            {
                public new void Check() => Log.Add("wrong");
                public static new void StaticCheck() => Log.Add("wrong");
                public override void Virtual() => Log.Add("override");
            }
            """
        );
        await GeneratorHarness.Execute(Loaded(run));
        Assert.Equal(["base", "Int32", "override"], run.Log);
    }

    [Fact]
    public void Inherited_metadata_respects_attribute_usage_and_nearest_collection()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            using System;
            using System.Collections.Generic;
            [CollectionDefinition("db", DisableParallelization = true)] public class Def { }
            [AttributeUsage(AttributeTargets.Class, Inherited = false)]
            public class LocalAttribute : Attribute, ITraitAttribute
            {
                public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Local", "y")];
            }
            [Collection("db"), Trait("Category", "Database"), Local]
            public abstract class Base { [Fact] public void F() { } }
            public class A : Base { }
            [Collection("other"), Trait("Category", "Other")] public class B : Base { }
            """
        );
        List<TestCase> cases = Loaded(run);
        Assert.Equal(["db", "other"], cases.Select(c => Assert.Single(c.Resources)));
        Assert.Equal([true, false], cases.Select(c => c.RunsAlone));
        Assert.Equal("Database", Assert.Single(cases[0].Traits).Value);
        Assert.Equal(["Database", "Other"], cases[1].Traits.Select(t => t.Value).Order());
    }

    [Fact]
    public async Task Member_rows_capture_slots_without_consuming_lazy_arguments()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            using System.Collections.Generic;
            public class C
            {
                public static IEnumerable<int> Values() { Log.Add("read"); yield return 7; }
                public static IEnumerable<object[]> Rows()
                {
                    object[] row = { 1, Values() };
                    yield return row;
                    row[0] = 2;
                    yield return row;
                }
                [Theory, MemberData(nameof(Rows))]
                public void Check(int number, IEnumerable<int> values)
                {
                    Log.Add(number.ToString());
                    foreach (int i in values) Log.Add(i.ToString());
                }
            }
            """
        );
        List<TestCase> cases = Loaded(run);
        Assert.Empty(run.Log);
        await GeneratorHarness.Execute(cases);
        Assert.Equal(["1", "read", "7", "2", "read", "7"], run.Log);
    }

    [Fact]
    public async Task An_explicitly_skipped_member_theory_never_opens_its_provider()
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.DynamicallyLinkedLibrary,
            """
            public class C
            {
                public static object[][] Rows() { Log.Add("read"); throw new System.Exception(); }
                [Theory(Skip = "offline"), MemberData(nameof(Rows))]
                public void Check(int value) => Log.Add("body");
            }
            """
        );
        TestRunSummary summary = await GeneratorHarness.Execute(Loaded(run));
        Assert.Equal(TestOutcome.Skipped, Assert.Single(summary.Results).Outcome);
        Assert.Empty(run.Log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rebuilding_reports_bypasses_registry_construction(bool platform)
    {
        GeneratorRun run = GeneratorHarness.Run(
            OutputKind.ConsoleApplication,
            platform,
            """
            public class C
            {
                public static object[][] Rows() { Log.Add("read"); return [[1]]; }
                [Theory, MemberData(nameof(Rows))] public void F(int x) { }
            }
            """
        );
        Assert.Empty(run.Errors);
        Assert.Equal(["read"], run.Log); // The harness loads the registry once before invoking Main.
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "darkraise-journal\t1\t0\n");
            var main = run.Assembly!.GetType("DarkraiseTestProgram")!
                .GetMethod("Main", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var result = (Task<int>)main.Invoke(null, [new[] { "--report-from", file }])!;
            Assert.Equal(0, await result);
            Assert.Equal(["read"], run.Log);
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static List<TestCase> Loaded(GeneratorRun run)
    {
        Assert.Empty(run.Errors);
        Assert.Empty(run.GeneratedProblems);
        Assert.NotNull(run.Cases);
        return run.Cases;
    }

    private static bool DeclaresProgram(string text) => Regex.IsMatch(text, @"\bclass\s+DarkraiseTestProgram\b");

    private static string Plain(SyntaxNode node) => node.ToString().Replace("global::", "", StringComparison.Ordinal);

    private static string FirstLine(string? message) => (message ?? "").Split('\n')[0].TrimEnd('\r');
}
