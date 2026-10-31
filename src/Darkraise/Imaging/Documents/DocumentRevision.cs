using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Documents;

public readonly record struct RevisionId(long Value);

public sealed class DocumentRevision
{
    private int _refCount;

    internal DocumentRevision(
        RevisionId id,
        SizeI canvas,
        double ppi,
        ColorDepth depth,
        DocumentColorType colorType,
        ColorProfileId profile,
        GroupLayer root,
        ImmutableArray<AlphaChannel> channels,
        ImmutableArray<Guide> guides,
        DocumentMetadata metadata,
        DocumentSelection selection,
        DevelopState? develop,
        long contentVersion,
        Transforms.TransformPreview? transformPreview = null,
        ImmutableArray<Slice> slices = default
    )
    {
        Id = id;
        CanvasSize = canvas;
        Ppi = ppi;
        Depth = depth;
        ColorType = colorType;
        Profile = profile;
        Root = root;
        AlphaChannels = channels;
        Guides = guides;
        Slices = slices.IsDefault ? [] : slices;
        Metadata = metadata;
        Selection = selection;
        Develop = develop;
        ContentVersion = contentVersion;
        Format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        _refCount = 1; // the publishing reference
        Root.AddRefSurfaces(); // pin every layer surface for the life of the revision
        foreach (var c in channels)
            c.Surface.Surface.AddRefAll();
        if (selection.Active.IsActive)
            selection.Active.Mask.Surface.AddRefAll();
        if (selection.Stored is not null)
            selection.Stored.Surface.AddRefAll();
        // A Quick Mask stroke's tiles exist in no other surface, so the revision has to own them.
        selection.QuickMask?.Mask.Surface.AddRefAll();
        // The develop source is pinned like any other surface the revision holds. It has to be: a
        // develop commit replaces the base layer's pixels, so from that revision on the pristine
        // source is no longer anywhere in the layer tree and the tree's own pin no longer covers it.
        // Unconditional on the source's concrete type: every DevelopSource carries its pixels in
        // memory, embedded or raw alike, so any develop state at all is pinned this way.
        develop?.Source.Pixels.AddRefAll();
        // A preview revision keeps what it samples alive for as long as a render can hold it.
        transformPreview?.Retain();
        TransformPreview = transformPreview;
    }

    public RevisionId Id { get; }
    public SizeI CanvasSize { get; }
    public double Ppi { get; }
    public TileFormat Format { get; }
    public ColorDepth Depth { get; }
    public DocumentColorType ColorType { get; }
    public ColorProfileId Profile { get; }
    public GroupLayer Root { get; }
    public ImmutableArray<AlphaChannel> AlphaChannels { get; }
    public ImmutableArray<Guide> Guides { get; }
    public ImmutableArray<Slice> Slices { get; }
    public DocumentMetadata Metadata { get; }
    public DocumentSelection Selection { get; } // doc 04 (Stage 4)
    public DevelopState? Develop { get; } // doc 15 (Stage 8)
    public long ContentVersion { get; }

    /// <summary>
    /// Set only on a volatile transform-preview revision. Nothing copies it: every command builds from its own
    /// revision's fields through <see cref="CommandContext.With"/>, which does not pass it, so a command run
    /// in the middle of a gesture can never publish it into history.
    /// </summary>
    internal Transforms.TransformPreview? TransformPreview { get; }

    internal int RefCount => Volatile.Read(ref _refCount);

    public LayerNode? FindLayer(LayerId id) => Find(Root, id);

    private static LayerNode? Find(LayerNode node, LayerId id)
    {
        if (node.Id == id)
            return node;
        if (node is GroupLayer g)
            foreach (var c in g.Children)
            {
                var r = Find(c, id);
                if (r is not null)
                    return r;
            }
        return null;
    }

    public LayerPath? PathOf(LayerId id)
    {
        var acc = ImmutableArray.CreateBuilder<int>();
        return Walk(Root, id, acc) ? new LayerPath(acc.ToImmutable()) : null;
    }

