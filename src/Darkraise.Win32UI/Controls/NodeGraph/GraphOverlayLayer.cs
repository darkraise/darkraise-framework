namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Hosts every interactive piece of NodeGraph chrome. Carries no render transform, so its
/// children keep a constant size on screen at any zoom — <see cref="NodeGraph"/> itself has no
/// transform either (Spec 1 §5.2), which is what makes that free rather than something to undo.
/// </summary>
internal sealed class GraphOverlayLayer : ContainerControl
{
    internal GraphOverlayLayer()
    {
        IsVisualNode = true;
        PaintOnTop = true;
        IsHitTestTransparent = false;
        // Passive full-canvas host: only its children (minimap, zoom controls, toolbars) should
        // catch clicks. Without this the layer itself would claim every hit-test in its blank
        // area — it fills the whole canvas and, being last in Children, is picked first — and
        // no click would ever reach a node host underneath (mirrors Toast's same trick).
        IsHitTestVisible = false;
    }

    /// <summary>Children are positioned by <see cref="NodeGraph"/>, not by a layout manager.</summary>
    public override void PerformLayout() { }

    protected override BoxStyle ComputeBoxStyle() => new();
}
