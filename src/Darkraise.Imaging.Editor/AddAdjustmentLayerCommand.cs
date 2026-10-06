using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Creates one adjustment layer. An app-side <see cref="DocumentCommand"/> rather than a call to
/// <see cref="AddLayerCommand"/>, because that command takes a finished node and therefore a
/// caller-supplied <see cref="LayerId"/> — and the chain's allocator is the only source of an id that
/// cannot collide with a live node. The engine says so itself and says the allocator is reachable from an
/// app-side command (StructuralCommands.cs, AddEmptyLayerCommand's remarks); what actually confines layer
/// creation to the engine is the tile store, which an adjustment layer never touches because it owns no
/// pixels.
///
/// <para>The id is therefore allocated inside <see cref="Apply"/>, under the write gate, which is the only
/// place it is safe to allocate one.</para>
/// </summary>
public sealed class AddAdjustmentLayerCommand(
    string layerName,
    AdjustmentKind kind,
    AdjustmentParameters parameters,
    LayerInsertion at
) : DocumentCommand
{
    private LayerId _createdId;

    public string LayerName { get; } = layerName;
    public AdjustmentKind Kind { get; } = kind;
    public AdjustmentParameters Parameters { get; } = parameters;
    public LayerInsertion At { get; } = at;

    public override string DisplayName => $"New {LayerName} Layer";

    /// <summary>
    /// The id the chain allocated, readable after the command has been executed. Set inside Apply, which
    /// runs under the document's write gate, and read on the UI thread after ExecuteAsync has completed —
    /// the await is the happens-before edge, so no additional synchronization is needed.
    /// </summary>
    public LayerId CreatedId => _createdId;

    protected override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
        // Validated here rather than at construction: a parameter record that cannot pass its own rules
        // must fail the command cleanly, leaving the document on its current revision, rather than throw
        // somewhere up the UI stack where the shell would have to catch it.
        Parameters.Validate();
        _createdId = ctx.NewLayerId();
        // doc 02 §Layer masks: an adjustment layer's built-in mask is created eagerly, RevealAll or
        // from the active selection. A uniform mask is inline-uniform tile refs over one shared page
        // (TileSurface.cs:42-53) and MaskSampling short-circuits uniform tiles without leasing, so the
        // no-selection case costs no tile memory and no read.
        var selection = ctx.Revision.Selection.Active;
        var (surface, defaultValue) = selection.IsActive
            ? (MaskSurface.FromSurface(selection.Mask.Surface), (byte)0)
            : (MaskSurface.CreateUniform(ctx.Revision.CanvasSize, 255), (byte)255);
        var mask = new LayerMask(
            surface,
            defaultValue,
            new PointI(0, 0),
            enabled: true,
            linkedToLayer: true
        );
        var layer = new AdjustmentLayer(
            new LayerCommon(
                _createdId,
                LayerName,
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                mask,
                LayerEffectStack.Empty,
                ctx.NextContentVersion()
            ),
            Kind,
            Parameters
        );
        var root = TreeOps.Insert(ctx.Revision.Root, layer, At);
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}
