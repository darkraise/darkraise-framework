namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeActions;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;

/// <summary>
/// An editor that is locked while it is in use: what only an editable editor opens closes with the switch, and what
/// depends on it is worked out again.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayReadOnlySwitchTests
{
    private const int Enter = 0x0D,
        End = 0x23;

    public CodeDisplayReadOnlySwitchTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private sealed class PendingCompletions : IAsyncCompletionProvider
    {
        public TaskCompletionSource<AsyncCompletionResult> Answer { get; } = new();

        public Task<AsyncCompletionResult> GetCompletionsAsync(CompletionContext context, CancellationToken cancellationToken) =>
            Answer.Task;
    }

    private sealed class OneAction(Action invoke) : ICodeActionProvider
    {
        public IEnumerable<CodeAction> GetCodeActions(CodeActionContext context) =>
            [new CodeAction { Title = "Fix it", Invoke = invoke }];
    }

    [Fact]
    public void CompletionList_Closes()
    {
        var cd = Editor("foobar fo");
        cd.HandleKey(End, false, false);
        cd.TriggerCompletion();
        Assert.True(cd.IsCompletionActive);

        cd.ReadOnly = true;

        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void CompletionsStillOnTheirWay_OpenNoList()
    {
        var pending = new PendingCompletions();
        var cd = Editor("");
        cd.ClearCompletionProviders();
        cd.AddAsyncCompletionProvider(pending);
        cd.TypeForTest('f');
        cd.TriggerCompletion();

        cd.ReadOnly = true;
        pending.Answer.SetResult(new AsyncCompletionResult([new CompletionItem { Label = "foobar" }], false));
        cd.PumpForTest();

        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void QuickFixMenu_Closes_AndEnterRunsNothing()
    {
        var ran = 0;
        var cd = Editor("foo");
        cd.AddCodeActionProvider(new OneAction(() => ran++));
        cd.ShowCodeActions();
        Assert.True(cd.DebugCodeActionMenuActive);

        cd.ReadOnly = true;
        cd.HandleKey(Enter, false, false);

        Assert.False(cd.DebugCodeActionMenuActive);
        Assert.Equal(0, ran);
    }

    [Fact]
    public void RenameBox_Closes_AndTypingIsARefusedEdit()
    {
        var refused = 0;
        var cd = Editor("foo");
        cd.EditRefused += () => refused++;
        cd.BeginRename();
        Assert.True(cd.DebugRenameActive);

        cd.ReadOnly = true;
        cd.OnChar('x');

        Assert.False(cd.DebugRenameActive);
        Assert.Equal(1, refused);
    }

    [Fact]
    public void SnippetSession_Ends()
    {
        var cd = Editor("");
        cd.InsertSnippet("for ($1) { $0 }");
        Assert.True(cd.DebugSnippetActive);

        cd.ReadOnly = true;

        Assert.False(cd.DebugSnippetActive);
    }

    // The lightbulb and Ctrl+. read the actions gathered for the caret, and a read-only editor gathers none.
    [Fact]
    public void QuickFixes_AreOfferedAgain_OnceTheEditorCanBeEditedAgain()
    {
        var cd = Editor("foo");
        cd.AddCodeActionProvider(new OneAction(() => { }));
        cd.ReadOnly = true;
        Assert.False(cd.DebugLightbulbVisible);

        cd.ReadOnly = false;

        Assert.True(cd.DebugLightbulbVisible);
    }

    [Fact]
    public void Switching_Repaints_SoTheLightbulbGoesAndComesBack()
    {
        var cd = Editor("foo");
        int paints = cd.InvalidateCountForTest;

        cd.ReadOnly = true;
        Assert.Equal(paints + 1, cd.InvalidateCountForTest);

        cd.ReadOnly = false;
        Assert.Equal(paints + 2, cd.InvalidateCountForTest);
    }
}
