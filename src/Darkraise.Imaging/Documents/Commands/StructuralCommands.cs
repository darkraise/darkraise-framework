using System.Collections.Immutable;

namespace Darkraise.Imaging.Documents.Commands;

public sealed record LayerPropertyChanges(
    string? Name = null,
    bool? IsVisible = null,
    float? Opacity = null,
    float? FillOpacity = null,
    BlendMode? BlendMode = null,
    LayerLocks? Locks = null,
    bool? ClipsToBelow = null
);

public sealed class AddLayerCommand(LayerNode layer, LayerInsertion at) : DocumentCommand
{
    public override string DisplayName => "Add Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
        var placed = layer.WithCommon(
            layer.Common with
            {
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        var root = TreeOps.Insert(ctx.Revision.Root, placed, at);
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}

public sealed class DeleteLayersCommand(ImmutableArray<LayerId> ids) : DocumentCommand
{
    public override string DisplayName => "Delete Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var root = ctx.Revision.Root;
        foreach (var id in ids)
        {
            if (id == LayerId.Root)
                throw new InvalidLayerOperationException(
                    LayerOperationError.ModifyRoot,
                    "cannot delete root"
                );
            ctx.RequireLayer(id);
            root = TreeOps.Remove(root, id);
        }
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}

/// <summary>
/// FR-DOC-03 New Layer: a transparent raster the size of the canvas, above the top of the tree.
/// Distinct from <see cref="AddLayerCommand"/>, which takes a finished node and therefore a
/// caller-supplied <see cref="LayerId"/>: the chain's allocator is the only source of an id that
/// cannot collide with a live node. That id is reachable from any command, including an app-side
/// one, since CommandContext.NewLayerId is public — it is the tile store that actually confines
/// this to the engine. The public TileSurface.CreateUniform overload forwards a null store, so a
/// surface built outside the engine cannot become store-backed: any tile of it that later turns
/// non-uniform is unreadable, since ReadTile dereferences the store unconditionally.
/// </summary>
public sealed class AddEmptyLayerCommand(string layerName, LayerInsertion? insertion = null)
    : DocumentCommand
{
    /// <summary>
    /// Where the layer goes. Null keeps the top of the stack; the panel passes "above the topmost
    /// selected layer" (v0.32, D85), as an editor's New Layer does.
    /// </summary>
    public LayerInsertion Insertion { get; } = insertion ?? LayerInsertion.AboveTop;

    public override string DisplayName => "New Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
        var layer = new RasterLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                layerName,
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            // Sized and formatted from the revision this command builds on, read here under the
            // write gate, so a depth conversion racing the click cannot leave a mismatched surface.
            Darkraise.Imaging.Tiles.TileSurface.CreateUniform(
                ctx.Revision.CanvasSize,
                ctx.Revision.Format,
                0ul,
                ctx.Store
            ),
            new Darkraise.Imaging.Primitives.PointI(0, 0)
        );
        var root = TreeOps.Insert(ctx.Revision.Root, layer, Insertion);
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}

/// <summary>
/// FR-INT-01 Paste: decoded clipboard pixels become a new raster layer, centred on the canvas, and
/// inserted through the same path as <see cref="AddLayerCommand"/> (which validates the layer-count
/// limit — a paste that would exceed it raises the existing <see cref="DocumentLimitException"/>). A
/// paste larger than the canvas along either axis keeps every pixel — <see cref="RasterLayer.Offset"/>
/// permits pixels beyond the canvas (FR-DOC-02) and the compositor clips per tile — so the layer is
/// centred with a negative offset rather than cropped, and reported only as extending past the edge.
/// The active selection is cleared: its geometry describes whatever the paste landed on top of, not the
/// layer that just arrived.
/// </summary>
/// <remarks>
/// The surface is adopted, not copied when its depth already matches the document — same ownership
/// contract as <see cref="PlaceLayerCommand"/>: the revision built here AddRefs every tile, so the
/// producer of <paramref name="source"/> (normally ClipboardCodec.DecodeAsync's ClipboardDecodeResult)
/// still owns its own transient reference and must release it exactly once after this command
/// completes, whether or not the paste succeeded. A source whose depth differs from the document's is
/// converted to a brand-new surface first (see <see cref="MatchDocumentDepth"/>), which is what gets
/// adopted instead — the original stays the producer's to release either way.
/// </remarks>
public sealed class PasteLayerCommand : DocumentCommand
{
    private readonly Darkraise.Imaging.Tiles.TileSurface _source;
    private readonly string _layerName;

