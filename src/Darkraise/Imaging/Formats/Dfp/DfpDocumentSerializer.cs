using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Dfp;

// The revision <-> manifest mapping (doc 10 §Data structures, Task 8). It walks a pinned DocumentRevision
// depth-first, projecting every LayerNode subtype onto the frozen Task-7 DTO graph and streaming each
// surface's tiles into an ISurfaceCollector (uniform tiles inline into the map, everything else is encoded
// into the chunk stream), then rebuilds a live revision from a manifest via an ITileResolver.
//
// SurfaceId order (the determinism contract): surfaces register during a fixed pre-order DFS of the tree —
// within each node the MASK surface registers before the node's own content surface, children in stored
// (bottom->top) order — then alpha-channel surfaces in array order, then the develop source last of all.
// Registration dedupes by reference, so a surface shared across layers gets one stable id and its tiles are
// recorded exactly once. Two serializations of the same revision therefore assign identical ids and emit
// byte-identical manifests.
internal sealed class DfpDocumentSerializer : IDocumentSerializer
{
    // A placed/linked layer whose content carries no source pixels records this sentinel instead of a
    // surface id; the read side rebuilds it as an empty carrier.
    private const int NoSurface = -1;

    private static readonly ShapeContent EmptyShape = new(
        new RectangleGeometry(default, 0),
        Fill: null,
        Stroke: null,
        Matrix3x2D.Identity
    );

    public DfpManifest ToManifest(
        DocumentRevision revision,
        ISurfaceCollector surfaces,
        DfpUnknownNodeSidecar? unknownNodes = null
    )
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(surfaces);

        var entries = ImmutableArray.CreateBuilder<DfpTileEntry>();
        var surfaceDtos = ImmutableArray.CreateBuilder<DfpSurfaceDto>();
        var recorded = new HashSet<int>();
        var root = (DfpGroupDto)MapNode(revision.Root, surfaces, entries, surfaceDtos, recorded);

        // Re-emit any unknown nodes the caller carried from open (doc 10 §Versioning): splice each back into
        // its recorded parent group at its recorded index so a load→edit→save round-trip preserves it.
        if (unknownNodes is { Entries.IsEmpty: false })
        {
            var byParent = new Dictionary<uint, List<DfpUnknownNodeEntry>>();
            foreach (var entry in unknownNodes.Entries)
            {
                if (!byParent.TryGetValue(entry.ParentId, out var list))
                {
                    list = new List<DfpUnknownNodeEntry>();
                    byParent[entry.ParentId] = list;
                }
                list.Add(entry);
            }
            foreach (var list in byParent.Values)
                list.Sort(static (a, b) => a.Index.CompareTo(b.Index));
            root = (DfpGroupDto)SpliceUnknownNodes(root, byParent);
        }

        var alpha = ImmutableArray.CreateBuilder<DfpAlphaChannelDto>(revision.AlphaChannels.Length);
        foreach (var c in revision.AlphaChannels)
        {
            int surfaceId = RegisterAndRecord(c.Surface.Surface, surfaces, entries, surfaceDtos, recorded);
            alpha.Add(new DfpAlphaChannelDto(c.Id.Value, c.Name, surfaceId));
        }

        // Last in the registration order (the determinism contract above), so entering Develop cannot
        // renumber a single surface the layer tree or the alpha channels already own.
        var develop = MapDevelop(revision, unknownNodes?.PreservedDevelop, surfaces, entries, surfaceDtos, recorded);

        var guides = ImmutableArray.CreateBuilder<DfpGuideDto>(revision.Guides.Length);
        foreach (var g in revision.Guides)
            guides.Add(new DfpGuideDto(g.Id.Value, g.Orientation.ToString(), g.Position));

        DfpSliceDto[]? slices = revision.Slices.IsEmpty
            ? null
            : revision
                .Slices.Select(s => new DfpSliceDto(s.Id.Value, s.Name, s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height))
                .ToArray();

        var canvas = new DfpCanvas(
            revision.CanvasSize.Width,
            revision.CanvasSize.Height,
            revision.Ppi,
            revision.Depth.ToString(),
            revision.ColorType.ToString(),
            revision.Depth == ColorDepth.Bpc16 ? "U16" : "U8",
            revision.Profile.Name
        );

        // Place can insert a source at a depth the document does not use (an 8-bit file into a 16-bit
        // document), and the compositor converts between the two rather than resampling the source. A
        // reader that resolves every content surface at the canvas depth decodes such a surface into a
        // wrongly-sized buffer and rejects the whole file as malformed, so this is a structural break and
        // bumps minReader (doc 10 §Versioning policy) — an older build then names the version instead.
        int reader = HasOffDepthContentSurface(surfaceDtos, revision.Depth) ? 2 : 1;

