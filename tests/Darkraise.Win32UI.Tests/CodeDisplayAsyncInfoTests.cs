namespace Darkraise.Win32UI.Tests;

using System;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UI.Controls.Navigation;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class CodeDisplayAsyncInfoTests
{
    public CodeDisplayAsyncInfoTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class LambdaHover(Func<HoverContext, Task<HoverInfo?>> answer) : IAsyncHoverProvider
    {
        public Task<HoverInfo?> GetHoverAsync(HoverContext context, CancellationToken token) => answer(context);
    }

    private sealed class LambdaSignature(Func<SignatureHelpContext, Task<SignatureHelp?>> answer) : IAsyncSignatureHelpProvider
    {
        public Task<SignatureHelp?> GetSignatureHelpAsync(SignatureHelpContext context, CancellationToken token) =>
            answer(context);
    }

    private sealed class LambdaDefinition(Func<DefinitionContext, Task<DefinitionResult?>> answer) : IAsyncDefinitionProvider
    {
        public Task<DefinitionResult?> GetDefinitionAsync(DefinitionContext context, CancellationToken token) => answer(context);
    }

    private sealed class NullDefinition : IDefinitionProvider
    {
        public DefinitionResult? GetDefinition(DefinitionContext context) => null;
    }

    private static DefinitionResult DefinitionResultForTest(string document, int line, int column) =>
        DefinitionResult.InDocument(document, line, column);

    [Fact]
    public void Hover_ShownOnlyForSameWordAndVersion()
    {
        var fresh = new TaskCompletionSource<HoverInfo?>();
        var shown = new CodeDisplay { Code = "vars.FileName = 1;" };
        shown.AddAsyncHoverProvider(new LambdaHover(_ => fresh.Task));
        shown.HoverAtForTest(line: 0, column: 7);
        fresh.SetResult(new HoverInfo { Content = "string?" });
        shown.PumpForTest();
        Assert.Equal("string?", shown.VisibleHoverForTest?.Content);

        var tcs = new TaskCompletionSource<HoverInfo?>();
        var d = new CodeDisplay { Code = "vars.FileName = 1;", ReadOnly = false };
        d.AddAsyncHoverProvider(new LambdaHover(_ => tcs.Task));
        d.HoverAtForTest(line: 0, column: 7);
        d.TypeAtForTest(0, 0, 'x');
        tcs.SetResult(new HoverInfo { Content = "string?" });
        d.PumpForTest();
        Assert.Null(d.VisibleHoverForTest);
    }

    [Fact]
    public void Hover_PointerOverAWord_AsksAnAsyncOnlyProvider()
    {
        var d = new CodeDisplay
        {
            Code = "vars.FileName = 1;",
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        d.AddAsyncHoverProvider(new LambdaHover(_ => Task.FromResult<HoverInfo?>(new HoverInfo { Content = "string?" })));
        var (x, y) = d.PointAtForTest(line: 0, col: 7);
        d.OnMouseMove(x, y);
        d.DebugHoverTick();
        d.PumpForTest();
        Assert.Equal("string?", d.VisibleHoverForTest?.Content);
    }

    [Fact]
    public void Hover_SyncAnswerWins_AsyncNotAsked()
    {
        int asked = 0;
        var d = new CodeDisplay { Code = "vars.FileName = 1;" };
        d.AddHoverProvider(new FixedHover("sync"));
        d.AddAsyncHoverProvider(
            new LambdaHover(_ =>
            {
                asked++;
                return Task.FromResult<HoverInfo?>(new HoverInfo { Content = "async" });
            })
        );
        d.HoverAtForTest(line: 0, column: 7);
        d.PumpForTest();
        Assert.Equal("sync", d.VisibleHoverForTest?.Content);
        Assert.Equal(0, asked);
    }

    private sealed class FixedHover(string content) : IHoverProvider
    {
        public HoverInfo? GetHover(HoverContext context) => new() { Content = content };
    }

    [Fact]
    public void Signature_ShownWhileCaretInSameArgumentList()
    {
        var tcs = new TaskCompletionSource<SignatureHelp?>();
        var d = new CodeDisplay { Code = "Naming.InvoiceFile(a, " };
        d.SetCaretForTest(0, 22);
        d.AddAsyncSignatureHelpProvider(new LambdaSignature(_ => tcs.Task));
        d.ShowSignatureHelp();
        tcs.SetResult(new SignatureHelp { Label = "string InvoiceFile(string? n, DateTime d)" });
        d.PumpForTest();
        Assert.NotNull(d.VisibleSignatureForTest);
        Assert.Equal(1, d.DebugSignatureActiveParam);
    }

    [Fact]
    public void Signature_CaretLeftArgumentList_NotShown()
    {
        var tcs = new TaskCompletionSource<SignatureHelp?>();
        var d = new CodeDisplay { Code = "Naming.InvoiceFile(a, b); x" };
        d.SetCaretForTest(0, 22);
        d.AddAsyncSignatureHelpProvider(new LambdaSignature(_ => tcs.Task));
        d.ShowSignatureHelp();
        d.SetCaretForTest(0, 27);
        tcs.SetResult(new SignatureHelp { Label = "string InvoiceFile(string? n, DateTime d)" });
        d.PumpForTest();
        Assert.Null(d.VisibleSignatureForTest);
    }

    [Fact]
    public void Definition_DocumentEditedBeforeAsyncAnswer_KeepsMissed()
    {
        var d = new CodeDisplay { Code = "Naming.InvoiceFile()", ReadOnly = false };
        DefinitionResult? got = null;
        string? missed = null;
        d.DefinitionRequested += r => got = r;
        d.DefinitionMissed += m => missed = m;
        var tcs = new TaskCompletionSource<DefinitionResult?>();
        d.AddAsyncDefinitionProvider(new LambdaDefinition(_ => tcs.Task));
        d.SetCaretForTest(0, 9);
        d.GoToDefinition();
        d.TypeAtForTest(0, 0, 'x');
        tcs.SetResult(DefinitionResultForTest("Code/Naming.cs", 1, 1));
        d.PumpForTest();
        Assert.Null(got);
        Assert.Equal("No definition found", missed);
    }

    [Fact]
    public void Definition_SyncFirstThenAsync_UnchangedDocumentOnly()
    {
        var d = new CodeDisplay { Code = "Naming.InvoiceFile()" };
        DefinitionResult? got = null;
        string? missed = null;
        d.DefinitionRequested += r => got = r;
        d.DefinitionMissed += m => missed = m;
        var tcs = new TaskCompletionSource<DefinitionResult?>();
        d.AddDefinitionProvider(new NullDefinition());
        d.AddAsyncDefinitionProvider(new LambdaDefinition(_ => tcs.Task));
        d.SetCaretForTest(0, 9);
        d.GoToDefinition();
        Assert.Null(missed);
        tcs.SetResult(DefinitionResultForTest("Code/Naming.cs", 1, 1));
        d.PumpForTest();
        Assert.NotNull(got);
        Assert.Equal("Code/Naming.cs", got!.Document);
        Assert.Null(missed);
    }

    [Fact]
    public void Definition_AsyncAnswersNull_RaisesMissed()
    {
        var d = new CodeDisplay { Code = "Naming.InvoiceFile()" };
        string? missed = null;
        d.DefinitionMissed += m => missed = m;
        var tcs = new TaskCompletionSource<DefinitionResult?>();
        d.AddAsyncDefinitionProvider(new LambdaDefinition(_ => tcs.Task));
        d.SetCaretForTest(0, 9);
        d.GoToDefinition();
        tcs.SetResult(null);
        d.PumpForTest();
        Assert.Equal("No definition found", missed);
    }

    [Fact]
    public void AsyncProviderCount_CountsAllFourKinds()
    {
        var d = new CodeDisplay();
        d.AddAsyncCompletionProvider(new NeverCompletion());
        d.AddAsyncHoverProvider(new LambdaHover(_ => new TaskCompletionSource<HoverInfo?>().Task));
        d.AddAsyncSignatureHelpProvider(new LambdaSignature(_ => new TaskCompletionSource<SignatureHelp?>().Task));
        d.AddAsyncDefinitionProvider(new LambdaDefinition(_ => new TaskCompletionSource<DefinitionResult?>().Task));
        Assert.Equal(4, d.AsyncProviderCountForTest);
    }

    private sealed class NeverCompletion : IAsyncCompletionProvider
    {
        public Task<AsyncCompletionResult> GetCompletionsAsync(CompletionContext context, CancellationToken token) =>
            new TaskCompletionSource<AsyncCompletionResult>().Task;
    }

    // Ruling 40: a keyboard route to what the pointer would show at the caret, the diagnostic first.
    [Fact]
    public void CtrlK_CtrlI_OpensTheDiagnosticAtTheCaret_ElseTheSymbol()
    {
        var d = new CodeDisplay
        {
            Code = "return Port.Nxt;",
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        d.AddAsyncHoverProvider(new LambdaHover(_ => Task.FromResult<HoverInfo?>(new HoverInfo { Content = "class Port" })));
        d.SetDiagnostics([
            new Diagnostic
            {
                Line = 0,
                StartColumn = 12,
                EndColumn = 15,
                Severity = DiagnosticSeverity.Error,
                Code = "CS0117",
                Message = "'Port' does not contain a definition for 'Nxt'",
            },
        ]);

        d.SetCaretForTest(0, 13);
        d.HandleKey(0x4B, ctrl: true, shift: false);
        d.HandleKey(0x49, ctrl: true, shift: false);
        d.PumpForTest();
        Assert.Contains("Nxt", d.VisibleHoverForTest?.Content);

        d.SetCaretForTest(0, 8);
        d.HandleKey(0x4B, ctrl: true, shift: false);
        d.HandleKey(0x49, ctrl: true, shift: false);
        d.PumpForTest();
        Assert.Equal("class Port", d.VisibleHoverForTest?.Content);
    }

    // Row 38: Ctrl+Z closing the completion list must not bring the hover back under a pointer that has not moved.
    [Fact]
    public void AListClosedByUndo_DoesNotReopenTheHover_UntilThePointerMoves()
    {
        var d = new CodeDisplay
        {
            Code = "vars.FileName = 1;\n",
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        d.AddAsyncHoverProvider(new LambdaHover(_ => Task.FromResult<HoverInfo?>(new HoverInfo { Content = "string?" })));
        var (x, y) = d.PointAtForTest(line: 0, col: 7);
        d.OnMouseMove(x, y);
        d.SetCaretForTest(1, 0);
        d.TypeForTest('v');
        d.TriggerCompletion();
        Assert.True(d.IsCompletionActive);

        d.Undo();
        d.DebugHoverTick();
        d.PumpForTest();
        Assert.Null(d.VisibleHoverForTest);

        d.OnMouseMove(x + 1, y);
        d.DebugHoverTick();
        d.PumpForTest();
        Assert.Equal("string?", d.VisibleHoverForTest?.Content);
    }
}
