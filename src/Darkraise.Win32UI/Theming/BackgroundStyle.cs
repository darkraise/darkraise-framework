namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Page-canvas treatment. <see cref="Solid"/> paints a flat
/// <c>SurfaceBase</c>; <see cref="Gradient"/> stacks four radial-gradient
/// blobs over a vertical ink wash, matching the web template's
/// <c>data-background-style</c> axis.
/// </summary>
public enum BackgroundStyle
{
    Solid,
    Gradient,
}
