namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.CodeEditor;

/// <summary>
/// The whole "Darkraise Studio" shell built HWND-free with the armed guard (the Settings
/// view-test precedent): construction, boot state, tab/tree wiring, save, and the analysis
/// publish — everything short of a live window, which the runtime pass covers.
/// </summary>
[Collection("ThemeManager")]
public class CodeEditorWindowTests
{
    public CodeEditorWindowTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeEditorWindow Build() => new();

    [Fact]
    public void Construct_BuildsTheShell_FourTabs_MenuTitleBar_SelectedTreeFile()
    {
        var window = Build();
        try
        {
            Assert.Equal(4, window.TabsForTest.Tabs.Count);
            Assert.Equal(0, window.TabsForTest.ActiveTabIndex);
            Assert.NotNull(window.TitleBar);
            Assert.False(window.TitleBar!.TitleVisible);
            Assert.NotNull(window.TitleBar.Content);
            Assert.Equal("CodeEditor.cs", window.TreeForTest.SelectedNode?.Text);
            Assert.Equal($"{SeedData.MainFile} · Darkraise.Win32UI", window.TitleLabelForTest.Text);
        }
        finally
        {
            window.DisposeContentTree();
        }
    }

    [Fact]
    public void Boot_CaretSitsOnLine46_TheStatusCellReadsIt()
    {
        var window = Build();
        try
        {
            Assert.Equal(45, window.ActiveEditorForTest!.CaretLine);
            Assert.StartsWith("Ln 46, Col ", window.LineColCellForTest.Text);
        }
        finally
        {
            window.DisposeContentTree();
        }
    }

    [Fact]
    public void AnalysisPublish_UpdatesProblemsCell_AndSetsEditorDiagnostics()
    {
        var window = Build();
        try
        {
            Assert.Equal("⊗ 0  ⚠ 0", window.ProblemsCellForTest.Text);
            Assert.Empty(window.ActiveEditorForTest!.Diagnostics);

            window.WorkspaceForTest.CompleteAnalysisNow();
            // The workspace event is raised synchronously; the window handler publishes.
            Assert.Equal("⊗ 1  ⚠ 2", window.ProblemsCellForTest.Text);
            Assert.Single(window.ActiveEditorForTest.Diagnostics);
        }
        finally
        {
            window.DisposeContentTree();
        }
    }

    [Fact]
    public void OpenFile_FromTheTree_AddsAReadonlyPlaceholderTab_AndActivatesExistingOnes()
    {
        var window = Build();
        try
        {
            window.OpenFileForTest("CheckBox.cs");
            Assert.Equal(5, window.TabsForTest.Tabs.Count);
            Assert.Equal(4, window.TabsForTest.ActiveTabIndex);
            Assert.True(window.ActiveEditorForTest!.ReadOnly);

            window.OpenFileForTest("CodeEditor.cs"); // already open — activate, don't duplicate
            Assert.Equal(5, window.TabsForTest.Tabs.Count);
            Assert.Equal(0, window.TabsForTest.ActiveTabIndex);
        }
        finally
        {
            window.DisposeContentTree();
        }
    }

    [Fact]
    public void EditThenSave_ClearsTheDirtyFlag()
    {
        var window = Build();
        try
        {
            var doc = window.WorkspaceForTest.OpenDocuments[0];
            Assert.True(doc.IsDirty); // seeded dirty (evt.Handled vs e.Handled)

            window.SaveActiveForTest();

            Assert.False(doc.IsDirty);
            Assert.Equal(window.ActiveEditorForTest!.Code, doc.Baseline);
        }
        finally
        {
            window.DisposeContentTree();
        }
    }

    [Fact]
    public void TreeDisposal_RunsTheTeardownHook_KillingTheAnalysisTimer()
    {
        var window = Build();
        bool completed = false;
        window.WorkspaceForTest.AnalysisCompleted += () => completed = true;

        window.DisposeContentTree();
        // The 4s boot timer was disposed by the teardown hook; give a would-be leak a beat.
        Thread.Sleep(80);

        Assert.False(completed);
    }
}