    public PasteLayerCommand(Darkraise.Imaging.Tiles.TileSurface source, string layerName)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(layerName);
        _source = source;
        _layerName = layerName;
    }

    public override string DisplayName => "Paste";

    /// <summary>
    /// The id of the layer this paste created, so the caller can make it the active layer — a
    /// DocumentRevision has no active-layer concept of its own (doc 02). Set only once Apply has
    /// actually inserted the layer, so it never names a layer a failed paste never created.
    /// </summary>
    public LayerId? PastedLayerId { get; private set; }

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var canvas = ctx.Revision.CanvasSize;
        var surface = MatchDocumentDepth(_source, ctx);
        var offset = new Darkraise.Imaging.Primitives.PointI(
            (canvas.Width - surface.Size.Width) / 2,
            (canvas.Height - surface.Size.Height) / 2
        );
        if (surface.Size.Width > canvas.Width || surface.Size.Height > canvas.Height)
            ctx.AddWarning(
                new OperationWarning(
                    "PasteExtendsBeyondCanvas",
                    "The pasted image is larger than the canvas, so part of it extends past the edge."
                )
            );

        var layer = new RasterLayer(
            new LayerCommon(
                ctx.NewLayerId(),
                _layerName,
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0ul
            ),
            surface,
            offset
        );

        var added = new AddLayerCommand(layer, LayerInsertion.AboveTop).Apply(ctx);
        PastedLayerId = layer.Id;

        // Only the active selection is the plan's concern (FR-INT-01's "clears the selection" decision).
        // Stored and QuickMask are untouched, matching InvertSelectionCommand's own auto-deselect branch
        // (GlobalSelectionCommands.cs) rather than DeselectCommand's: this clear is incidental to adding
        // a layer, not a deliberate "remember this for Reselect" action, so a Stored selection a user set
        // via an earlier explicit Deselect should survive an unrelated paste, not get silently replaced
        // by whatever happened to be selected at paste time.
        var priorSelection = ctx.Revision.Selection;
        return ctx.With(
            root: added.Root,
            selection: new Selections.DocumentSelection(
                Selections.SelectionState.None,
                priorSelection.Stored,
                priorSelection.QuickMask
            )
        );
    }

    // A raster layer's surface must match the document's own depth (every raster op, and a later
    // profile conversion via ConvertDepthCommand, assumes it) — ProfileCommands.cs:178-181 already paid
    // for skipping this once, for a placed source's depth drifting from the document's: an
    // IndexOutOfRangeException reading an 8-bit source as 16-bit, silent garbage the other way around.
    // A clipboard source's depth is whatever WicDecoder picked for the bytes it decoded and is not
    // guaranteed to match the document pasted into, so this conversion is not optional.
    private static Darkraise.Imaging.Tiles.TileSurface MatchDocumentDepth(
        Darkraise.Imaging.Tiles.TileSurface source,
        CommandContext ctx
    ) =>
        source.Format == ctx.Revision.Format
            ? source
            : Darkraise.Imaging.Kernels.DepthConvert.Convert(
                source,
                ctx.Revision.Depth,
                ctx.Store,
                ctx.RecordDelta
            );
}

public sealed class DuplicateLayersCommand(ImmutableArray<LayerId> ids) : DocumentCommand
{
    public override string DisplayName => "Duplicate Layer";

