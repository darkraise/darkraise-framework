using Darkraise.Testing.CodeFixes;
using Darkraise.Testing.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Darkraise.Tests.Testing.CodeFixes;

public sealed class AwaitAssertionFixTests
{
    [Theory]
    [InlineData("[Fact] public void Check() { /* kept */ Assert.ThrowsAsync<Exception>(() => Task.CompletedTask); }")]
    [InlineData("[Fact] public void Check() => Assert.ThrowsAnyAsync<Exception>(() => Task.CompletedTask);")]
    [InlineData("[Fact] public async Task Check() { _ = Record.ExceptionAsync(() => Task.CompletedTask); }")]
    [InlineData("[Fact] public void Check() { Assert.ThrowsAsync<Exception>(() => Task.CompletedTask).ConfigureAwait(false); }")]
    public async Task Fix_awaits_the_task_and_the_result_compiles(string method)
    {
        using AdhocWorkspace workspace = new();
        Document document = Snippet(workspace, method);
        CodeAction action = Assert.Single(await Fixes(document));
        var changes = Assert.Single((await action.GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>());
        Document updated = changes.ChangedSolution.GetDocument(document.Id)!;
        string source = (await updated.GetTextAsync()).ToString();
        Assert.Contains("await ", source, StringComparison.Ordinal);
        Assert.Contains("async ", source, StringComparison.Ordinal);
        if (method.Contains("kept", StringComparison.Ordinal))
            Assert.Contains("/* kept */", source, StringComparison.Ordinal);
        if (method.Contains("ConfigureAwait", StringComparison.Ordinal))
            Assert.Contains(".ConfigureAwait(false)", source, StringComparison.Ordinal);
        var compilation = await updated.Project.GetCompilationAsync();
        Assert.Empty(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(await Diagnostics(compilation));
    }

    [Fact]
    public async Task No_signature_changes_for_a_synchronous_helper()
    {
        using AdhocWorkspace workspace = new();
        Document document = Snippet(workspace, "public void Helper() => Record.ExceptionAsync(() => Task.CompletedTask);");
        Assert.Empty(await Fixes(document));
    }

    private static Document Snippet(Workspace workspace, string method)
    {
        string[] paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var project = workspace
            .CurrentSolution.AddProject("Probe", "Probe", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReferences(paths.Select(path => MetadataReference.CreateFromFile(path)));
        return project.AddDocument(
            "Test.cs",
            SourceText.From("using System; using System.Threading.Tasks; using Darkraise.Testing; class Tests { " + method + " }")
        );
    }

    private static async Task<List<CodeAction>> Fixes(Document document)
    {
        var diagnostic = Assert.Single(await Diagnostics((await document.Project.GetCompilationAsync())!));
        Assert.Equal("DRTEST015", diagnostic.Id);
        List<CodeAction> actions = [];
        var context = new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken.None);
        await new AwaitAssertionFix().RegisterCodeFixesAsync(context);
        return actions;
    }

    private static async Task<IEnumerable<Diagnostic>> Diagnostics(Compilation compilation) =>
        await compilation.WithAnalyzers([new AsyncAssertionAnalyzer()]).GetAnalyzerDiagnosticsAsync();
}
