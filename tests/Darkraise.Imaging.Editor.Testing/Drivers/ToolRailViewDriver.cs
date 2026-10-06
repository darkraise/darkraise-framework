namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The tool rail's internal Quick Mask highlight (D-ED9).</summary>
public static class ToolRailViewDriver
{
    public static bool IsQuickMaskHighlightedForTest(ToolRail rail) =>
        ToolRailView.IsQuickMaskHighlightedForTest(rail);
}