        var manifest = new DfpManifest
        {
            Version = reader,
            MinReader = reader,
            Canvas = canvas,
            Root = root,
            AlphaChannels = alpha.ToImmutable(),
            Guides = guides.ToImmutable(),
            Slices = slices,
            Metadata = null,
            Develop = develop,
            Surfaces = surfaceDtos.ToImmutable(),
            TileMap = new DfpTileMap(entries.ToImmutable()),
        };
        return unknownNodes?.ForeignFields is { } foreign ? foreign.Restore(manifest) : manifest;
    }

    private static DfpNodeDto MapNode(
        LayerNode node,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    )
    {
        var mask = MapMask(node.Mask, s, e, surf, recorded);
        DfpNodeDto dto = node switch
        {
            GroupLayer g => new DfpGroupDto { Children = MapChildren(g, s, e, surf, recorded) },
            RasterLayer r => new DfpRasterDto
            {
                SurfaceId = RegisterAndRecord(r.Surface, s, e, surf, recorded),
                OffsetX = r.Offset.X,
                OffsetY = r.Offset.Y,
            },
            AdjustmentLayer a => new DfpAdjustmentDto
            {
                AdjustmentKind = a.Kind.ToString(),
                Parameters = SerializeAdjustment(a.Parameters),
            },
            // LiveFilterContent is an opaque Stage-9 stub with no persisted kind/params in M1; DfpForeignFields puts
            // back those a file came with.
            LiveFilterLayer => new DfpLiveFilterDto { FilterKind = string.Empty, Parameters = null },
            FillLayer fl => new DfpFillDto { Content = SerializeFill(fl.Fill) },
            TextLayer t => new DfpTextDto
            {
                Content = JsonSerializer.SerializeToElement(t.Content, DfpJsonContext.Default.TextContent),
            },
            ShapeLayer sh => new DfpShapeDto
            {
                Content = JsonSerializer.SerializeToElement(sh.Content, DfpJsonContext.Default.ShapeContent),
            },
            // LinkedLayer derives from PlacedLayer, so it must be matched first.
            LinkedLayer ln => new DfpLinkedDto
            {
                SourceSurfaceId = MapPlacedSource(ln.Content, s, e, surf, recorded),
                Transform = ln.Content.Transform,
                SourcePath = ln.LinkPath,
            },
            PlacedLayer p => new DfpPlacedDto
            {
                SourceSurfaceId = MapPlacedSource(p.Content, s, e, surf, recorded),
                Transform = p.Content.Transform,
            },
            _ => throw new NotSupportedException($"Unmapped layer node type '{node.GetType().Name}'."),
        };
        return WithCommon(dto, node, mask);
    }

    private static int MapPlacedSource(
        PlacedContent content,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    ) => content.Source is { } source ? RegisterAndRecord(source, s, e, surf, recorded) : NoSurface;

    private static ImmutableArray<DfpNodeDto> MapChildren(
        GroupLayer g,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    )
    {
        if (g.Children.IsEmpty)
            return ImmutableArray<DfpNodeDto>.Empty;
        var b = ImmutableArray.CreateBuilder<DfpNodeDto>(g.Children.Length);
        foreach (var child in g.Children)
            b.Add(MapNode(child, s, e, surf, recorded));
        return b.ToImmutable();
    }

    // Re-insert preserved unknown nodes (doc 10 §Versioning) into the mapped tree. A node is placed among
    // its recorded parent group's children at its recorded index, clamped to the current child count because
    // an edit may have added or removed known siblings; a parent's nodes are inserted in ascending-index
    // order (pre-sorted by the caller) so their original interleaving is restored. An unknown node whose
    // recorded parent group no longer exists — deleted after load — is dropped with it, which is correct: it
    // lived inside that group. Recursion runs before insertion so a nested group receives its own unknowns.
    private static DfpNodeDto SpliceUnknownNodes(DfpNodeDto node, Dictionary<uint, List<DfpUnknownNodeEntry>> byParent)
    {
        if (node is not DfpGroupDto group)
            return node;

        ImmutableArray<DfpNodeDto>.Builder? rebuilt = null;
        for (int i = 0; i < group.Children.Length; i++)
        {
            var spliced = SpliceUnknownNodes(group.Children[i], byParent);
            if (!ReferenceEquals(spliced, group.Children[i]))
            {
                rebuilt ??= group.Children.ToBuilder();
                rebuilt[i] = spliced;
            }
        }

        if (byParent.TryGetValue(group.Id, out var mine))
        {
            var withUnknowns = rebuilt ?? group.Children.ToBuilder();
            foreach (var entry in mine)
                withUnknowns.Insert(Math.Min(entry.Index, withUnknowns.Count), entry.Node);
            return group with { Children = withUnknowns.ToImmutable() };
        }

        return rebuilt is null ? group : group with { Children = rebuilt.ToImmutable() };
    }

    private static DfpMaskDto? MapMask(
        LayerMask? mask,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    )
    {
        if (mask is null)
            return null;
        int surfaceId = RegisterAndRecord(mask.Surface.Surface, s, e, surf, recorded);
        return new DfpMaskDto(surfaceId, mask.DefaultValue, mask.Offset.X, mask.Offset.Y, mask.Enabled, mask.LinkedToLayer);
    }

    // The develop section (doc 15 §3.7, D30). The pristine source persists as an ordinary surface in the
    // tile map: registration dedupes by reference, so before the first commit -- when the capture still IS
    // the base layer's surface -- the two share one id and one copy of the tiles instead of doubling the
    // file, and the read side gets that sharing back for free.
    private static DfpDevelopDto? MapDevelop(
        DocumentRevision revision,
        DfpDevelopDto? preserved,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    )
    {
        // A section the load could not materialise rides back out, the same promise DfpUnknownNodeSidecar
        // keeps for unknown nodes. Without it, opening a v0.19 file with a raw develop source and saving
        // it would delete that document's whole recipe -- the path and hash of the negative included --
        // and nothing in the file would be left to recover it from.
        //
        // EmbeddedSurfaceId is the one member that CANNOT ride out verbatim. Ids are assigned by
        // registration order in THIS pass (ISurfaceCollector.Register), and a section carried here was
        // never materialised, so its surface is not in the revision and nothing re-registers it. Copying
        // the old file's number forward would point it at whatever this pass happens to number the same
        // -- a layer added since the open resolves at that id and becomes the develop source, silently,
        // with the right size and format and the wrong picture. Blanking it keeps the recipe and turns
        // the loss into the DevelopSourceMissing warning the read side already raises. A silent wrong
        // source is worse than a loud absent one, which is the whole reason this is not left verbatim.
        if (revision.Develop is not { } state)
            return preserved is null
                ? null
                : preserved with
                {
                    Source = preserved.Source is { } source
                        ? source with
                        {
                            EmbeddedSurfaceId = null,
                            Camera = PreservedCamera(source.Camera),
                        }
                        : null,
                };
        var sourceDto = state.Source switch
        {
            EmbeddedSource embedded => new DfpDevelopSourceDto(
                "embedded",
                Path: null,
                Sha256: null,
                EmbeddedSurfaceId: RegisterAndRecord(embedded.Pixels, s, e, surf, recorded)
            ),
            // Path and Sha256 are DURABLE, not one-save: since v0.23 ReadDevelop rebuilds a
            // RawFileSource from this section rather than collapsing every source to an EmbeddedSource,
            // so a document opened from a raw file takes this arm again on its next save and keeps its
            // link to the negative across any number of open-save cycles. The camera block beside them
            // is what makes the pixels interpretable on the way back in; see DfpRawCameraDto.
            RawFileSource raw => new DfpDevelopSourceDto(
                "raw",
                Path: raw.Path,
                Sha256: raw.Sha256,
                EmbeddedSurfaceId: RegisterAndRecord(raw.Pixels, s, e, surf, recorded)
            )
            {
                Camera = WritableCamera(
                    new DfpRawCameraDto(
                        raw.Camera.CamMul,
                        raw.Camera.PreMul,
                        raw.Camera.RgbCam,
                        raw.Camera.Make,
                        raw.Camera.Model
                    )
                ),
            },
            _ => throw new NotSupportedException($"Unmapped develop source '{state.Source.GetType().Name}'."),
        };
        return new DfpDevelopDto(MapDevelopParameters(state), sourceDto, state.BaseLayerId.Value, state.SchemaToWrite)
        {
            CommittedSha256 = state.CommittedPixelsHash,
            Geometry = state.Geometry.IsIdentity
                ? null
                : new DfpDevelopGeometryDto(
                    (int)state.Geometry.Orientation,
                    state.Geometry.AngleDegrees,
                    state.Geometry.Origin.X,
                    state.Geometry.Origin.Y
                ),
            BaseShape = state.BaseShape is { } shape
                ? new DfpBaseShapeDto(
                    shape.Offset.X,
                    shape.Offset.Y,
                    shape.Size.Width,
                    shape.Size.Height,
                    FormatToken(shape.Format)
                )
                : null,
            Unknown = UnknownDevelopMembers(state.PersistedSection),
        };
    }

    /// <summary>
    /// The LIVE arm's camera block, serialized into the opaque element the DTO now carries, or null.
    /// The on-disk shape is unchanged by that indirection: the same record, through the same context,
    /// produces the same member names and the same values it produced as a typed member.
    ///
    /// <para>System.Text.Json refuses outright to write an infinity, so a single non-finite entry here
    /// does not produce a slightly wrong file -- it throws out of the writer and the save FAILS, on a
    /// document that opened without complaint. Dropping the block trades a value nothing could use
    /// (the read side rejects a non-finite camera anyway) for a document that still saves, and what is
    /// lost is only the colour: the path and hash of the negative ride out untouched beside it.</para>
    /// </summary>
    private static JsonElement? WritableCamera(DfpRawCameraDto? camera)
    {
        if (camera is null || !IsWritableCamera(camera))
            return null;
        return JsonSerializer.SerializeToElement(camera, DfpJsonContext.Default.DfpRawCameraDto);
    }

    /// <summary>
    /// The PRESERVED arm's camera block: one read verbatim off an untrusted file, on a section this
    /// build could not materialise. It rides back out as it came in, exactly as
    /// <see cref="DfpDevelopDto.Parameters"/> does -- but only after the same finiteness screen the
    /// live arm passes, because a block whose numbers overflow Single still throws out of the writer
    /// and would turn a document that opened cleanly into one that can never be saved.
    ///
    /// <para>A block this build cannot even parse is dropped rather than re-emitted. That is the one
    /// place the element is not passed through, and it is deliberate: the reader already treats such a
    /// block as no colour at all, so carrying it forward preserves nothing but the fault.</para>
    /// </summary>
    private static JsonElement? PreservedCamera(JsonElement? camera)
    {
        if (camera is not { } element)
            return null;
        try
        {
            return
                JsonSerializer.Deserialize(element, DfpJsonContext.Default.DfpRawCameraDto) is { } parsed
                && IsWritableCamera(parsed)
                ? element
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsWritableCamera(DfpRawCameraDto camera) =>
        AllFinite(camera.CamMul) && AllFinite(camera.PreMul) && AllFinite(camera.RgbCam);

    private static bool AllFinite(float[]? values)
    {
        if (values is null)
            return true;
        foreach (var value in values)
            if (!float.IsFinite(value))
                return false;
        return true;
    }

    /// <summary>
    /// The members this build owns, re-emitted from the typed record, with anything a NEWER version
    /// wrote spliced back in (doc 10 §Versioning: unknown fields ignored-but-preserved). Without the
    /// splice an open-save cycle here would silently strip a later version's additive parameter group
    /// from a file this build never meant to rewrite.
    ///
    /// <para>⚠ THE ALLOWLIST IS LOAD-BEARING, and the absence-means-newer-version reasoning it replaces
    /// was wrong the moment a member of this build's own could be absent. The context omits nulls, so
    /// clearing <see cref="DevelopParameters.CameraProfileId"/> -- the first null-omitted top-level
    /// member the record has ever had -- produces a `known` object without it, and a splice that reads
    /// every absence as "a newer build wrote this" would restore the identity the person just removed.
    /// The persisted section rides across parameter edits, so an ordinary session reaches it: choosing
    /// the embedded matrix on a reopened document would silently do nothing. A member this build OWNS
    /// is therefore deleted by its absence; only a member it does not own is preserved by its
    /// presence.</para>
    /// </summary>
    private static JsonElement MapDevelopParameters(DevelopState state)
    {
        var known = JsonSerializer.SerializeToElement(state.Parameters, DevelopJsonContext.Default.DevelopParameters);
        if (
            state.PersistedSection is not { ValueKind: JsonValueKind.Object } section
            || !section.TryGetProperty("parameters", out var stored)
            || stored.ValueKind != JsonValueKind.Object
        )
            return known;

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var member in known.EnumerateObject())
                member.WriteTo(writer);
            foreach (var member in stored.EnumerateObject())
                if (Array.IndexOf(KnownDevelopParameterMembers, member.Name) < 0 && !known.TryGetProperty(member.Name, out _))
                    member.WriteTo(writer);
            writer.WriteEndObject();
        }
        using var doc = JsonDocument.Parse(buffer.WrittenMemory);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Every member of <see cref="DevelopParameters"/> this build owns, in the wire spelling the
    /// develop context writes. Absence of one of these in a freshly serialised object means the value
    /// was CLEARED, never that a newer version wrote it -- which is why a name that does NOT belong
    /// here is as dangerous as a missing one: it would make a future build's member of that name
    /// droppable on save. <c>TheKnownParameterMembers_AreExactlyThePropertiesOfTheRecord</c> holds this
    /// list against the record's own properties in BOTH directions, so neither a member added without
    /// updating it nor a stale name left behind can pass.
    /// </summary>
    internal static readonly string[] KnownDevelopParameterMembers =
    [
        "whiteBalance",
        "tone",
        "presence",
        "cameraProfileId",
        "cameraProfileBytes",
        // v0.30. Omitted at their defaults, so their absence means CLEARED -- which is exactly why they
        // must be listed: unlisted, a reset curve would be spliced back from the stored section.
        "toneCurve",
        "hsl",
        // v0.35, omitted at its default for the same reason.
        "detail",
        // v0.36, omitted at its default for the same reason.
        "effects",
        // Spec §7.2, omitted at None for the same reason.
        "disabledSections",
        // Derived, and on the wire since v0.18 -- an included member whose empty init drops what a read gives it.
        // It is always present in a freshly serialised object, so the splice never reaches it; it is
        // named here so the drift test above holds against what the record actually writes.
        "isIdentity",
    ];

    private static readonly string[] KnownDevelopMembers =
    [
        "parameters",
        "source",
        "baseLayerId",
        "schemaVersion",
        "committedSha256",
        "geometry",
        "baseShape",
    ];

    // The section-level counterpart of the parameter splice above: a sibling of "parameters" this build
    // has no property for rides back out through the DTO's extension data.
    private static Dictionary<string, JsonElement>? UnknownDevelopMembers(JsonElement? section)
    {
        if (section is not { ValueKind: JsonValueKind.Object } obj)
            return null;
        Dictionary<string, JsonElement>? extra = null;
        foreach (var member in obj.EnumerateObject())
        {
            if (Array.IndexOf(KnownDevelopMembers, member.Name) >= 0)
                continue;
            extra ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            extra[member.Name] = member.Value.Clone();
        }
        return extra;
    }

    private static DfpNodeDto WithCommon(DfpNodeDto dto, LayerNode node, DfpMaskDto? mask) =>
        dto with
        {
            Id = node.Id.Value,
            Name = node.Name,
            Visible = node.IsVisible,
            Opacity = node.Opacity,
            FillOpacity = node.FillOpacity,
            BlendMode = node.BlendMode.ToString(),
            Locks = (byte)node.Locks,
            ClipsToBelow = node.ClipsToBelow,
            Mask = mask,
            Effects = MapEffects(node.Effects),
        };

    private static ImmutableArray<DfpEffectDto> MapEffects(LayerEffectStack stack)
    {
        if (stack.IsEmpty)
            return ImmutableArray<DfpEffectDto>.Empty;
        var b = ImmutableArray.CreateBuilder<DfpEffectDto>(stack.Count);
        foreach (var effect in stack.Effects)
            b.Add(
                effect switch
                {
                    DropShadowEffect d => new DfpEffectDto(
                        "DropShadow",
                        JsonSerializer.SerializeToElement(d, DfpJsonContext.Default.DropShadowEffect)
                    ),
                    OuterGlowEffect o => new DfpEffectDto(
                        "OuterGlow",
                        JsonSerializer.SerializeToElement(o, DfpJsonContext.Default.OuterGlowEffect)
                    ),
                    StrokeEffect st => new DfpEffectDto(
                        "Stroke",
                        JsonSerializer.SerializeToElement(st, DfpJsonContext.Default.StrokeEffect)
                    ),
                    _ => throw new NotSupportedException($"Unmapped layer effect '{effect.GetType().Name}'."),
                }
            );
        return b.ToImmutable();
    }

    // Walk the surface's tile grid once: a solid tile inlines into the map (Encoding=Uniform + its packed
    // value, no chunk bytes), but a tile of zeros is left out, because a reader takes an absent tile as zeros and the
    // map of a large document with many empty layers would not fit the manifest's cap; every other tile is streamed through the collector's codec and recorded with
    // its placement. A surface already recorded (shared by reference) keeps its id but is not walked again.
    private static int RegisterAndRecord(
        TileSurface surface,
        ISurfaceCollector s,
        ImmutableArray<DfpTileEntry>.Builder e,
        ImmutableArray<DfpSurfaceDto>.Builder surf,
        HashSet<int> recorded
    )
    {
        int id = s.Register(surface);
        if (!recorded.Add(id))
            return id;
        surf.Add(new DfpSurfaceDto(id, surface.Size.Width, surface.Size.Height, FormatToken(surface.Format)));
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            var index = new TileIndex(tx, ty);
            if (surface.TryGetUniform(index, out ulong value))
            {
                if (value != 0)
                    e.Add(new DfpTileEntry(id, tx, ty, "Uniform", -1, 0, 0, 0, value));
                continue;
            }
            using var lease = surface.ReadTile(index);
            var placed = s.WriteTile(lease.Pixels);
            e.Add(
                new DfpTileEntry(
                    id,
                    tx,
                    ty,
                    placed.Encoding.ToString(),
                    placed.Chunk,
                    placed.Offset,
                    placed.Length,
                    placed.Crc32,
                    0
                )
            );
        }
        return id;
    }

    // Only Bgra surfaces are considered: masks and alpha channels are Alpha8 by invariant at every depth,
    // and every reader resolves them as such, so their token never matches the canvas and never means the
    // file needs a newer reader.
    private static bool HasOffDepthContentSurface(ImmutableArray<DfpSurfaceDto>.Builder surfaces, ColorDepth canvasDepth)
    {
        string canvasToken = FormatToken(ColorMapping.ToTileFormat(canvasDepth));
        foreach (var surface in surfaces)
        {
            if (
                surface.Format.StartsWith("Bgra", StringComparison.Ordinal)
                && !string.Equals(surface.Format, canvasToken, StringComparison.Ordinal)
            )
                return true;
        }
        return false;
    }

    // Stable channels+depth token for the surface table (Bgra8 | Bgra16 | Alpha8 | Alpha16): the record
    // struct's own ToString would emit an unstable member dump, so encode the two enums explicitly.
    private static string FormatToken(TileFormat format)
    {
        string channels = format.Channels == TileChannels.Alpha ? "Alpha" : "Bgra";
        string depth = format.Depth == PixelDepth.Unorm16 ? "16" : "8";
        return channels + depth;
    }

    private static JsonElement SerializeAdjustment(AdjustmentParameters p) =>
        p switch
        {
            CurvesParameters c => JsonSerializer.SerializeToElement(c, DfpJsonContext.Default.CurvesParameters),
            LevelsParameters l => JsonSerializer.SerializeToElement(l, DfpJsonContext.Default.LevelsParameters),
            HueSaturationParameters h => JsonSerializer.SerializeToElement(h, DfpJsonContext.Default.HueSaturationParameters),
            BrightnessContrastParameters bc => JsonSerializer.SerializeToElement(
                bc,
                DfpJsonContext.Default.BrightnessContrastParameters
            ),
            ExposureParameters ex => JsonSerializer.SerializeToElement(ex, DfpJsonContext.Default.ExposureParameters),
            VibranceParameters vb => JsonSerializer.SerializeToElement(vb, DfpJsonContext.Default.VibranceParameters),
            ColorBalanceParameters cb => JsonSerializer.SerializeToElement(cb, DfpJsonContext.Default.ColorBalanceParameters),
            BlackAndWhiteParameters bw => JsonSerializer.SerializeToElement(bw, DfpJsonContext.Default.BlackAndWhiteParameters),
            InvertParameters iv => JsonSerializer.SerializeToElement(iv, DfpJsonContext.Default.InvertParameters),
            _ => throw new NotSupportedException(
                $"Adjustment '{p.Kind}' has no M1 parameter serializer (tier-2 lands in Stage 9)."
            ),
        };

    // FillContent moves through the manifest as an opaque JsonElement (doc-10 canon #2): the concrete carrier
    // is emitted reflection-free via the Task-8 fill context and wrapped with a "fillKind" discriminator, so
    // the frozen format schema stays free of typed FillContent (de)serialization.
    private static JsonElement SerializeFill(FillContent fill)
    {
        string kind;
        JsonElement value;
        switch (fill)
        {
            case FillContent.SolidFill solid:
                kind = "solid";
                value = JsonSerializer.SerializeToElement(solid, DfpFillJsonContext.Default.SolidFill);
                break;
            case FillContent.GradientFill gradient:
                kind = "gradient";
                value = JsonSerializer.SerializeToElement(gradient, DfpFillJsonContext.Default.GradientFill);
                break;
            default:
                throw new NotSupportedException($"Unmapped fill content '{fill.GetType().Name}'.");
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("fillKind", kind);
            writer.WritePropertyName("value");
            value.WriteTo(writer);
            writer.WriteEndObject();
        }
        using var doc = JsonDocument.Parse(buffer.WrittenMemory);
        return doc.RootElement.Clone();
    }

    public DocumentRevision FromManifest(
        DfpManifest manifest,
        ITileResolver tiles,
        Action<ImportWarning> warn,
        out DfpUnknownNodeSidecar unknownNodes,
        DocumentMetadata? metadata = null,
        Formats.Dcp.ICameraProfileResolver? cameraProfiles = null,
        Formats.Raw.IRawDecoder? rawDecoder = null,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(warn);

        var canvas = new SizeI(manifest.Canvas.Width, manifest.Canvas.Height);
        CheckDocument(manifest);
        var depth = ParseEnum<ColorDepth>(manifest.Canvas.ColorDepth, "colour depth");
        var colorType = ParseEnum<DocumentColorType>(manifest.Canvas.ColorType, "colour type");
        var rasterFormat = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        var surfaces = BuildSurfaceTable(manifest.Surfaces);

        // Unknown-node capture (doc 10 §Versioning): each unrecognized node is dropped from the editable
        // tree but recorded here with its position so a later save re-emits it verbatim (see the sidecar).
        var unknown = ImmutableArray.CreateBuilder<DfpUnknownNodeEntry>();
        var root = (GroupLayer)Rebuild(manifest.Root, canvas, surfaces, rasterFormat, tiles, warn, unknown);

        var channels = ImmutableArray.CreateBuilder<AlphaChannel>(manifest.AlphaChannels.Length);
        foreach (var c in manifest.AlphaChannels)
        {
            var surface = tiles.Resolve(c.SurfaceId, SurfaceSize(surfaces, c.SurfaceId, canvas), TileFormat.Alpha8);
            channels.Add(new AlphaChannel(new ChannelId(c.Id), c.Name, MaskSurface.FromSurface(surface)));
        }

        var guides = ImmutableArray.CreateBuilder<Guide>(manifest.Guides.Length);
        foreach (var g in manifest.Guides)
            guides.Add(new Guide(new GuideId(g.Id), ParseEnum<GuideOrientation>(g.Orientation, "guide orientation"), g.Position));

        var slices = ReadSlices(manifest.Slices, warn);

        var develop = ReadDevelop(
            manifest,
            canvas,
            surfaces,
            rasterFormat,
            tiles,
            root,
            warn,
            cameraProfiles,
            rawDecoder,
            out var preservedDevelop,
            ct
        );
        var foreign = DfpForeignFields.Of(manifest);
        unknownNodes =
            unknown.Count == 0 && preservedDevelop is null && foreign is null
                ? DfpUnknownNodeSidecar.Empty
                : new DfpUnknownNodeSidecar
                {
                    Entries = unknown.ToImmutable(),
                    PreservedDevelop = preservedDevelop,
                    ForeignFields = foreign,
                };

        return new DocumentRevision(
            new RevisionId(0),
            canvas,
            manifest.Canvas.Ppi,
            depth,
            colorType,
            new ColorProfileId(manifest.Canvas.ProfileRef),
            root,
            channels.ToImmutable(),
            guides.ToImmutable(),
            metadata ?? DocumentMetadata.Empty,
            DocumentSelection.Empty,
            develop,
            contentVersion: 0,
            slices: slices
        );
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
        }
    }

    // What holds for the document as a whole, before anything is built from it.
    private static void CheckDocument(DfpManifest manifest)
    {
        if (manifest.Root is not DfpGroupDto)
            throw new MalformedFileException("The .dfp manifest's root is not a group.");
        if (!double.IsFinite(manifest.Canvas.Ppi) || manifest.Canvas.Ppi <= 0)
            throw new MalformedFileException($"The canvas declares {manifest.Canvas.Ppi} pixels per inch.");
        ManifestCaps.CheckAlphaChannels(manifest.AlphaChannels.Length);
        foreach (DfpGuideDto guide in manifest.Guides)
        {
            if (!double.IsFinite(guide.Position))
                throw new MalformedFileException($"Guide {guide.Id} has no finite position.");
        }
        CheckLayerIds(manifest.Root, []);
    }

    // An edit finds its layer by the id and replaces every node that has it, so two layers with one id become one.
    private static void CheckLayerIds(DfpNodeDto node, HashSet<uint> seen)
    {
        if (node is DfpUnknownDto)
            return;
        if (!seen.Add(node.Id))
            throw new MalformedFileException($"Two layers have the id {node.Id}.");
        if (node is DfpGroupDto group)
        {
            foreach (DfpNodeDto child in group.Children)
                CheckLayerIds(child, seen);
        }
    }

    // Enum.Parse alone takes any number, also one no member has.
    private static T ParseEnum<T>(string token, string what)
        where T : struct, Enum =>
        Enum.TryParse(token, out T value) && Enum.IsDefined(value)
            ? value
            : throw new MalformedFileException($"The {what} '{ForWarning(token)}' is not a known one.");

    private static ImmutableArray<Slice> ReadSlices(DfpSliceDto[]? slices, Action<ImportWarning> warn)
    {
        var kept = ImmutableArray.CreateBuilder<Slice>();
        var keptIds = new HashSet<uint>();
        foreach (DfpSliceDto? s in slices ?? [])
        {
            if (s is null)
            {
                warn(new ImportWarning(ImportWarningKind.SliceDropped, "An empty slice entry was dropped."));
                continue;
            }
            string? reason =
                s.Name is null ? "it has no name"
                : s.Width < 0 || s.Height < 0 ? "its size is negative"
                : (long)s.X + s.Width > int.MaxValue || (long)s.Y + s.Height > int.MaxValue
                    ? "it reaches past the largest coordinate"
                : keptIds.Contains(s.Id) ? "its id repeats an earlier slice"
                : null;
            if (reason is null)
            {
                keptIds.Add(s.Id);
                kept.Add(new Slice(new SliceId(s.Id), s.Name!, new RectI(s.X, s.Y, s.Width, s.Height)));
                continue;
            }
            string slice = s.Name is null ? $"Slice {s.Id}" : $"Slice {s.Id} \"{ForWarning(s.Name)}\"";
            warn(new ImportWarning(ImportWarningKind.SliceDropped, $"{slice} was dropped: {reason}."));
        }
        return kept.ToImmutable();
    }

    // The name comes from an untrusted file and the warning goes to a line-based log.
    private static string ForWarning(string name)
    {
        const int MaxLength = 64;
        int kept = name.Length > MaxLength && char.IsHighSurrogate(name[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
        string cut = name.Length > MaxLength ? name[..kept] + "…" : name;
        return string.Concat(cut.Select(c => BreaksALogLine(c) ? ' ' : c));
    }

    // Format covers the bidi overrides, which could make a logged line read as something else.
    private static bool BreaksALogLine(char c) =>
        char.IsControl(c)
        || char.GetUnicodeCategory(c)
            is UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.Format;

    // The develop section, read back (doc 15 §3.7). Everything that can go wrong here is a WARNING and
    // never a failed open: the picture is baked into the base layer, so the document is whole without the
    // recipe, and failing over a recipe this build cannot parse would lose the image to save the recipe.
    // Every path that declines to build a state hands the section out through `preserved` so the next save
    // re-emits it instead of deleting it.
    private static DevelopState? ReadDevelop(
        DfpManifest manifest,
        SizeI canvas,
        Dictionary<int, DfpSurfaceDto>? surfaces,
        TileFormat rasterFormat,
        ITileResolver tiles,
        GroupLayer root,
        Action<ImportWarning> warn,
        Formats.Dcp.ICameraProfileResolver? cameraProfiles,
        Formats.Raw.IRawDecoder? rawDecoder,
        out DfpDevelopDto? preserved,
        CancellationToken ct
    )
    {
        preserved = null;
        if (manifest.Develop is not { } dto)
            return null;

        // Both kinds this build knows carry their pristine pixels as an ordinary surface, so both run
        // the whole method below -- the schema gate, the parameter parse and Validate, the surface
        // resolve, VerifyCommittedPixels and the profile lookup. They part company only at the last
        // step, where a raw section additionally rebuilds the camera's colour. Any OTHER kind is a
        // stack a newer writer invented, and the user is told it went unread.
        if (dto.Source is not { } section)
        {
            preserved = dto;
            warn(DevelopDropped("they name no source"));
            return null;
        }
        bool isRaw = string.Equals(section.Kind, "raw", StringComparison.Ordinal);
        if (!isRaw && !string.Equals(section.Kind, "embedded", StringComparison.Ordinal))
        {
            preserved = dto;
            warn(DevelopDropped($"their source kind '{section.Kind}' is not one it can read"));
            return null;
        }

        // SchemaVersion exists to say the MEANING of these parameters changed, so a future schema's
        // numbers must not be run through this version's semantics. Silently reinterpreting them would
        // not just render wrong: the first commit bakes the misreading into the base layer's pixels, and
        // no undo reaches back across a reopen.
        if (dto.SchemaVersion > DevelopState.CurrentSchemaVersion)
        {
            preserved = dto;
            warn(
                DevelopDropped(
                    $"they use develop schema {dto.SchemaVersion}, newer than the "
                        + $"{DevelopState.CurrentSchemaVersion} this version understands"
                )
            );
            return null;
        }

        if (section.EmbeddedSurfaceId is not { } surfaceId || !HasSurface(manifest, surfaces, surfaceId))
        {
            preserved = dto;
            warn(
                new ImportWarning(
                    ImportWarningKind.DevelopSourceMissing,
                    "This document's develop source is not in the file, so its develop settings were "
                        + "not loaded; the document opened from its baked base layer."
                )
            );
            return null;
        }

        // Parameters is JsonElement? (see the DTO), so an absent member -- and an explicit null -- both
        // arrive as null rather than as an Undefined element. Handled here as the ordinary condition it
        // is rather than left to the catch below: it names the real reason in the warning instead of a
        // nullable-unwrap message, and keeps an expected shape out of exception-driven control flow.
        // Left unhandled either way it is not a warning at all -- deserializing an Undefined element
        // throws InvalidOperationException, which DfpReader's manifest-data filter turns into a failed
        // open, so an optional section would take down a document its mandatory data would survive.
        if (dto.Parameters is not { } payload)
        {
            preserved = dto;
            warn(DevelopDropped("they carry no parameters"));
            return null;
        }

        DevelopParameters parameters;
        try
        {
            parameters = DfpJson.Read(payload, DevelopJsonContext.Default.DevelopParameters);
            // Untrusted input reaches the develop pipeline through nothing but this record, so the range
            // checks run HERE rather than at the first commit -- a file carrying a 40-stop exposure must
            // not become a document that renders garbage until someone tries to bake it.
            parameters.Validate();
        }
        catch (Exception ex) when (ex is JsonException or DevelopParameterException or InvalidOperationException)
        {
            preserved = dto;
            warn(DevelopDropped($"they are unreadable ({ex.Message})"));
            return null;
        }

        TileSurface source;
        try
        {
            // At the surface's OWN recorded format, exactly as the raster path resolves content surfaces.
            // Resolving at the document's depth instead would hand the codec a wrongly sized buffer for a
            // develop surface authored at the other depth, and its bomb guard would fail the open.
            source = tiles.Resolve(
                surfaceId,
                SurfaceSize(surfaces, surfaceId, canvas),
                SurfaceFormat(surfaces, surfaceId, rasterFormat)
            );
        }
        catch (MalformedFileException ex)
        {
            // The develop source is the one surface in the file whose loss costs nothing but the recipe,
            // so its tiles are the one place a malformed-pixel verdict degrades to a warning.
            preserved = dto;
            warn(DevelopDropped($"their source surface is unreadable ({ex.Message})"));
            return null;
        }

        DevelopSource developSource;
        if (isRaw)
        {
            // Colour is what makes a raw source's pixels mean anything -- they are camera-space
            // numbers, and without the matrix that produced them there is nothing to render them
            // through. A section whose colour is absent or unusable is therefore not a raw source with
            // a gap in it; it is a section this build cannot materialise, and it takes the same
            // preserve-and-warn exit every other unusable section takes.
            //
            // BEFORE the profile lookup below, deliberately. Warning that a document's chosen profile
            // is missing and then discarding the recipe that named it describes a document the person
            // is not being given, which reads as two unrelated faults instead of one.
            //
            // Every file v0.20-v0.22 wrote has no persisted camera at all -- Camera is a v0.23 addition
            // (Task 2) -- so when the section carries none, the fallback reads it from the raw file this
            // section names, but only when that file still hashes to the SHA-256 recorded beside the
            // path. That is the ONLY thing that keeps those files from warning on every reopen, and
            // because the write arm now persists what it holds, such a file upgrades itself on its next
            // save.
            if (
                (ReadRawCamera(section.Camera) ?? ReadRawCameraFromRawFile(section.Path, section.Sha256, rawDecoder, ct))
                is not { } camera
            )
            {
                preserved = dto;
                warn(DevelopDropped("their raw source records no usable camera colour"));
                return null;
            }
            // The SAME resolved surface object the embedded arm would hand out. Resolving a second
            // time here would return an equal-but-distinct surface, and the base-edit warning's
            // identity check compares by reference, so it would start firing on documents that share
            // one surface id between the develop source and the base layer.
            developSource = new RawFileSource(section.Path ?? string.Empty, section.Sha256 ?? string.Empty, source, camera);
        }
        else
        {
            developSource = new EmbeddedSource(source);
        }

        // The chosen profile is looked up by the identity the file carries, and NOT found is an
        // ordinary outcome: a document developed on a machine that has the profile, opened on one that
        // does not. The recipe is kept and the picture opens through the camera's own matrix, so the
        // only thing that would otherwise go missing is the person's knowledge that it happened.
        //
        // "cameraProfiles is not null" is deliberate and load-bearing now that a resolver can be
        // installed asynchronously (Task 10): a null resolver here means "the scan has not finished
        // yet", not "this profile is absent", and warning on that would fire for every document with a
        // stored profile whose install merely raced this open, whether or not the profile is actually
        // there.
        if (
            parameters.CameraProfileId is { Length: > 0 } profileId
            && cameraProfiles is not null
            && cameraProfiles.Resolve(profileId, parameters.CameraProfileBytes, make: null, model: null) is null
        )
        {
            warn(
                new ImportWarning(
                    ImportWarningKind.CameraProfileMissing,
                    $"The camera profile '{profileId}' this document was developed with is not "
                        + "installed on this machine; its develop settings opened through the "
                        + "camera's own matrix instead."
                )
            );
        }

        if (!TryReadGeometry(dto.Geometry, out var geometry))
        {
            preserved = dto;
            warn(DevelopDropped("their geometry is not one this version can read"));
            return null;
        }
        var baseLayerId = new LayerId(dto.BaseLayerId);
        var baseShape = ReadBaseShape(dto.BaseShape, root, baseLayerId, developSource.Pixels, ref geometry);
        return new DevelopState(developSource, parameters, baseLayerId, dto.SchemaVersion)
        {
            CameraProfiles = cameraProfiles,
            CommittedPixelsHash = dto.CommittedSha256,
            CommittedPixels = VerifyCommittedPixels(root, baseLayerId, dto.CommittedSha256),
            PersistedSection = JsonSerializer.SerializeToElement(dto, DfpJsonContext.Default.DfpDevelopDto),
            Geometry = geometry,
            BaseShape = baseShape,
        };
    }

    private static bool TryReadGeometry(DfpDevelopGeometryDto? dto, out DevelopGeometry geometry)
    {
        geometry = DevelopGeometry.Identity;
        if (dto is null)
            return true;
        if (
            dto.Orientation is < 1 or > 8
            || !double.IsFinite(dto.Angle)
            || dto.Angle <= -45
            || dto.Angle > 45
            || !double.IsFinite(dto.OriginX)
            || !double.IsFinite(dto.OriginY)
        )
            return false;
        geometry = new DevelopGeometry((DevelopOrientation)dto.Orientation, dto.Angle, new PointD(dto.OriginX, dto.OriginY));
        return true;
    }

    // A stored shape is read as written: comparing it with the base layer is the entry's job (D114),
    // and it is how a reshape by an older build is noticed. A file from before v0.36 has none; its base
    // layer is trusted only when it is the source's size and format, and then its offset is the one
    // geometry an older build could have given it without Develop knowing.
    private static DevelopBaseShape? ReadBaseShape(
        DfpBaseShapeDto? dto,
        GroupLayer root,
        LayerId baseLayerId,
        TileSurface source,
        ref DevelopGeometry geometry
    )
    {
        if (dto is not null)
            return
                dto.Width > 0 && dto.Height > 0 && dto.Format is "Bgra8" or "Bgra16" && TryParseDepth(dto.Format, out var depth)
                ? new DevelopBaseShape(
                    new PointI(dto.X, dto.Y),
                    new SizeI(dto.Width, dto.Height),
                    new TileFormat(depth, TileChannels.Bgra)
                )
                : null;
        if (
            TreeOps.Find(root, baseLayerId) is not RasterLayer baseLayer
            || !geometry.IsIdentity
            || baseLayer.Surface.Size != source.Size
            || baseLayer.Surface.Format != source.Format
        )
            return null;
        geometry = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(baseLayer.Offset.X, baseLayer.Offset.Y));
        return DevelopBaseShape.Of(baseLayer);
    }

    // The camera's colour, read back from an untrusted file. The shapes are asserted rather than
    // assumed because the develop pipeline indexes CamMul and PreMul by four and reads RgbCam as a 3x4
    // matrix, and a non-finite entry would not fault -- it would multiply through every subsequent
    // stage and land as a silently wrong picture, which is the failure this whole section exists to
    // avoid. Null means "this file has no colour", never "use zeros".
    //
    // ⚠ The values are passed through EXACTLY as stored and MUST NOT be normalised. PreMul's green is
    // not unity, and the fourth entry of both multiplier arrays -- and RgbCam's fourth column -- is a
    // real zero on a three-colour sensor rather than an unset one. Every consumer already compensates;
    // see DfpRawCameraDto, whose remarks record the same constraint for the write side.
    //
    // The block arrives as an opaque JsonElement and is deserialized HERE rather than by the manifest
    // parse, so a type mismatch inside it -- "camMul": "not an array" -- lands as a caught
    // JsonException on a section whose failure is already defined as warn-and-preserve. Deserialized
    // by the manifest instead, that one token failed the WHOLE OPEN and lost the baked picture, which
    // is the trade this section exists to refuse. A block that cannot be parsed therefore means what a
    // block that cannot be used means: this file has no colour.
    private static RawCameraColor? ReadRawCamera(JsonElement? camera)
    {
        if (camera is not { } element)
            return null;
        DfpRawCameraDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize(element, DfpJsonContext.Default.DfpRawCameraDto);
        }
        catch (JsonException)
        {
            return null;
        }
        if (dto is null || !IsUsableCameraColor(dto.CamMul, dto.PreMul, dto.RgbCam))
            return null;
        return new RawCameraColor(dto.CamMul, dto.PreMul, dto.RgbCam, dto.Make, dto.Model);
    }

    // The v0.20-v0.22 fallback (Task 4, spec §3.3): those files persisted no camera at all, so the only
    // way to make one of them whole again is to ask the raw file this section already names. Cheap
    // relative to a full decode -- ~100ms against ~2450ms on the corpus ARW in Release (Task 1) -- so
    // paying it on every such open is fine. A raw file that no longer resolves, is no longer the one
    // the section names, or does not decode is not this method's problem to solve: it returns null and
    // lets the caller take the same give-up
    // path an unusable persisted camera already takes. Losing the picture to save the recipe is the
    // wrong trade this file's comments already reject, so every failure here is swallowed rather than
    // left to fail the open.
    //
    // ⚠ THE HASH IS CHECKED FIRST, and that check is the point of the sha256 parameter. CamMul is the
    // AS-SHOT white balance and is a property of one exposure, not of the camera body: colour read out
    // of a different file is wrong data, not merely unverified data. Without this the same open could
    // report DevelopSourceChanged -- "the file at this path is no longer the negative this document was
    // developed from" -- and then rebuild the recipe from that file's colour anyway, and because the
    // write arm persists whatever the state holds, the NEXT SAVE would bake another photograph's white
    // balance into this document permanently, after which nothing would ever consult the raw again. The
    // trigger is ordinary: a re-shoot saved under the same name, a culled and renumbered folder.
    //
    // Refusing it costs those files their recipe, which is exactly what v0.22 did for them, and is the
    // honest outcome -- the multipliers cannot be known to describe this document's picture any more.
    //
    // DfpReader.CheckRawSource is REUSED rather than hashed a second way here, so "is this the file the
    // document names" has one definition: it already decides that an empty recorded hash means nothing
    // to compare against, and that a path which no longer resolves is Missing rather than a throw.
    private static RawCameraColor? ReadRawCameraFromRawFile(
        string? path,
        string? sha256,
        Formats.Raw.IRawDecoder? rawDecoder,
        CancellationToken ct
    )
    {
        if (
            rawDecoder is null
            || string.IsNullOrEmpty(path)
            || DfpReader.CheckRawSource(path, sha256, ct) is not DfpReader.DevelopSourceState.Ok
        )
            return null;
        try
        {
            // Bounded before anything is read, the same order every other file-directed read in Formats
            // uses: the path is one the DOCUMENT supplies, not one the person opening it chose. The
            // source's length is the file system's own answer here rather than a length a container
            // declared about itself, so it is authoritative and one check is enough.
            using var source = ByteSource.FromFile(path);
            if (source.Length > FormatCaps.RawFileBytes)
                return null;
            var camera = rawDecoder.ReadCameraColor(source, DecodeLimits.Default, ct);
            return IsUsableCameraColor(camera.CamMul, camera.PreMul, camera.RgbCam) ? camera : null;
        }
        catch (Exception ex)
            when (ex is RawDecodeException or ImageLimitExceededException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Shared by both the persisted and the fallback path, so "usable" means exactly the same thing on
    // either arm: four, four, twelve, all finite. See ReadRawCamera's remarks for why a non-finite entry
    // is a silent-wrong-picture risk rather than a fault.
    private static bool IsUsableCameraColor(float[]? camMul, float[]? preMul, float[]? rgbCam)
    {
        if (camMul is not { Length: 4 } || preMul is not { Length: 4 } || rgbCam is not { Length: 12 })
            return false;
        foreach (var value in camMul)
            if (!float.IsFinite(value))
                return false;
        foreach (var value in preMul)
            if (!float.IsFinite(value))
                return false;
        foreach (var value in rgbCam)
            if (!float.IsFinite(value))
                return false;
        return true;
    }

    // One wording for every "read the section, could not use it, kept it" outcome. Deliberately reuses
    // DevelopSourceMissing rather than widening the public ImportWarningKind mid-stage; see the report's
    // note for Task 10, which is where a distinct kind belongs if the shell wants to tell these apart.
    private static ImportWarning DevelopDropped(string why) =>
        new(
            ImportWarningKind.DevelopSourceMissing,
            $"This document's develop settings were not loaded because {why}. They are preserved in "
                + "the file, and the document opened from its baked base layer."
        );

    // Re-establishes the base-edit warning's identity token across a save, and the two obvious defaults
    // are wrong in opposite directions. Leaving it null makes the FIRST commit after any reopen warn --
    // open a developed file, move a slider, commit -- which teaches people to dismiss the warning.
    // Pointing it at whatever the base layer now holds silences it for a document painted on after its
    // last develop commit and then saved, which is the exact case the warning exists to catch. So the
    // file records a digest of the pixels that commit wrote, and the token comes back only when the base
    // layer still hashes to it. No digest at all (an older or foreign file) reads as "cannot verify",
    // which lands on warn: over-warning is the safe direction across a file boundary.
    private static TileSurface? VerifyCommittedPixels(GroupLayer root, LayerId baseLayerId, string? committedSha256)
    {
        if (string.IsNullOrEmpty(committedSha256) || TreeOps.Find(root, baseLayerId) is not RasterLayer baseLayer)
            return null;
        return string.Equals(DevelopPixelDigest.OfSurface(baseLayer.Surface), committedSha256, StringComparison.OrdinalIgnoreCase)
            ? baseLayer.Surface
            : null;
    }

    // A develop source id the container carries no pixels for is forward-compat debris or damage, not a
    // reason to refuse the file. Checked against the surface table when there is one, and against the
    // tile map itself when a writer omitted it, because the resolver would happily hand back a blank
    // surface for an id nothing ever wrote.
    private static bool HasSurface(DfpManifest manifest, Dictionary<int, DfpSurfaceDto>? surfaces, int surfaceId)
    {
        if (surfaceId < 0)
            return false;
        if (surfaces is not null)
            return surfaces.ContainsKey(surfaceId);
        foreach (var entry in manifest.TileMap.Entries)
            if (entry.SurfaceId == surfaceId)
                return true;
        return false;
    }

    private static LayerNode Rebuild(
        DfpNodeDto dto,
        SizeI canvas,
        Dictionary<int, DfpSurfaceDto>? surfaces,
        TileFormat rasterFormat,
        ITileResolver tiles,
        Action<ImportWarning> warn,
        ImmutableArray<DfpUnknownNodeEntry>.Builder unknownEntries
    )
    {
        var mask = RebuildMask(dto.Mask, canvas, surfaces, tiles);
        var common = ReadCommon(dto, mask);
        switch (dto)
        {
            case DfpGroupDto g:
                var kids = ImmutableArray.CreateBuilder<LayerNode>(g.Children.Length);
                for (int i = 0; i < g.Children.Length; i++)
                {
                    var child = g.Children[i];
                    // An unknown child is recorded (parent id + its index in this group's original child
                    // list) and omitted from the editable tree; the sidecar re-emits it verbatim on save.
                    // Its whole subtree is preserved inside DfpUnknownDto.Raw, so it is never recursed into.
                    if (child is DfpUnknownDto unknown)
                    {
                        // Capped even though it is never interpreted: the sidecar carries this blob through
                        // every later edit and re-emits it on save, so an unbounded one is retained forever.
                        ManifestCaps.CheckUnknownParamBytes(unknown.Raw);
                        unknownEntries.Add(new DfpUnknownNodeEntry(g.Id, i, unknown));
                        warn(
                            new ImportWarning(
                                ImportWarningKind.UnknownLayerKind,
                                "Unknown layer kind was omitted from the editable tree; it is preserved "
                                    + "and re-emitted verbatim on save.",
                                child.Name
                            )
                        );
                        continue;
                    }
                    kids.Add(Rebuild(child, canvas, surfaces, rasterFormat, tiles, warn, unknownEntries));
                }
                return new GroupLayer(common, kids.ToImmutable());
            case DfpRasterDto r:
                return new RasterLayer(
                    common,
                    tiles.Resolve(
                        r.SurfaceId,
                        SurfaceSize(surfaces, r.SurfaceId, canvas),
                        SurfaceFormat(surfaces, r.SurfaceId, rasterFormat)
                    ),
                    new PointI(r.OffsetX, r.OffsetY)
                );
            case DfpAdjustmentDto a:
                var parameters = ReadAdjustment(a);
                return new AdjustmentLayer(common, parameters.Kind, parameters);
            case DfpLiveFilterDto lf:
                ManifestCaps.CheckUnknownParamBytes(lf.Parameters);
                return new LiveFilterLayer(common, LiveFilterContent.Empty);
            case DfpFillDto fl:
                return new FillLayer(common, ReadFill(fl.Content, dto.Name, warn));
            case DfpTextDto t:
                return new TextLayer(common, ReadText(t.Content));
            case DfpShapeDto sh:
                return new ShapeLayer(common, ReadShape(sh.Content));
            // DfpLinkedDto derives from DfpPlacedDto, so it must be matched first.
            case DfpLinkedDto ln:
                return new LinkedLayer(common, ReadPlaced(ln, canvas, surfaces, rasterFormat, tiles), ln.SourcePath);
            case DfpPlacedDto p:
                return new PlacedLayer(common, ReadPlaced(p, canvas, surfaces, rasterFormat, tiles));
            default:
                // The group loop above takes the unknown children, and FromManifest refuses an unknown root.
                throw new System.Diagnostics.UnreachableException(dto.GetType().Name);
        }
    }

    private static PlacedContent ReadPlaced(
        DfpPlacedDto dto,
        SizeI canvas,
        Dictionary<int, DfpSurfaceDto>? surfaces,
        TileFormat rasterFormat,
        ITileResolver tiles
    ) =>
        new()
        {
            Source =
                dto.SourceSurfaceId == NoSurface
                    ? null
                    : tiles.Resolve(
                        dto.SourceSurfaceId,
                        SurfaceSize(surfaces, dto.SourceSurfaceId, canvas),
                        SurfaceFormat(surfaces, dto.SourceSurfaceId, rasterFormat)
                    ),
            Transform = dto.Transform,
        };

    // Every node kind funnels through here, so it is the one place the name cap and the ranges have to hold.
    private static LayerCommon ReadCommon(DfpNodeDto dto, LayerMask? mask)
    {
        ManifestCaps.CheckLayerName(dto.Name);
        CheckOpacity(dto.Opacity, dto);
        CheckOpacity(dto.FillOpacity, dto);
        return new(
            new LayerId(dto.Id),
            dto.Name,
            dto.Visible,
            dto.Opacity,
            dto.FillOpacity,
            ParseEnum<BlendMode>(dto.BlendMode, "blend mode"),
            (LayerLocks)dto.Locks,
            dto.ClipsToBelow,
            mask,
            ReadEffects(dto),
            0
        );
    }

    private static void CheckOpacity(float opacity, DfpNodeDto dto)
    {
        if (opacity is not (>= 0 and <= 1))
            throw new MalformedFileException($"Layer {dto.Id} has an opacity of {opacity}, outside 0 to 1.");
    }

    private static LayerEffectStack ReadEffects(DfpNodeDto dto)
    {
        if (dto.Effects.IsEmpty)
            return LayerEffectStack.Empty;
        var b = ImmutableArray.CreateBuilder<LayerEffect>(dto.Effects.Length);
        foreach (var effect in dto.Effects)
            b.Add(
                effect.Kind switch
                {
                    "DropShadow" => DfpJson.Read(effect.Parameters, DfpJsonContext.Default.DropShadowEffect),
                    "OuterGlow" => DfpJson.Read(effect.Parameters, DfpJsonContext.Default.OuterGlowEffect),
                    "Stroke" => DfpJson.Read(effect.Parameters, DfpJsonContext.Default.StrokeEffect),
                    _ => throw new NotSupportedException($"Unknown layer effect kind '{effect.Kind}'."),
                }
            );
        var stack = new LayerEffectStack(b.ToImmutable());
        try
        {
            stack.Validate();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new MalformedFileException($"An effect of layer {dto.Id} is out of range: {ex.Message}", ex);
        }
        return stack;
    }

    // Per-surface lookup from the additive Surfaces table. Null when the table is absent/empty (a
    // pre-surfaces-table writer, or a document with no surfaces), which routes every Resolve to canvas size
    // and the document's own depth.
    private static Dictionary<int, DfpSurfaceDto>? BuildSurfaceTable(ImmutableArray<DfpSurfaceDto> surfaces)
    {
        if (surfaces.IsDefaultOrEmpty)
            return null;
        var map = new Dictionary<int, DfpSurfaceDto>(surfaces.Length);
        foreach (var surface in surfaces)
            map[surface.SurfaceId] = surface;
        return map;
    }

    private static SizeI SurfaceSize(Dictionary<int, DfpSurfaceDto>? surfaces, int surfaceId, SizeI canvas) =>
        surfaces is not null && surfaces.TryGetValue(surfaceId, out var dto) ? new SizeI(dto.Width, dto.Height) : canvas;

    // A placed source may legitimately have been authored at the other depth from the document that hosts
    // it (PlacedParametricContent converts while compositing), so a content surface is resolved at ITS
    // recorded depth, not the document's. Only the depth is taken from the token: these call sites are Bgra
    // content surfaces by construction, and a hostile token must not be able to hand the compositor an
    // alpha-only raster. An absent or unrecognized token falls back to the document's format.
    private static TileFormat SurfaceFormat(Dictionary<int, DfpSurfaceDto>? surfaces, int surfaceId, TileFormat fallback) =>
        surfaces is not null && surfaces.TryGetValue(surfaceId, out var dto) && TryParseDepth(dto.Format, out var recorded)
            ? fallback with
            {
                Depth = recorded,
            }
            : fallback;

    // Inverse of FormatToken's depth half.
    private static bool TryParseDepth(string token, out PixelDepth depth)
    {
        switch (token)
        {
            case "Bgra8" or "Alpha8":
                depth = PixelDepth.Unorm8;
                return true;
            case "Bgra16" or "Alpha16":
                depth = PixelDepth.Unorm16;
                return true;
            default:
                depth = default;
                return false;
        }
    }

    private static LayerMask? RebuildMask(
        DfpMaskDto? dto,
        SizeI canvas,
        Dictionary<int, DfpSurfaceDto>? surfaces,
        ITileResolver tiles
    )
    {
        if (dto is null)
            return null;
        var surface = tiles.Resolve(dto.SurfaceId, SurfaceSize(surfaces, dto.SurfaceId, canvas), TileFormat.Alpha8);
        return new LayerMask(
            MaskSurface.FromSurface(surface),
            dto.DefaultValue,
            new PointI(dto.OffsetX, dto.OffsetY),
            dto.Enabled,
            dto.Linked
        );
    }

    private static AdjustmentParameters ReadAdjustment(DfpAdjustmentDto dto)
    {
        var kind = ParseEnum<AdjustmentKind>(dto.AdjustmentKind, "adjustment kind");
        ManifestCaps.CheckUnknownParamBytes(dto.Parameters);
        if (dto.Parameters is not { } el)
            throw new MalformedFileException($"Adjustment layer '{kind}' is missing its parameters payload.");
        AdjustmentParameters parameters = kind switch
        {
            AdjustmentKind.Curves => DfpJson.Read(el, DfpJsonContext.Default.CurvesParameters),
            AdjustmentKind.Levels => DfpJson.Read(el, DfpJsonContext.Default.LevelsParameters),
            AdjustmentKind.HueSaturation => DfpJson.Read(el, DfpJsonContext.Default.HueSaturationParameters),
            AdjustmentKind.BrightnessContrast => DfpJson.Read(el, DfpJsonContext.Default.BrightnessContrastParameters),
            AdjustmentKind.Exposure => DfpJson.Read(el, DfpJsonContext.Default.ExposureParameters),
            AdjustmentKind.Vibrance => DfpJson.Read(el, DfpJsonContext.Default.VibranceParameters),
            AdjustmentKind.ColorBalance => DfpJson.Read(el, DfpJsonContext.Default.ColorBalanceParameters),
            AdjustmentKind.BlackAndWhite => DfpJson.Read(el, DfpJsonContext.Default.BlackAndWhiteParameters),
            AdjustmentKind.Invert => DfpJson.Read(el, DfpJsonContext.Default.InvertParameters),
            _ => throw new NotSupportedException($"Adjustment '{kind}' has no M1 parameter reader (tier-2 lands in Stage 9)."),
        };
        try
        {
            parameters.Validate();
        }
        catch (AdjustmentParameterException ex)
        {
            throw new MalformedFileException($"Adjustment layer {dto.Id} is out of range: {ex.Message}", ex);
        }
        return parameters;
    }

    private static FillContent ReadFill(JsonElement? content, string layerName, Action<ImportWarning> warn)
    {
        if (content is not { } el || el.ValueKind != JsonValueKind.Object)
            return new FillContent.SolidFill(default);
        string kind =
            el.TryGetProperty("fillKind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString()! : string.Empty;
        var value = el.TryGetProperty("value", out var v) ? v : default;
        switch (kind)
        {
            case "solid":
                return DfpJson.Read(value, DfpFillJsonContext.Default.SolidFill);
            case "gradient":
                var gradient = DfpJson.Read(value, DfpFillJsonContext.Default.GradientFill);
                ManifestCaps.CheckGradientStops(CountOf(gradient.Spec.Stops), 0);
                return gradient;
            default:
                // Forward compat: a fill kind a newer writer added falls back to a transparent solid fill;
                // warn rather than swallow it silently (mirrors the unknown-layer-kind path).
                warn(
                    new ImportWarning(
                        ImportWarningKind.UnknownFillKind,
                        $"Unknown fill kind '{kind}' fell back to a transparent solid fill.",
                        layerName
                    )
                );
                return new FillContent.SolidFill(default);
        }
    }

    private static TextContent ReadText(JsonElement? content)
    {
        ManifestCaps.CheckTextContentBytes(content);
        if (content is not { } el)
            return TextContent.Empty;
        var text = DfpJson.Read(el, DfpJsonContext.Default.TextContent);
        ManifestCaps.CheckStyleRuns(CountOf(text.Runs));
        return text;
    }

    private static ShapeContent ReadShape(JsonElement? content)
    {
        if (content is not { } el)
            return EmptyShape;
        var shape = DfpJson.Read(el, DfpJsonContext.Default.ShapeContent);
        CheckPaintStops(shape.Fill);
        if (shape.Stroke is not { } stroke)
            return shape;
        CheckPaintStops(stroke.Paint);
        if (stroke.Width < 0)
            throw new MalformedFileException($"A shape has a stroke of the width {stroke.Width}.");
        // No dash pattern is a solid line, but a default array cannot be written again.
        return stroke.DashPattern.IsDefault ? shape with { Stroke = stroke with { DashPattern = [] } } : shape;
    }

    // An absent list arrives as a default array, whose first use throws.
    private static int CountOf<T>(ImmutableArray<T> list) =>
        list.IsDefault ? throw new MalformedFileException($"A list of {typeof(T).Name} is missing.") : list.Length;

    // Vector paint carries doc 07's two-track gradient (separate colour and alpha stops); the fill layer's
    // gradient is the other, single-track model. Both are capped, each counted in its own terms.
    private static void CheckPaintStops(PaintSpec? paint)
    {
        if (paint is GradientPaint g)
            ManifestCaps.CheckGradientStops(CountOf(g.Spec.ColorStops), CountOf(g.Spec.AlphaStops));
    }
}
