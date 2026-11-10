using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Text;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The Slices panel's flat list: one root node per slice, its <see cref="TreeNode.Tag"/> the <see cref="SliceId"/>
/// and its <see cref="TreeNode.Text"/> the full name, so the framework's inline rename edits the real name. A fixed
/// height keeps a long list scrolling inside the panel instead of growing it.
/// </summary>
public sealed class SlicesTreeView : TreeView
{
    public SlicesTreeView()
    {
        SelectionMode = TreeSelectionMode.Extended;
        NodeHeight = EditorMetrics.LayerRowSmall;
        Height = EditorMetrics.SlicesListHeight;
        ItemTemplate = PaintRow;
    }

    /// <summary>The row a slice id paints; set by the panel that owns the rows.</summary>
    internal Func<SliceId, SliceRowModel?>? RowFor { get; set; }

    /// <summary>
    /// Offered every key before the tree's own handling, except while a rename is open; true consumes it. The panel
    /// matches it against its actions' bare-key shortcuts.
    /// </summary>
    internal Func<int, bool>? ActionKey { get; set; }

    protected override bool OnKeyDown(int keyCode)
    {
        if (!IsRenaming && ActionKey?.Invoke(keyCode) == true)
            return true;
        return base.OnKeyDown(keyCode);
    }

    /// <summary>
    /// The name cut in its middle to the room left of the size, the size right-aligned in muted text, and on a
    /// flagged row a warning glyph just left of the size. The tree has already painted the selection and hover fill.
    /// </summary>
    private void PaintRow(IDrawingContext ctx, TreeViewItemContext item)
    {
        if (item.Node.Tag is not SliceId id || RowFor?.Invoke(id) is not { } row)
            return;
        var tokens = item.Tokens;
        var bounds = item.Bounds;
        float fontSize = tokens.FontSizeBody;
        int gap = tokens.SpacingSm;

        float sizeWidth = MathF.Ceiling(ThemeRenderer.MeasureText(row.SizeText, fontSize).Width);
        float sizeX = bounds.Right - gap - sizeWidth;
        ThemeRenderer.DrawText(
            ctx,
            row.SizeText,
            tokens.ForegroundMuted,
            sizeX,
            bounds.Y,
            sizeWidth,
            bounds.Height,
            fontSize,
            tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );

        float nameRight = sizeX - gap;
        if (row.Flags != SliceFlags.None)
        {
            int glyph = EditorMetrics.SmallGlyph;
            float glyphX = nameRight - glyph;
            TreeViewItemContext.DrawIcon(
                ctx,
                IconKind.TriangleAlert,
                glyphX,
                bounds.Y + ((bounds.Height - glyph) / 2f),
                glyph,
                tokens.Warning.Base
            );
            nameRight = glyphX - gap;
        }

        float room = Math.Max(0f, nameRight - bounds.X);
        string shown = NameFit.CutMiddle(row.Name, room, text => ThemeRenderer.MeasureText(text, fontSize).Width);
        ThemeRenderer.DrawText(
            ctx,
            shown,
            item.Node.Foreground ?? tokens.Foreground,
            bounds.X,
            bounds.Y,
            room,
            bounds.Height,
            fontSize,
            tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );
    }

    // ── Test seams ──
    // OnKeyDown and OnPaintContent are protected on Control, so a headless test drives them through these.

    /// <summary>Presses the centre of root row <paramref name="index"/>, with the modifiers as arguments rather than read live.</summary>
    internal void PressRowForTest(int index, bool ctrl = false, bool shift = false)
    {
        if (RowBounds(Nodes[index]) is not { } row)
            return;
        PressNode(MouseButton.Left, row.X + (row.Width / 2), row.Y + (row.Height / 2), ctrl, shift);
    }

    internal void PressKeyForTest(int keyCode) => OnKeyDown(keyCode);

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);
}
