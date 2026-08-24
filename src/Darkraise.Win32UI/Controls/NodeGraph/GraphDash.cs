namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>A stroke's dash pattern. <see cref="Custom"/> reads the owner's <c>CustomDash</c>.</summary>
public enum GraphDash
{
    Solid,
    Dashed,
    Dotted,
    Custom,
}

/// <summary>
/// The one place a <see cref="GraphDash"/> becomes a <see cref="DashStyle"/>, so an edge and a shape
/// outline dash identically. Pattern lengths are in stroke-width multiples, which is how the
/// Direct2D stroke style the context builds interprets them.
/// </summary>
public static class GraphDashStyles
{
    [ThemeExempt("dash pattern lengths in stroke-width multiples — stroke geometry, not themed spacing")]
    public static DashStyle Resolve(GraphDash dash, DashStyle? custom) =>
        dash switch
        {
            GraphDash.Dashed => DashStyle.Dash(4f, 3f),
            GraphDash.Dotted => DashStyle.Dash(1f, 2f),
            GraphDash.Custom => custom ?? DashStyle.Solid,
            _ => DashStyle.Solid,
        };
}
