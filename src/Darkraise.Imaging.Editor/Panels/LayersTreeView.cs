namespace Darkraise.Imaging.Editor.Panels;

using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// The layers panel's <see cref="TreeView"/>, with the one thing a custom
/// <see cref="TreeView.ItemTemplate"/> cannot get from the framework: a click target for something the
/// template painted. The tree hit-tests its own expander, checkbox and hover-action chips, but a
/// template draws into an opaque rectangle it knows nothing about, so the eye
/// <see cref="LayersPanelView"/> paints was visible and dead.
///
/// <para>
/// The rectangle is not recomputed here. The paint records the very rectangle it drew the icon into
/// (<see cref="RecordVisibilityRect"/>), and this hit-tests that same recorded rectangle — the same
/// arrangement <c>TreeView.PaintActions</c>/<c>ActionAt</c> use for hover chips, and the reason a
/// click cannot land somewhere the eye is not. Recording per frame is also what makes a row scrolled
/// out of view stop being clickable.
/// </para>
/// </summary>
public sealed partial class LayersTreeView : TreeView
{
    /// <summary>VK_MENU — either Alt key. The view-model reads Alt as "solo this layer".</summary>
    private const int VkMenu = 0x12;

    private readonly Dictionary<LayerId, Rectangle> _visibilityRects = [];
    private readonly Dictionary<LayerId, (Rectangle Layer, Rectangle? Mask)> _focusRects = [];
    private readonly Dictionary<LayerId, Rectangle> _effectBadgeRects = [];

    /// <summary>The opacity a dragged row's own slot is painted at while the row is away (spec §6.3).</summary>
    internal const float DraggedSlotOpacity = 0.35f;

    private bool _paintingLifted;

    private float ContentClipRadius => ShowBorder ? Math.Max(Tokens.RadiusLg - 1f, 0f) : 0f;

    /// <summary>True while the lifted copy of the dragged row paints; the row template records no hit zone then.</summary>
    internal bool PaintingLifted => _paintingLifted;

    /// <summary>Whether <paramref name="node"/>'s own slot is being dragged away, which the row template dims.</summary>
    internal bool IsDragged(TreeNode node) => !_paintingLifted && IsDraggingNodes && DraggedNodes.Contains(node);

    internal (TreeDropPosition Position, Rectangle Row)? DropMarkForTest { get; private set; }

    internal Rectangle? LiftedRowForTest { get; private set; }

    /// <summary>
    /// A left click that landed on a row's visibility eye. The second argument is whether Alt was
    /// held, which <see cref="LayersPanelViewModel.ToggleVisibilityAsync"/> already reads as solo.
    /// </summary>
    public Action<LayerId, bool>? VisibilityClicked { get; set; }

    /// <summary>
    /// A left click that landed on a row's layer or mask square. Unlike <see cref="VisibilityClicked"/>
    /// this is never the whole story: the click also falls through to the base row handling below, so
    /// the row is selected at the same time its focus changes — the gesture is "select and focus", not
    /// "focus instead of select".
    /// </summary>
    public Action<LayerId, MaskFocus>? FocusClicked { get; set; }

    /// <summary>
    /// Whether Alt is down. A seam, not indirection for its own sake: the OS key-state table is
    /// process-wide and a headless test has no way to put a key into it, so the Alt half of this
    /// gesture would otherwise be untestable. Shipping code never replaces it.
    /// </summary>
    internal Func<bool> IsAltDown { get; set; } =
        () => Darkraise.Win32UI.Controls.Window.DrivenKeyState?.Invoke(VkMenu) ?? (GetKeyState(VkMenu) & 0x8000) != 0;

    /// <summary>
    /// Where the eye for <paramref name="id"/> was last painted, in this control's own coordinates —
    /// or null when that row is not on screen. Public because the GUI verification harness clicks it
    /// through real Win32 and has no access to internals.
    /// </summary>
    public Rectangle? VisibilityRect(LayerId id) => _visibilityRects.TryGetValue(id, out var rect) ? rect : null;

    /// <summary>
    /// Where the layer square and, when the row has a mask, the mask square were last painted for
    /// <paramref name="id"/> — or null when that row is not on screen. Same recorded-not-recomputed
    /// pattern as <see cref="VisibilityRect"/>, public for the same reason.
    /// </summary>
    public (Rectangle Layer, Rectangle? Mask)? FocusRects(LayerId id) =>
        _focusRects.TryGetValue(id, out var rects) ? rects : null;

