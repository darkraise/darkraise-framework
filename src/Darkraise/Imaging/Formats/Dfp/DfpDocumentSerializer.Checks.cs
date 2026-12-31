using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Dfp;

// The rules of a document that can be saved and opened again. The reader, the writer and every command hold to these.
internal sealed partial class DfpDocumentSerializer
{
    /// <summary>
    /// Refuses a change that would leave a document which <see cref="CheckReadable"/> refuses, by the same checks. Only what
    /// changes is looked at: a document from another format may break a rule, and can still be edited elsewhere.
    /// </summary>
    /// <exception cref="DocumentLimitException">The change breaks a rule.</exception>
    internal static void CheckChange(
        DocumentRevision before,
        GroupLayer root,
        ImmutableArray<AlphaChannel> channels,
        ImmutableArray<Guide> guides,
        SizeI canvas,
        double ppi,
        DfpUnknownNodeSidecar? unknownNodes
    )
    {
        try
        {
            if (canvas != before.CanvasSize)
                DocumentLimits.CheckDimensions(canvas.Width, canvas.Height);
            if (!ppi.Equals(before.Ppi))
                CheckPpi(ppi);
            if (channels != before.AlphaChannels)
            {
                ManifestCaps.CheckAlphaChannels(channels.Length);
                foreach (AlphaChannel channel in channels)
                    SizeCheck.Instance.Register(channel.Surface.Surface);
            }
            if (guides != before.Guides)
            {
                foreach (Guide guide in guides)
                    CheckGuide(MapGuide(guide));
            }
            if (!ReferenceEquals(root, before.Root))
                CheckChange(before.Root, root, unknownNodes);
        }
        catch (Exception ex) when (ex is MalformedFileException || DfpReader.IsManifestDataError(ex))
        {
            throw new DocumentLimitException(ex.Message);
        }
    }

    private static void CheckChange(GroupLayer before, GroupLayer root, DfpUnknownNodeSidecar? unknownNodes)
    {
        var old = new Tree();
        old.Add(before, 0);
        var changed = new Tree();
        changed.Add(root, 0);

        var ids = new HashSet<uint>(changed.Layers.Count);
        foreach (LayerNode layer in changed.Layers)
        {
            CheckId(layer.Id.Value, ids);
            if (!old.Layers.Contains(layer))
                CheckLayer(layer);
        }
        if (changed.Depth > old.Depth)
            DocumentLimits.CheckGroupDepth(changed.Depth);
        int count = changed.CountWith(unknownNodes);
        if (count > old.CountWith(unknownNodes))
            DocumentLimits.CheckLayerCount(count);
    }

    // Maps the layer as a save does, without its pixels and without the layers in it.
    private static void CheckLayer(LayerNode layer) =>
        CheckNode(
            MapNode(
                layer is GroupLayer group ? group.WithChildren([]) : layer,
                SizeCheck.Instance,
                ImmutableArray.CreateBuilder<DfpTileEntry>(0),
                ImmutableArray.CreateBuilder<DfpSurfaceDto>(0),
                [SizeCheck.Id]
            )
        );

    private static DfpGuideDto MapGuide(Guide guide) => new(guide.Id.Value, guide.Orientation.ToString(), guide.Position);

    private sealed class Tree
    {
        public HashSet<LayerNode> Layers { get; } = new(ReferenceEqualityComparer.Instance);

        public int Depth { get; private set; }

        public void Add(LayerNode node, int depth)
        {
            Layers.Add(node);
            if (node is not GroupLayer group)
                return;
            Depth = Math.Max(Depth, depth);
            foreach (LayerNode child in group.Children)
                Add(child, depth + 1);
        }

        // A save puts the unknown layers back whose group is still there.
        public int CountWith(DfpUnknownNodeSidecar? unknownNodes)
        {
            if (unknownNodes is not { Entries.IsEmpty: false })
                return Layers.Count;
            var groups = Layers.OfType<GroupLayer>().Select(group => group.Id.Value).ToHashSet();
            return Layers.Count + unknownNodes.Entries.Count(entry => groups.Contains(entry.ParentId));
        }
    }