    /// <summary>The layers to duplicate, so a caller's mapping can be asserted on.</summary>
    public ImmutableArray<LayerId> Ids => ids;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var sources = new LayerNode[ids.Length];
        int added = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            sources[i] = ctx.RequireLayer(ids[i]);
            added += CountNodes(sources[i]);
        }
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + added);

        var root = ctx.Revision.Root;
        for (int i = 0; i < ids.Length; i++)
        {
            var clone = CloneWithFreshIds(sources[i], ctx, isTop: true);
            root = TreeOps.Insert(root, clone, new LayerInsertion(ids[i], InsertRelation.Above));
        }
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }

    // GroupLayer.WithCommon shares the Children array by reference, so a shallow clone of a group
    // would insert a second tree node whose descendants carry the SAME LayerIds as the originals —
    // corrupting the tree's id-uniqueness invariant (FindLayer/Replace-by-id resolve to whichever
    // node the walk hits first). Every descendant of a duplicated group gets a fresh id here; raster
    // surfaces stay shared by reference (COW, near-zero — FR-ENG-01).
    private static LayerNode CloneWithFreshIds(LayerNode node, CommandContext ctx, bool isTop)
    {
        var common = node.Common with
        {
            Id = ctx.NewLayerId(),
            Name = isTop ? node.Name + " copy" : node.Name,
            ContentVersion = ctx.NextContentVersion(),
        };
        if (node is not GroupLayer g)
            return node.WithCommon(common);
        var children = ImmutableArray.CreateBuilder<LayerNode>(g.Children.Length);
        foreach (var child in g.Children)
            children.Add(CloneWithFreshIds(child, ctx, isTop: false));
        return new GroupLayer(common, children.ToImmutable());
    }

    private static int CountNodes(LayerNode node)
    {
        int total = 1;
        if (node is GroupLayer g)
            foreach (var c in g.Children)
                total += CountNodes(c);
        return total;
    }
}

public sealed class RenameLayerCommand(LayerId id, string name) : DocumentCommand
{
    public override string DisplayName => "Rename Layer";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(id);
        return ctx.With(
            root: TreeOps.Replace(
                ctx.Revision.Root,
                id,
                node.WithCommon(node.Common with { Name = name })
            )
        );
    }
}

public sealed class ReorderLayersCommand(ImmutableArray<LayerId> ids, LayerInsertion target)
    : DocumentCommand
{
    public override string DisplayName => "Reorder Layers";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var root = ctx.Revision.Root;
        foreach (var id in ids)
        {
            if (id == LayerId.Root)
                throw new InvalidLayerOperationException(
                    LayerOperationError.ModifyRoot,
                    "cannot move root"
                );
            var node = ctx.RequireLayer(id);
            root = TreeOps.Insert(TreeOps.Remove(root, id), node, target);
        }
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}

public sealed class SetLayerPropertiesCommand(LayerId id, LayerPropertyChanges c) : DocumentCommand
{
    public override string DisplayName => "Layer Properties";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = ctx.RequireLayer(id);
        if (c.BlendMode == BlendMode.PassThrough && node is not GroupLayer)
            throw new InvalidLayerOperationException(
                LayerOperationError.PassThroughOnNonGroup,
                "Pass Through is valid only on groups"
            );
        var next = node.WithCommon(
            node.Common with
            {
                Name = c.Name ?? node.Name,
                IsVisible = c.IsVisible ?? node.IsVisible,
                Opacity = c.Opacity ?? node.Opacity,
                FillOpacity = c.FillOpacity ?? node.FillOpacity,
                BlendMode = c.BlendMode ?? node.BlendMode,
                Locks = c.Locks ?? node.Locks,
                ClipsToBelow = c.ClipsToBelow ?? node.ClipsToBelow,
                ContentVersion = ctx.NextContentVersion(),
            }
        );
        ctx.MarkWholeCanvas();
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, id, next));
    }
}
