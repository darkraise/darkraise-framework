namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Collection of <see cref="Collapsible"/> panes — mirrors the web
/// template's <c>&lt;Accordion&gt;</c>. When
/// <see cref="SingleExpansion"/> is true (default), opening one pane
/// closes the others; otherwise multiple can be open at once.
/// </summary>
public class Accordion : Panel
{
    public Accordion()
    {
        Padding = Padding.Zero;
        Layout = new StackLayout(Orientation.Vertical, Tokens.SpacingXs);
    }

    /// <summary>
    /// When true, opening a pane auto-closes its siblings. Mirrors the
    /// web template's <c>type="single"</c>.
    /// </summary>
    public bool SingleExpansion { get; set; } = true;

    /// <summary>
    /// Draw a hairline between consecutive panes, so sections read as separate regions rather than
    /// as one list that happens to have bold rows in it.
    /// <para>Painted in the gap the layout already leaves, not inserted as a child: a divider that
    /// took height of its own would change every pane's arithmetic, including the share a filling
    /// pane is given. Off by default, so accordions that existed before this look unchanged.</para>
    /// </summary>
    public bool ShowDividers { get; set; }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (!ShowDividers)
            return;

        var panes = Children.Where(c => c.Visible).ToList();
        // Between panes only — never above the first or below the last, where the line would read as
        // a border this control does not have.
        for (int i = 1; i < panes.Count; i++)
        {
            float y = panes[i].Y - Tokens.SpacingXs / 2f;
            ThemeRenderer.DrawDivider(ctx, contentArea.X, y, contentArea.X + contentArea.Width, y);
        }
    }

    public override Size MeasureOverride(Size available)
    {
        // Height is content-driven (sum of pane heights) so the hosting layout
        // and scroll range track panes expanding/collapsing. A plain Panel would
        // short-circuit to the explicit Height and pin the accordion's measured
        // size, freezing the host scroll range and spilling content unclipped.
        // An explicit Width is still honoured.
        int w = HasExplicitWidth ? AuthoredWidth : System.Math.Max(available.Width, 0);
        var measured = Layout!.Measure(Children, new Size(w, int.MaxValue), Padding);
        return new Size(HasExplicitWidth ? AuthoredWidth : measured.Width, measured.Height);
    }

    /// <param name="title">The text shown in the pane header.</param>
    /// <param name="content">The control shown when the pane is open.</param>
    /// <param name="startOpen">True to create the pane already expanded.</param>
    /// <param name="fill">When true this pane takes a share of whatever height is left after the
    /// content-sized panes and the collapsed headers, instead of being sized by its own content — the
    /// shape a sidebar needs, where one section is a tree that should reach the bottom. Several
    /// filling panes share the slack equally.</param>
    public Accordion AddPane(string title, Control content, bool startOpen = false, bool fill = false)
    {
        var pane = new Collapsible
        {
            FillsAvailableHeight = fill,
            // Set first: Padding (which reserves the header strip) is recomputed from HeaderHeight
            // in HeaderSize's setter, so it must land before Content/IsOpen can trigger a layout.
            HeaderSize = CollapsibleHeaderSize.Large,
            Title = title,
            Content = content,
            IsOpen = startOpen,
        };
        if (SingleExpansion)
        {
            // Collapse siblings the instant a pane's open state changes, so the
            // close happens on the same click that opened this pane — not on a
            // later input event.
            pane.OpenChanged += _ => CoordinateSingleExpansion(pane);
        }
        Add(pane);
        return this;
    }

    /// <summary>Smallest a fully open filling pane is squeezed to: its header, plus one row of whatever it
    /// holds. Below that the pane is a header claiming to show something, so the overflow is better spent on
    /// the scroll the host already has.</summary>
    private static int FillFloorOpen => Tokens.Cell * 2;

    /// <summary>
    /// Vertical stack, except that panes which asked to fill divide the leftover height between them in
    /// proportion to how open each is, so a closing filler slides down to its header and an open sibling
    /// takes what it gives back.
    /// <para>With no such pane this defers to the base layout entirely, so every accordion that
    /// existed before filling did lays out exactly as it did.</para>
    /// </summary>
    public override void PerformLayout()
    {
        var fillers = Children.OfType<Collapsible>().Where(p => p.Visible && p.FillsAvailableHeight).ToList();
        if (fillers.Count == 0 || !IsVisualNode || Width <= 0 || Height <= 0)
        {
            base.PerformLayout();
            return;
        }

        var ep = GetEffectivePadding();
        int innerW = System.Math.Max(0, Width - ep.Horizontal);
        int innerH = System.Math.Max(0, Height - ep.Vertical);
        int gap = Tokens.SpacingXs;

        var panes = Children.Where(c => c.Visible).ToList();
        var natural = panes
            .Where(c => !fillers.Contains(c))
            .ToDictionary(c => c, c => c.Measure(new Size(innerW, int.MaxValue)).Height);

        int gaps = panes.Count > 0 ? gap * (panes.Count - 1) : 0;
        int pool = System.Math.Max(0, innerH - gaps - natural.Values.Sum() - fillers.Sum(f => f.HeaderHeightForLayout));
        float totalWeight = fillers.Sum(f => f.OpenFraction);
        float denominator = System.MathF.Max(totalWeight, 1f);

        // Extras are rounded cumulatively so the fillers' shares add up to the pool exactly.
        var extras = new Dictionary<Collapsible, int>();
        float running = 0f;
        int allocated = 0;
        foreach (var f in fillers)
        {
            running += pool * f.OpenFraction / denominator;
            int upTo = (int)System.MathF.Round(running);
            extras[f] = upTo - allocated;
            allocated = upTo;
        }

        int y = ep.Top;
        foreach (var child in panes)
        {
            int h;
            if (child is Collapsible f && extras.TryGetValue(f, out int extra))
            {
                int header = f.HeaderHeightForLayout;
                h = header + System.Math.Max(extra, (int)System.MathF.Round((FillFloorOpen - header) * f.OpenFraction));
                float openDenominator = System.MathF.Max(totalWeight - f.OpenFraction + 1f, 1f);
                f.FillOpenHeight =
                    header + System.Math.Max((int)System.MathF.Round(pool / openDenominator), FillFloorOpen - header);
            }
            else
            {
                h = natural[child];
            }
            child.ArrangeOverride(new Rectangle(ep.Left, y, innerW, h));
            y += h + gap;
        }
    }

    private void CoordinateSingleExpansion(Collapsible justInteracted)
    {
        if (!justInteracted.IsOpen)
            return;
        foreach (var child in Children)
        {
            if (child is Collapsible c && !ReferenceEquals(c, justInteracted) && c.IsOpen)
                c.IsOpen = false;
        }
    }
}
