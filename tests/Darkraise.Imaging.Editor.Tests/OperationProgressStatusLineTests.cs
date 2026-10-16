using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §7.5: CreateView's status line carries the running operation with a 120 px bar.</summary>
public sealed class OperationProgressStatusLineTests
{
    [Fact]
    public async Task CreateView_PutsTheProgressCellInTheStatusLine()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var view = workspace.CreateView();

        var cell = Assert.Single(Descendants(view).OfType<OperationProgressStatusCell>());
        Assert.Contains(cell, workspace.StatusLine.Root.Children);
        Assert.False(cell.Visible);

        using var scope = h.Session.Operations.Begin("Export", cancel: null, longRunning: true);

        Assert.True(cell.Visible);
        Assert.Equal("Export", cell.NameText);
        Assert.Equal(EditorMetrics.ProgressBarWidth, cell.Bar.Width);
    }

    [Fact]
    public async Task DisposingTheWorkspace_StopsTheCellFollowingTheSession()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var cell = Descendants(workspace.CreateView()).OfType<OperationProgressStatusCell>().Single();

        workspace.Dispose();
        using var scope = h.Session.Operations.Begin("Export", cancel: null, longRunning: true);

        Assert.False(cell.Visible);
    }

    [Fact]
    public async Task DisposingAWorkspaceWithoutAView_DoesNotThrow()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Dispose();
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        yield return root;
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        foreach (var descendant in Descendants(child))
            yield return descendant;
    }
}
