namespace Darkraise.Win32UI.Tests;

using System;
using System.IO;
using Darkraise.Win32UI.Core;
using Xunit;

public class LogicalPixelBoundsTests
{
    [Theory]
    [InlineData(1200, 1.0f, 1200)]
    [InlineData(1200, 1.5f, 800)]
    [InlineData(1200, 2.0f, 600)]
    public void ToLogical_ConvertsPhysicalWidthByScale(int physical, float scale, int expected)
    {
        Assert.Equal(expected, DpiUtil.ToLogical(physical, scale));
    }

    /// <summary>
    /// A source assertion rather than a behavioural one: the defect is only observable with a real
    /// HWND on a non-96-DPI monitor, which this suite cannot create. It is deliberately narrow —
    /// it asserts only that the logical conversion appears in the same block as the physical read.
    /// </summary>
    [Theory]
    [InlineData("src/Darkraise.Win32UI/Controls/Panel.cs")]
    [InlineData("src/Darkraise.Win32UI/Controls/LayoutPrimitives/Grid.cs")]
    public void LayoutBounds_ConvertClientRectToLogical(string relativePath)
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), relativePath));

        int idx = text.IndexOf("GetClientRect(Handle, out var rect)", StringComparison.Ordinal);
        Assert.True(idx >= 0, $"{relativePath} no longer reads GetClientRect — update this test.");

        string window = text.Substring(idx, Math.Min(400, text.Length - idx));
        Assert.Contains("DpiUtil.ToLogical", window);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && dir.GetFiles("Darkraise Framework.slnx").Length == 0)
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
