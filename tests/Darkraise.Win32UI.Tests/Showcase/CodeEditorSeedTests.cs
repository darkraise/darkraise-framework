namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
using Darkraise.Win32UIShowcase.CodeEditor;
using Darkraise.Win32UIShowcase.CodeEditor.Model;

/// <summary>
/// Pins the line-sensitive seed invariants the code-editor spec (§4) builds on: the
/// OnKeyDown range, the 'evt' error anchor, the two-match find query, the one-line
/// baseline diffs, and the mocked explorer tree.
/// </summary>
public class CodeEditorSeedTests
{
    private static string[] Lines(string code) => code.Replace("\r\n", "\n").Split('\n');

    [Fact]
    public void MainDocument_OnKeyDownSitsAtLines28To48()
    {
        var lines = Lines(SeedData.CodeEditorCode);
        Assert.Contains("protected override void OnKeyDown(KeyEventArgs e)", lines[27]);
        Assert.Equal("    }", lines[47]);
        // The method body must not close earlier — every line between stays inside it.
        for (int i = 28; i < 47; i++)
            Assert.NotEqual("    }", lines[i]);
    }

    [Fact]
    public void MainDocument_IsAboutSixtyLines()
    {
        Assert.InRange(Lines(SeedData.CodeEditorCode).Length, 50, 70);
    }

    [Fact]
    public void MainDocument_ErrorLine33ReadsEvtHandled()
    {
        Assert.Contains("if (evt.Handled)", Lines(SeedData.CodeEditorCode)[32]);
    }

    [Fact]
    public void MainDocument_HasExactlyTwoCaseInsensitiveSessionMatches_ForTheSeededFindQuery()
    {
        string code = SeedData.CodeEditorCode;
        int count = 0;
        for (int i = 0; (i = code.IndexOf(SeedData.FindSeedQuery, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++)
            count++;
        Assert.Equal(2, count);
    }

    [Fact]
    public void MainDocument_ContainsBothInlayCallSitesOnceEach()
    {
        var lines = Lines(SeedData.CodeEditorCode);
        Assert.Single(lines, l => l.Contains("ScrollBy(", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("InsertLine(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DirtyDocuments_BaselineDiffersByExactlyOneLine(int docIndex)
    {
        var doc = SeedData.Documents[docIndex];
        Assert.NotNull(doc.Baseline);
        var code = Lines(doc.Code);
        var baseline = Lines(doc.Baseline!);
        Assert.Equal(code.Length, baseline.Length);
        Assert.Equal(1, code.Zip(baseline).Count(pair => pair.First != pair.Second));
    }

    [Fact]
    public void Documents_AreTheFourMockedTabs_CleanOnesHaveNoBaseline()
    {
        Assert.Equal(
            ["CodeEditor.cs", "CompletionSession.cs", "InputRouter.cs", "ThemeRenderer.cs"],
            SeedData.Documents.Select(d => d.FileName)
        );
        Assert.All(SeedData.Documents.Skip(2), d => Assert.Null(d.Baseline));
    }

    [Fact]
    public void MainDiagnostics_OneError_AnchoredToTheEvtToken()
    {
        var diagnostic = Assert.Single(SeedData.CodeEditorDiagnostics);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(32, diagnostic.Line);
        string line = Lines(SeedData.CodeEditorCode)[diagnostic.Line];
        Assert.Equal("evt", line[diagnostic.StartColumn..diagnostic.EndColumn]);
    }

    [Fact]
    public void CompletionSessionDiagnostics_TwoWarnings_AnchoredToTheirTokens()
    {
        Assert.Equal(2, SeedData.CompletionSessionDiagnostics.Count);
        Assert.All(SeedData.CompletionSessionDiagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        var lines = Lines(SeedData.CompletionSessionCode);
        Assert.Equal("_cache", TokenOf(lines, SeedData.CompletionSessionDiagnostics[0]));
        Assert.Equal("auto", TokenOf(lines, SeedData.CompletionSessionDiagnostics[1]));
    }

    private static string TokenOf(string[] lines, Diagnostic d) => lines[d.Line][d.StartColumn..d.EndColumn];

    [Fact]
    public void Workspace_HasExactlyThreeGitMarkedFiles_FeedingTheRailBadge()
    {
        var marks = new List<(string Name, string Mark)>();
        void Walk(WorkspaceNode node)
        {
            if (node.GitMark is { } mark)
                marks.Add((node.Name, mark));
            foreach (var child in node.Children)
                Walk(child);
        }
        Walk(SeedData.Workspace);

        Assert.Equal(SeedData.GitMarkedFileCount, marks.Count);
        Assert.Equal([("CodeEditor.cs", "M"), ("ThemeRenderer.cs", "U"), ("Window.cs", "M")], marks.OrderBy(m => m.Name));
    }

    [Fact]
    public void Workspace_CollapsedFolders_AreDirect2DThemingAndTests()
    {
        var collapsed = new List<string>();
        void Walk(WorkspaceNode node)
        {
            if (node.StartCollapsed)
                collapsed.Add(node.Name);
            foreach (var child in node.Children)
                Walk(child);
        }
        Walk(SeedData.Workspace);

        Assert.Equal(["Direct2D", "Theming", "tests"], collapsed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void LanguageMapping_FollowsExtensions()
    {
        Assert.Equal(CodeLanguage.CSharp, SeedData.LanguageFor("Button.cs"));
        Assert.Equal(CodeLanguage.Xml, SeedData.LanguageFor("Darkraise.Win32UI.csproj"));
        Assert.Equal(CodeLanguage.Markdown, SeedData.LanguageFor("README.md"));
        Assert.Equal(CodeLanguage.PlainText, SeedData.LanguageFor("LICENSE"));
    }
}
