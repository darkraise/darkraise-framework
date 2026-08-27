namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;

/// <summary>
/// Container-query responsive rules, available on every builder. Each rule applies from its
/// threshold UP (mobile-first, as CSS resolves), measured against the width of the nearest
/// containing query container — not the window.
/// </summary>
public abstract partial class ViewBuilder<TControl, TBuilder>
{
    /// <summary>Sets <c>Visible</c> from <paramref name="bp"/> up (container width, logical px).</summary>
    public TBuilder VisibleAt(Breakpoint bp, bool visible) => VisibleAt((int)bp, visible);

    public TBuilder VisibleAt(int minWidth, bool visible)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Visible, minWidth, visible);
        return (TBuilder)this;
    }

    /// <summary>Hides this control while its container is narrower than <paramref name="bp"/>.</summary>
    public TBuilder HideBelow(Breakpoint bp) => HideBelow((int)bp);

    public TBuilder HideBelow(int minWidth)
    {
        // Order matters: the baseline is captured by AddResponsiveRule, so Visible must already be
        // false when the rule is declared. Swapping these two lines silently inverts the behaviour.
        Control.Visible = false;
        Control.AddResponsiveRule(ResponsiveProperty.Visible, minWidth, true);
        return (TBuilder)this;
    }

    public TBuilder WidthAt(Breakpoint bp, int width) => WidthAt((int)bp, width);

    public TBuilder WidthAt(int minWidth, int width)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Width, minWidth, width);
        return (TBuilder)this;
    }

    public TBuilder HeightAt(Breakpoint bp, int height) => HeightAt((int)bp, height);

    public TBuilder HeightAt(int minWidth, int height)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Height, minWidth, height);
        return (TBuilder)this;
    }

    public TBuilder MarginAt(Breakpoint bp, Margin margin) => MarginAt((int)bp, margin);

    public TBuilder MarginAt(int minWidth, Margin margin)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Margin, minWidth, margin);
        return (TBuilder)this;
    }

    public TBuilder PaddingAt(Breakpoint bp, Padding padding) => PaddingAt((int)bp, padding);

    public TBuilder PaddingAt(int minWidth, Padding padding)
    {
        Control.AddResponsiveRule(ResponsiveProperty.Padding, minWidth, padding);
        return (TBuilder)this;
    }

    /// <summary>
    /// Runs <paramref name="apply"/> when the container width enters this breakpoint's bucket — the
    /// escape hatch for anything the curated properties do not cover.
    /// </summary>
    /// <remarks>
    /// Only the highest active callback runs, and only on a bucket TRANSITION, never once per layout
    /// pass. Revert is by construction rather than by snapshot: declare an exhaustive set including
    /// <see cref="Breakpoint.Base"/> so narrowing replays the base callback. There is deliberately no
    /// reflection-based undo — the framework is NativeAOT-compatible.
    /// </remarks>
    public TBuilder At(Breakpoint bp, Action<TBuilder> apply) => At((int)bp, apply);

    public TBuilder At(int minWidth, Action<TBuilder> apply)
    {
        System.ArgumentNullException.ThrowIfNull(apply);

        var self = (TBuilder)this;
        Control.AddResponsiveRule(ResponsiveProperty.Callback, minWidth, new Action<Controls.Control>(_ => apply(self)));

        // Declaration-order check: a Base callback declared after a higher one would warn spuriously,
        // so the guidance is to declare Base first — which the exhaustive form does naturally.
        if (minWidth != 0 && !Control.HasResponsiveCallbackAt(0))
            System.Diagnostics.Debug.WriteLine(
                $"[Darkraise.Win32UI] .At({minWidth}) declared on {Control.GetType().Name} with no "
                    + ".At(Breakpoint.Base, ...) — narrowing cannot revert it. Declare an exhaustive set."
            );

        return self;
    }

    /// <summary>
    /// Replaces the layout manager from <paramref name="bp"/> up. This is how an orientation flip is
    /// expressed: <c>StackLayout.Orientation</c> is get-only, so the manager itself is swapped.
    /// </summary>
    public TBuilder LayoutAt(Breakpoint bp, ILayoutManager layout) => LayoutAt((int)bp, layout);

    public TBuilder LayoutAt(int minWidth, ILayoutManager layout)
    {
        Control.AddResponsiveRule(ResponsiveProperty.LayoutManager, minWidth, layout);
        return (TBuilder)this;
    }

    /// <summary>
    /// Makes this control a container-query subject: descendants' rules resolve against ITS width,
    /// the analogue of CSS <c>container-type: inline-size</c>.
    /// </summary>
    public TBuilder AsQueryContainer()
    {
        if (Control is Controls.ContainerControl container)
            container.IsExplicitQueryContainer = true;
        else
            System.Diagnostics.Debug.WriteLine(
                $"[Darkraise.Win32UI] AsQueryContainer() ignored on {Control.GetType().Name}: not a container."
            );

        return (TBuilder)this;
    }
}