    // Stands for the file a surface goes to, where only its size matters.
    private sealed class SizeCheck : ISurfaceCollector
    {
        public const int Id = 0;

        public static readonly SizeCheck Instance = new();

        public int Register(TileSurface surface)
        {
            DocumentLimits.CheckDimensions(surface.Size.Width, surface.Size.Height);
            return Id;
        }

        public TilePlacement WriteTile(ReadOnlySpan<byte> tile) => throw new NotSupportedException();
    }

    // Refuses with the reader's own exceptions what a reader refuses in a manifest, so that a writer can ask before it
    // replaces a file with one that does not open.
    internal static void CheckReadable(DfpManifest manifest)
    {
        DocumentLimits.CheckDimensions(manifest.Canvas.Width, manifest.Canvas.Height);
        foreach (DfpSurfaceDto surface in manifest.Surfaces)
            DocumentLimits.CheckDimensions(surface.Width, surface.Height);
        DocumentLimits.CheckLayerCount(DfpReader.CountNodes(manifest.Root));
        CheckDocument(manifest);
        CheckNode(manifest.Root);
    }

    private static void CheckNode(DfpNodeDto node)
    {
        if (node is DfpUnknownDto unknown)
        {
            ManifestCaps.CheckUnknownParamBytes(unknown.Raw);
            return;
        }
        ReadCommon(node, mask: null);
        switch (node)
        {
            case DfpGroupDto group:
                foreach (DfpNodeDto child in group.Children)
                    CheckNode(child);
                break;
            case DfpAdjustmentDto adjustment:
                ReadAdjustment(adjustment);
                break;
            case DfpLiveFilterDto filter:
                ManifestCaps.CheckUnknownParamBytes(filter.Parameters);
                break;
            case DfpFillDto fill:
                ReadFill(fill.Content, fill.Name, static _ => { });
                break;
            case DfpTextDto text:
                ReadText(text.Content);
                break;
            case DfpShapeDto shape:
                ReadShape(shape.Content);
                break;
            case DfpPlacedDto placed:
                CheckTransform(placed);
                break;
        }
    }

    private static void CheckTransform(DfpPlacedDto placed)
    {
        Matrix3x2D at = placed.Transform;
        foreach (double value in (ReadOnlySpan<double>)[at.M11, at.M12, at.M21, at.M22, at.Tx, at.Ty])
        {
            if (!double.IsFinite(value))
                throw new MalformedFileException($"Layer {placed.Id} has a transform that is not finite.");
        }
    }

    // What holds for the document as a whole, before anything is built from it.
    private static void CheckDocument(DfpManifest manifest)
    {
        if (manifest.Root is not DfpGroupDto)
            throw new MalformedFileException("The .dfp manifest's root is not a group.");
        CheckPpi(manifest.Canvas.Ppi);
        ManifestCaps.CheckAlphaChannels(manifest.AlphaChannels.Length);
        foreach (DfpGuideDto guide in manifest.Guides)
            CheckGuide(guide);
        CheckTree(manifest.Root, 0, []);
    }

    private static void CheckPpi(double ppi)
    {
        if (!double.IsFinite(ppi) || ppi <= 0)
            throw new MalformedFileException($"The canvas declares {ppi} pixels per inch.");
    }

    private static void CheckGuide(DfpGuideDto guide)
    {
        if (!double.IsFinite(guide.Position))
            throw new MalformedFileException($"Guide {guide.Id} has no finite position.");
        ParseEnum<GuideOrientation>(guide.Orientation, "guide orientation");
    }

    private static void CheckTree(DfpNodeDto node, int depth, HashSet<uint> ids)
    {
        if (node is DfpUnknownDto)
            return;
        CheckId(node.Id, ids);
        if (node is not DfpGroupDto group)
            return;
        DocumentLimits.CheckGroupDepth(depth);
        foreach (DfpNodeDto child in group.Children)
            CheckTree(child, depth + 1, ids);
    }

    // An edit finds its layer by the id and replaces every node that has it, so two layers with one id become one.
    private static void CheckId(uint id, HashSet<uint> ids)
    {
        if (!ids.Add(id))
            throw new MalformedFileException($"Two layers have the id {id}.");
    }
}