    private static bool Walk(LayerNode node, LayerId id, ImmutableArray<int>.Builder acc)
    {
        if (node is GroupLayer g)
            for (int i = 0; i < g.Children.Length; i++)
            {
                acc.Add(i);
                if (g.Children[i].Id == id || Walk(g.Children[i], id, acc))
                    return true;
                acc.RemoveAt(acc.Count - 1);
            }
        return false;
    }

    public int NodeCount => Count(Root);

    private static int Count(LayerNode n)
    {
        int t = 1;
        if (n is GroupLayer g)
            foreach (var c in g.Children)
                t += Count(c);
        return t;
    }

    internal bool TryRetain()
    {
        int c;
        do
        {
            c = Volatile.Read(ref _refCount);
            if (c == 0)
                return false; // already released to zero — must not resurrect a freed revision
        } while (Interlocked.CompareExchange(ref _refCount, c + 1, c) != c);
        return true;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _refCount) != 0)
            return;
        Root.ReleaseSurfaces();
        foreach (var c in AlphaChannels)
            c.Surface.Surface.ReleaseAll();
        if (Selection.Active.IsActive)
            Selection.Active.Mask.Surface.ReleaseAll();
        if (Selection.Stored is not null)
            Selection.Stored.Surface.ReleaseAll();
        Selection.QuickMask?.Mask.Surface.ReleaseAll();
        Develop?.Source.Pixels.ReleaseAll();
        TransformPreview?.Release();
    }

    /// <summary>
    /// This revision with a different develop state, every other node shared by reference. The id and
    /// content version carry over: nothing in the layer tree moved, only the parameters the composite
    /// provider reads off the revision it is handed.
    /// </summary>
    public DocumentRevision WithDevelop(DevelopState develop) =>
        new(
            Id,
            CanvasSize,
            Ppi,
            Depth,
            ColorType,
            Profile,
            Root,
            AlphaChannels,
            Guides,
            Metadata,
            Selection,
            develop,
            ContentVersion,
            slices: Slices
        );

    /// <summary>
    /// This revision with other slices, every other node shared by reference, in the manner of
    /// <see cref="WithDevelop"/>: the constructor pins the shared surfaces again, so the caller releases the
    /// revision it no longer keeps.
    /// </summary>
    public DocumentRevision WithSlices(ImmutableArray<Slice> slices) =>
        new(
            Id,
            CanvasSize,
            Ppi,
            Depth,
            ColorType,
            Profile,
            Root,
            AlphaChannels,
            Guides,
            Metadata,
            Selection,
            Develop,
            ContentVersion,
            slices: slices
        );

    /// <summary>
    /// <paramref name="owned"/> unchanged for null; otherwise its copy with <paramref name="slices"/>, after
    /// releasing <paramref name="owned"/>, so the caller owns exactly one revision either way.
    /// </summary>
    internal static DocumentRevision ReplaceSlices(DocumentRevision owned, ImmutableArray<Slice>? slices)
    {
        if (slices is not { } replacement)
            return owned;
        var next = owned.WithSlices(replacement);
        owned.Release();
        return next;
    }

    internal DocumentRevision WithTransformPreview(Transforms.TransformPreview preview, RevisionId id, long contentVersion) =>
        new(
            id,
            CanvasSize,
            Ppi,
            Depth,
            ColorType,
            Profile,
            Root,
            AlphaChannels,
            Guides,
            Metadata,
            Selection,
            Develop,
            contentVersion,
            preview,
            Slices
        );

    internal static DocumentRevision CreateInitial(
        RevisionId id,
        SizeI canvas,
        double ppi,
        ColorDepth depth,
        ColorProfileId profile,
        GroupLayer root,
        DocumentMetadata? metadata = null
    ) =>
        new(
            id,
            canvas,
            ppi,
            depth,
            DocumentColorType.Rgb,
            profile,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            metadata ?? DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            (long)root.ContentVersion
        );
}