    /// <summary>Called by the row template with the rectangle it just drew the eye into.</summary>
    internal void RecordVisibilityRect(LayerId id, Rectangle rect)
    {
        if (!_paintingLifted)
            _visibilityRects[id] = rect;
    }

    /// <summary>Called by the row template with the rectangles it just drew the two squares into.</summary>
    internal void RecordFocusRects(LayerId id, Rectangle layer, Rectangle? mask)
    {
        if (!_paintingLifted)
            _focusRects[id] = (layer, mask);
    }

    /// <summary>
    /// Where the effect badge was last painted for <paramref name="id"/>, or null when that row has no
    /// effects or is not on screen. Nothing hit-tests this — the badge is an indicator, not a control —
    /// but recording it is what lets a test and the on-screen harness assert the badge was DRAWN rather
    /// than infer it from the row data that decided to draw it.
    /// </summary>
    public Rectangle? EffectBadgeRect(LayerId id) => _effectBadgeRects.TryGetValue(id, out var rect) ? rect : null;

    internal void RecordEffectBadgeRect(LayerId id, Rectangle rect)
    {
        if (!_paintingLifted)
            _effectBadgeRects[id] = rect;
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // Cleared per frame exactly as TreeView clears its own hover-action hit zones: only the rows
        // this pass paints are on screen, and one scrolled away must stop answering a click.
        _visibilityRects.Clear();
        _focusRects.Clear();
        _effectBadgeRects.Clear();
        base.OnPaintContent(ctx, contentArea);
    }

    /// <summary>
    /// Left to <see cref="OnPaintForeground"/>, which paints the mark after the lifted row: the drop gap is where the
    /// pointer is, so the lifted row, centred on the pointer, would cover a mark painted before it.
    /// </summary>
    protected override void PaintDropIndicator(IDrawingContext ctx, Rectangle contentArea) { }

