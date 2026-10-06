using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The options bar's internal names and control walk (D-ED9).</summary>
public static class ToolOptionsBarViewDriver
{
    public const string ViewSwitcherGroupName = ToolOptionsBarView.ViewSwitcherGroupName;

    public const string DevelopResetText = ToolOptionsBarView.DevelopResetText;

    public const string DevelopCommitText = ToolOptionsBarView.DevelopCommitText;

    public static IReadOnlyList<T> ControlsForTest<T>(ToolOptionsBar bar)
        where T : Control => ToolOptionsBarView.ControlsForTest<T>(bar);
}
