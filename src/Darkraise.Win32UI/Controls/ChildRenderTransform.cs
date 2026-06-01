namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A uniform transform a container applies to all of its children at render time
/// (and that hit-testing inverts). Children live in a coordinate space mapped to
/// the parent's local space by <c>world = Translate(OffsetX, OffsetY) · Scale(ScaleX, ScaleY)</c>.
/// Used by scaling containers such as <see cref="LayoutPrimitives.Viewbox"/>.
/// </summary>
internal readonly record struct ChildRenderTransform(float ScaleX, float ScaleY, float OffsetX, float OffsetY);
