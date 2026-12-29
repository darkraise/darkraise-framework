using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests;

public class IconPathDataTests
{
    [Fact]
    public void PathDataOf_IsTheDataTheIconPaints_AndTwinsShareIt()
    {
        foreach (var kind in new[] { IconKind.Check, IconKind.Folder, IconKind.GitBranch, IconKind.CircleX })
        {
            Assert.NotNull(Icon.PathDataOf(kind));
            Assert.Equal(IconData.GetPathData(kind), Icon.PathDataOf(kind));
        }
        Assert.Null(Icon.PathDataOf(IconKind.None));
        Assert.Equal(Icon.PathDataOf(IconKind.CircleX), Icon.PathDataOf(IconKind.XCircle));
        Assert.NotEqual(Icon.PathDataOf(IconKind.CircleX), Icon.PathDataOf(IconKind.Check));
    }
}