    /// <summary>
    /// A 2 px accent line with a ring at its leading end in the gap a drop lands in, or a 2 px accent outline round a
    /// row being dropped into (spec §6.3).
    /// </summary>
    private void PaintDropMark(IDrawingContext ctx, Rectangle contentArea)
    {
        if (PendingDrop is not { } drop || RowBounds(drop.Target, contentArea) is not { } row)
            return;
        DropMarkForTest = (drop.Position, row);
        var accent = Tokens.Primary.Base;
        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(ContentClipRadius)
        );
        try
        {
            if (drop.Position == TreeDropPosition.Into)
            {
                ctx.DrawRoundedRect(row.X + 1, row.Y + 1, row.Width - 2, row.Height - 2, Tokens.RadiusSm, accent, 2f);
                return;
            }
            float ring = EditorMetrics.SmallGlyph / 2f;
            float y = drop.Position == TreeDropPosition.Before ? row.Y : row.Bottom;
            ctx.DrawEllipse(row.X + 1, y - (ring / 2f), ring, ring, accent, 2f);
            ctx.DrawLine(row.X + 1 + ring, y, row.Right, y, accent, 2f);
        }
        finally
        {
            ctx.RestoreState(state);
        }
    }

    protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        DropMarkForTest = null;
        LiftedRowForTest = null;
        base.OnPaintForeground(ctx, contentArea);
        if (!IsDraggingNodes)
            return;
        if (DraggedNodes.Count > 0 && ItemTemplate is { } template)
            PaintLifted(ctx, contentArea, DraggedNodes[0], template);
        PaintDropMark(ctx, contentArea);
    }

    /// <summary>The dragged row again, on a raised plate under a shadow, centred on the pointer inside the list.</summary>
    private void PaintLifted(
        IDrawingContext ctx,
        Rectangle contentArea,
        TreeNode node,
        Action<IDrawingContext, TreeViewItemContext> template
    )
    {
        if (RowBounds(node, contentArea) is not { } slot)
            return;
        int top = Math.Clamp(
            PointerPosition.Y - (slot.Height / 2),
            contentArea.Y,
            Math.Max(contentArea.Y, contentArea.Bottom - slot.Height)
        );
        var lifted = new Rectangle(slot.X, top, slot.Width, slot.Height);
        LiftedRowForTest = lifted;
        var state = ctx.SaveState();
        try
        {
            ctx.SetClipRoundedRect(
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                new CornerRadius(ContentClipRadius)
            );
            ctx.DrawBoxShadow(lifted.X, lifted.Y, lifted.Width, lifted.Height, Tokens.RadiusSm, BoxShadow.Md);
            ctx.FillRoundedRect(lifted.X, lifted.Y, lifted.Width, lifted.Height, Tokens.RadiusSm, Tokens.Surface2);
            _paintingLifted = true;
            if (RowContentBounds(node, contentArea) is not { } content)
                return;
            template(
                ctx,
                new TreeViewItemContext
                {
                    Node = node,
                    Bounds = new Rectangle(content.X, top, content.Width, content.Height),
                    IsSelected = true,
                    IsHovered = false,
                    IsFocused = IsFocused,
                    Enabled = Enabled,
                    Tokens = Tokens,
                }
            );
        }
        finally
        {
            _paintingLifted = false;
            ctx.RestoreState(state);
        }
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (ConsumeRowChrome(button, x, y))
            return;

        base.OnMouseDown(button, x, y);
    }

    /// <summary>
    /// The row chrome this control puts in front of the tree's own press handling: the visibility eye,
    /// which CONSUMES the click, and the layer/mask focus squares, which do not.
    ///
    /// <para>
    /// Shared by the real press path and the test one rather than written out twice, so the only thing
    /// separating those two paths is where Ctrl and Shift come from.
    /// </para>
    /// </summary>
    private bool ConsumeRowChrome(MouseButton button, int x, int y)
    {
        // Never while an inline rename is open: the editor's rectangle spans the whole row content,
        // eye included (TreeView.Editing RenameRect), so swallowing that press here would toggle
        // visibility instead of placing the caret and would leave the field blurred mid-edit.
        if (button == MouseButton.Left && !IsRenaming && VisibilityAt(x, y) is { } id)
        {
            VisibilityClicked?.Invoke(id, IsAltDown());
            // Consumed: the eye must not also move the selection or arm a row drag.
            return true;
        }

        // Not consumed, unlike the eye above: clicking a row's mask or layer square is also how a
        // person selects that row, so the base call below must still run.
        if (button == MouseButton.Left && !IsRenaming && FocusAt(x, y) is { } focus)
            FocusClicked?.Invoke(focus.Id, focus.Focus);

        return false;
    }

    private LayerId? VisibilityAt(int x, int y)
    {
        foreach (var (id, rect) in _visibilityRects)
            if (Contains(rect, x, y))
                return id;
        return null;
    }

    private (LayerId Id, MaskFocus Focus)? FocusAt(int x, int y)
    {
        foreach (var (id, rects) in _focusRects)
        {
            if (rects.Mask is { } mask && Contains(mask, x, y))
                return (id, MaskFocus.Mask);
            if (Contains(rects.Layer, x, y))
                return (id, MaskFocus.Layer);
        }
        return null;
    }

    private static bool Contains(Rectangle rect, int x, int y) => x >= rect.X && x < rect.Right && y >= rect.Y && y < rect.Bottom;

    // ── Test seams ──
    // OnMouseDown and OnPaintContent are protected-internal on Control, so they are reachable from a
    // derived type but not from the test assembly; these two are how a headless test drives the pair
    // that a real window drives through its input router and its render pass.

    /// <summary>
    /// Ctrl and Shift are ARGUMENTS here, where a real press reads them from the Win32 key-state table.
    /// That table is process-wide and written by real input from any process, so a test going through
    /// the live read inherited whatever the desktop was holding down — and this repository's own
    /// GuiVerify harness holds Ctrl through SendInput, releasing it in a finally an abnormal exit skips.
    /// A click meant to select one row then selected two.
    ///
    /// <para>
    /// <see cref="TreeView.PressNode"/> is the framework seam that makes this expressible; the chrome
    /// above it is shared with <see cref="OnMouseDown"/> so the two paths cannot drift apart.
    /// </para>
    /// </summary>
    internal void MouseDownForTest(MouseButton button, int x, int y, bool ctrl = false, bool shift = false)
    {
        if (ConsumeRowChrome(button, x, y))
            return;

        PressNode(button, x, y, ctrl, shift);
    }

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal void MouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void MouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal void PaintForegroundForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintForeground(ctx, contentArea);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int nVirtKey);
}
