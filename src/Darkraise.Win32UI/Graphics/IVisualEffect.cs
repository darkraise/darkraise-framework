namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Implemented by container controls that apply a render-time opacity/transform
/// effect to their children — e.g. <c>Animate</c> (continuous spin/pulse/bounce/ping)
/// and <c>Transition</c> (finite enter/leave fade/fly/slide/scale). The
/// <see cref="VisualTreeRenderer"/> queries these hooks before painting the node's
/// children so the effect composes in the children's coordinate space.
/// </summary>
internal interface IVisualEffect
{
    /// <summary>Opacity (0..1) applied to the children layer. Return 1 for no fade.</summary>
    float EffectOpacity { get; }

    /// <summary>
    /// Apply translate / scale / rotate to <paramref name="ctx"/> before the children
    /// are painted. <paramref name="w"/>/<paramref name="h"/> are the node's size.
    /// Return without mutating the context for no transform.
    /// </summary>
    void ApplyEffectTransform(IDrawingContext ctx, float w, float h);

    /// <summary>
    /// When true, children are clipped to the node's box (in the node's own space,
    /// BEFORE <see cref="ApplyEffectTransform"/>) so a translated child reveals/hides
    /// within the box — used by the slide transition.
    /// </summary>
    bool ClipToBounds { get; }
}
