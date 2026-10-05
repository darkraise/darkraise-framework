using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents.Commands;

/// <summary>
/// FR-FILE-13 Place: adopts a loaded source surface as a placed layer above the top of the tree, centred
/// and fitted to the canvas. Distinct from <see cref="AddLayerCommand"/>, which takes a finished node and
/// therefore a caller-supplied <see cref="LayerId"/>: the chain's allocator is the only source of an id
/// that cannot collide with a live node, and it is reachable only from inside a command.
/// </summary>
/// <remarks>
/// The surface is adopted, not copied. The revision built here AddRefs every tile, so the producer of
/// <paramref name="source"/> still owns its own transient reference and must release it exactly once
/// after this command completes — see the ownership contract on PlacedSourceResult.
/// </remarks>
public sealed class PlaceLayerCommand : DocumentCommand
{
    private readonly TileSurface _source;
    private readonly string _layerName;

    public PlaceLayerCommand(TileSurface source, string layerName)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(layerName);
        _source = source;
        _layerName = layerName;
    }

    public override string DisplayName => "Place";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        DocumentLimits.ValidateLayerCount(ctx.Revision.NodeCount + 1);
        var layer = new PlacedLayer(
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
                ctx.NextContentVersion()
            ),
            new PlacedContent
            {
                Source = _source,
                // Fitted to the revision this command is building on, read here under the write gate,
                // rather than to a canvas size the caller sampled before awaiting the file load.
                Transform = PlacedSourceLoader.CenterAndFit(_source.Size, ctx.Revision.CanvasSize),
            }
        );
        var root = TreeOps.Insert(ctx.Revision.Root, layer, LayerInsertion.AboveTop);
        ctx.MarkWholeCanvas();
        return ctx.With(root: root);
    }
}
