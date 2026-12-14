using Darkraise.Testing.Generators;
using Darkraise.Tests.Testing.Census;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Darkraise.Tests.Testing.Generators;

public sealed class AsyncAssertionTests
{
    [Fact]
    public async Task Discarded_results_in_void_bodies_and_explicit_discards_are_errors()
    {
        Diagnostic[] errors = await Analyze(
            """
            static void Check()
            {
                Assert.ThrowsAsync<Exception>(() => Task.CompletedTask);
                _ = Assert.ThrowsAnyAsync<Exception>(() => Task.CompletedTask);
                Record.ExceptionAsync(() => Task.CompletedTask).ConfigureAwait(false);
                Assert.AllAsync(new[] { 1 }, _ => Task.CompletedTask);
                Assert.MultipleAsync(() => Task.CompletedTask);
                Assert.CollectionAsync(new[] { 1 }, _ => Task.CompletedTask);
                _ = Record.ExceptionAsync(() => Task.CompletedTask).AsTask();
            }

            static void ExpressionBody() => Assert.ThrowsAsync<Exception>(() => Task.CompletedTask);
            """
        );

        Assert.Equal(8, errors.Length);
        Assert.All(errors, d => Assert.Equal("DRTEST015", d.Id));
    }

    [Fact]
    public async Task Async_void_inspectors_are_rejected_including_expanded_params()
    {
        Diagnostic[] errors = await Analyze(
            """
            static void Check()
            {
                Assert.All(new[] { 1 }, async n => await Task.Yield());
                Assert.Collection(new[] { 1, 2 }, n => { }, async n => await Task.Yield());
                Assert.Multiple(async () => await Task.Yield());
                Assert.Multiple([async () => await Task.Yield()]);
                PropertyCheck.Check(r => r.Next(), async n => await Task.Yield());
                Assert.Throws<Exception>(async () => await Task.Yield());
                Record.Exception(async () => await Task.Yield());
            }
            """
        );

        Assert.Equal(7, errors.Length);
        Assert.All(errors, d => Assert.Equal("DRTEST016", d.Id));
    }

    [Fact]
    public async Task Awaiting_returning_and_passing_tasks_to_combinators_are_allowed()
    {
        Assert.Empty(
            await Analyze(
                """
                static Task Returns() => Assert.ThrowsAsync<Exception>(() => Task.CompletedTask);
                static async Task Check()
                {
                    var first = Assert.ThrowsAnyAsync<Exception>(() => Task.CompletedTask);
                    await Task.WhenAll(first, Assert.ThrowsAsync<Exception>(() => Task.CompletedTask));
                    _ = await Record.ExceptionAsync(() => Task.CompletedTask).ConfigureAwait(false);
                    await Assert.AllAsync(new[] { 1 }, async n => await Task.Yield());
                    Assert.Multiple(() => Assert.True(true));
                    Assert.NotEqual<Action>(async () => await Task.Yield(), () => { });
                    Assert.All(new Action[] { async () => await Task.Yield() }, a => Assert.NotNull(a));
                    Other.ThrowsAsync();
                    Other.All(async () => await Task.Yield());
                }

                static class Other
                {
                    public static Task ThrowsAsync() => Task.CompletedTask;
                    public static void All(Action inspect) { }
                }
                """
            )
        );
    }

    private static async Task<Diagnostic[]> Analyze(string methods)
    {
        var compilation = CallSiteCensus.Compile(
            "AsyncSnippet",
            [("Snippet.cs", "class Example { " + methods + " }")],
            ["Darkraise.Testing"]
        );
        DiagnosticAnalyzer analyzer = new AsyncAssertionAnalyzer();
        var diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        return [.. diagnostics];
    }
}
