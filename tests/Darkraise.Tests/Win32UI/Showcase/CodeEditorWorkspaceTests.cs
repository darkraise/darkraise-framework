namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UIShowcase.CodeEditor;

/// <summary>EditorWorkspace — the code editor's non-visual state (spec §6). HWND-free.</summary>
public class CodeEditorWorkspaceTests
{
    [Fact]
    public void Boot_OpensTheFourSeedTabs_TwoDirty()
    {
        using var workspace = new EditorWorkspace();

        Assert.Equal(
            ["CodeEditor.cs", "CompletionSession.cs", "InputRouter.cs", "ThemeRenderer.cs"],
            workspace.OpenDocuments.Select(d => d.FileName)
        );
        Assert.Equal([true, true, false, false], workspace.OpenDocuments.Select(d => d.IsDirty));
        Assert.All(workspace.OpenDocuments, d => Assert.False(d.IsPlaceholder));
    }

    [Fact]
    public void UpdateDirty_FlipsBothWays_RaisingDirtyChangedOnlyOnTransitions()
    {
        using var workspace = new EditorWorkspace();
        var doc = workspace.OpenDocuments[2]; // InputRouter.cs, clean
        var events = new List<bool>();
        workspace.DirtyChanged += d => events.Add(d.IsDirty);

        workspace.UpdateDirty(doc, doc.Baseline + "x");
        workspace.UpdateDirty(doc, doc.Baseline + "xy"); // still dirty — no event
        workspace.UpdateDirty(doc, doc.Baseline);

        Assert.Equal([true, false], events);
    }

    [Fact]
    public void Save_MakesTheCurrentTextTheBaseline_ClearingTheDot()
    {
        using var workspace = new EditorWorkspace();
        var doc = workspace.OpenDocuments[0];
        Assert.True(doc.IsDirty);

        string current = SeedData.CodeEditorCode;
        workspace.Save(doc, current);

        Assert.False(doc.IsDirty);
        Assert.Equal(current, doc.Baseline);
    }

    [Fact]
    public void Open_AnAlreadyOpenFile_ReturnsNull()
    {
        using var workspace = new EditorWorkspace();
        Assert.Null(workspace.Open("CodeEditor.cs"));
    }

    [Fact]
    public void Open_ATreeFileWithoutSeedContent_CreatesAReadonlyPlaceholder()
    {
        using var workspace = new EditorWorkspace();
        var doc = workspace.Open("CheckBox.cs");

        Assert.NotNull(doc);
        Assert.True(doc!.IsPlaceholder);
        Assert.False(doc.IsDirty);
        Assert.Contains("CheckBox.cs", workspace.SeedCodeFor(doc));
    }

    [Fact]
    public void CloseThenReopen_ASeedFile_DiscardsEditsBackToTheSeed()
    {
        using var workspace = new EditorWorkspace();
        var doc = workspace.OpenDocuments[0];
        workspace.Save(doc, "edited beyond recognition");
        workspace.Close(doc);

        var reopened = workspace.Open("CodeEditor.cs");

        Assert.NotNull(reopened);
        Assert.Equal(SeedData.CodeEditorBaseline, reopened!.Baseline);
        Assert.True(reopened.IsDirty); // seeded dirty again — code differs from baseline
    }

    [Fact]
    public void Analysis_PublishesTheSeededCounts_ExactlyOnce()
    {
        using var workspace = new EditorWorkspace();
        int completions = 0;
        workspace.AnalysisCompleted += () => completions++;

        Assert.False(workspace.AnalysisDone);
        Assert.Equal(0, workspace.ErrorCount);
        Assert.Equal(0, workspace.WarningCount);

        workspace.CompleteAnalysisNow();
        workspace.CompleteAnalysisNow(); // idempotent

        Assert.True(workspace.AnalysisDone);
        Assert.Equal(1, workspace.ErrorCount);
        Assert.Equal(2, workspace.WarningCount);
        Assert.Equal(1, completions);
    }

    [Fact]
    public async Task StartAnalysis_MarshalsCompletionThroughThePoster()
    {
        using var workspace = new EditorWorkspace();
        var completed = new TaskCompletionSource();
        workspace.AnalysisCompleted += () => completed.TrySetResult();

        workspace.StartAnalysis(TimeSpan.FromMilliseconds(10), post => post());

        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(workspace.AnalysisDone);
    }

    [Fact]
    public void Dispose_CancelsAPendingAnalysis()
    {
        var workspace = new EditorWorkspace();
        bool completed = false;
        workspace.AnalysisCompleted += () => completed = true;
        workspace.StartAnalysis(TimeSpan.FromMilliseconds(30), post => post());

        workspace.Dispose();
        Thread.Sleep(120);

        Assert.False(completed);
    }
}
