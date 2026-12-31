// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Heif;

// The primary item of a HEIF meta box as an image tree, its auxiliary images and its transforms, colour and metadata;
// libavif's read.c gives the rules for grids, per-tile alpha, dimg references and alpha transforms.
internal static class HeifImageReader
{
    private const string XmpContentType = "application/rdf+xml";

    // The coded item types the layer hands to a decoder, with the configuration property each must carry.
    private static readonly Dictionary<string, string> Configurations = new(StringComparer.Ordinal)
    {
        ["av01"] = "av1C",
        ["hvc1"] = "hvcC",
    };

    // The property types the layer itself interprets.
    private static readonly HashSet<string> LayerProperties = new(StringComparer.Ordinal)
    {
        "ispe",
        "pixi",
        "colr",
        "clap",
        "irot",
        "imir",
        "auxC",
    };

    public static HeifImageDescription Read(
        IByteSource source,
        HeifDecodeBudget budget,
        IReadOnlySet<string> understoodProperties,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(understoodProperties);
        var reader = IsoBmffReader.Open(source, budget.ContainerLimits, cancellationToken);
        IsoBox meta = reader.TopLevel().FirstOrDefault(b => b.TypeName == "meta");
        if (meta.TypeName != "meta")
        {
            throw new MalformedFileException("The file has no meta box, so it holds no image item.");
        }

        HeifMeta model = HeifMeta.Read(reader, meta);
        Dictionary<uint, uint> inputOf = DerivationInputs(model);
        HeifItem primary =
            model.Find(model.PrimaryItemId)
            ?? throw new MalformedFileException($"box 'pitm' names item {model.PrimaryItemId}, which box 'iinf' does not list.");
        var context = new Context(model, understoodProperties, budget.Limits, inputOf, cancellationToken);
        HeifImageNode image = context.Node(primary, 0, []);
        HeifTransforms transforms = HeifTransformReader.Read(primary.Id, primary.Properties, image.Size);
        (CicpColour? nclx, byte[]? icc) = Colour(primary);
        List<HeifAuxiliaryItem> auxiliaries = context.Auxiliaries(primary);
        HeifAuxiliaryItem? alpha = auxiliaries.FirstOrDefault(a => a.IsAlpha);
        if (alpha is null && image is HeifGridNode grid && context.TileAlpha(primary, grid) is { } assembled)
        {
            alpha = assembled;
            auxiliaries.Add(assembled);
        }

        if (alpha is not null)
        {
            CheckAlpha(primary, image, alpha, model);
        }

        // MaxMetadataBytes covers ICC, EXIF, XMP and IPTC together: the colr profile is the first charge.
        long metadataBytes = icc?.LongLength ?? 0;
        if (metadataBytes > budget.Limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"item {primary.Id}'s ICC profile takes {metadataBytes} bytes, over the MaxMetadataBytes cap of {budget.Limits.MaxMetadataBytes}."
            );
        }

        (byte[]? exif, byte[]? xmp) = ExifAndXmp(model, primary, budget.Limits, metadataBytes);
        return new HeifImageDescription(model, image, alpha, auxiliaries, transforms, nclx, icc, exif, xmp, []);
    }

    // The EXIF block and XMP packet that describe the file's primary item, for a decode of its tracks; none without a
    // meta box. The bytes of the profile the decode keeps count against MaxMetadataBytes with them.
    public static (byte[]? Exif, byte[]? Xmp) ReadExifAndXmp(
        IByteSource source,
        HeifDecodeBudget budget,
        long profileBytes,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(budget);
        var reader = IsoBmffReader.Open(source, budget.ContainerLimits, cancellationToken);
        IsoBox meta = reader.TopLevel().FirstOrDefault(b => b.TypeName == "meta");
        if (meta.TypeName != "meta")
        {
            return default;
        }

        HeifMeta model = HeifMeta.Read(reader, meta);
        return model.Find(model.PrimaryItemId) is { } primary ? ExifAndXmp(model, primary, budget.Limits, profileBytes) : default;
    }

    // An item that holds no bytes counts as none.
    private static (byte[]? Exif, byte[]? Xmp) ExifAndXmp(
        HeifMeta model,
        HeifItem primary,
        DecodeLimits limits,
        long metadataBytes
    )
    {
        byte[]? exif = null;
        if (Describing(model, primary, "Exif", null) is { } exifItem)
        {
            byte[] data = ReadMetadata(model, exifItem, limits, ref metadataBytes);
            uint offset = data.Length < 4 ? uint.MaxValue : BinaryPrimitives.ReadUInt32BigEndian(data);
            if (offset > data.Length - 4L)
            {
                throw new MalformedFileException(
                    $"The Exif item {exifItem.Id} takes {data.Length} bytes, too few for its header offset {offset}."
                );
            }

            exif = data[(int)(4 + offset)..];
        }

        byte[]? xmp = Describing(model, primary, "mime", XmpContentType) is { } xmpItem
            ? ReadMetadata(model, xmpItem, limits, ref metadataBytes)
            : null;
        return (exif is { Length: > 0 } ? exif : null, xmp is { Length: > 0 } ? xmp : null);
    }

    internal static string PropertyType(HeifProperty property) =>
        property switch
        {
            HeifIspe => "ispe",
            HeifPixi => "pixi",
            HeifColrNclx or HeifColrIcc => "colr",
            HeifIrot => "irot",
            HeifImir => "imir",
            HeifClap => "clap",
            HeifAuxC => "auxC",
            HeifOtherProperty other => other.Box.TypeName,
            _ => throw new ArgumentOutOfRangeException(nameof(property), property, "Not a HEIF property."),
        };

    // Every dimg reference of the file, as libavif reads them: an item named twice in one list is malformed, an item
    // named by two derived items is not supported. Maps each input to the item it is an input of.
    private static Dictionary<uint, uint> DerivationInputs(HeifMeta model)
    {
        var inputOf = new Dictionary<uint, uint>();
        foreach (HeifItem item in model.Items)
        {
            foreach (HeifReference reference in item.References.Where(r => r.Type == "dimg"))
            {
                var listed = new HashSet<uint>();
                foreach (uint to in reference.To)
                {
                    if (!listed.Add(to))
                    {
                        throw new MalformedFileException($"item {item.Id} names item {to} twice in its dimg reference.");
                    }

                    if (inputOf.TryGetValue(to, out uint other) && other != item.Id)
                    {
                        throw new UnsupportedFormatException(
                            $"item {to} is an input of both item {other} and item {item.Id}; an image shared by two derived images is not supported."
                        );
                    }

                    inputOf[to] = item.Id;
                }
            }
        }

        return inputOf;
    }

    private static (CicpColour? Nclx, byte[]? Icc) Colour(HeifItem item)
    {
        HeifColrNclx[] nclx = [.. item.Properties.Select(p => p.Property).OfType<HeifColrNclx>()];
        HeifColrIcc[] icc = [.. item.Properties.Select(p => p.Property).OfType<HeifColrIcc>()];
        if (nclx.Length > 1 || icc.Length > 1)
        {
            throw new MalformedFileException(
                $"item {item.Id} has {nclx.Length} nclx and {icc.Length} ICC colr properties; at most one of each is allowed."
            );
        }

        return (
            nclx.Length == 0 ? null : new CicpColour(nclx[0].Primaries, nclx[0].Transfer, nclx[0].Matrix, nclx[0].FullRange),
            icc.Length == 0 ? null : icc[0].Profile
        );
    }

    // HEIF 6.9.1 resizes alpha of another size and libavif follows the colour item's transforms; this layer refuses
    // alpha of another size, and alpha with transforms of its own unless they are the colour item's.
    private static void CheckAlpha(HeifItem primary, HeifImageNode image, HeifAuxiliaryItem alpha, HeifMeta model)
    {
        if (alpha.Size != image.Size)
        {
            throw new UnsupportedFormatException(
                $"The alpha item {alpha.ItemId} is {alpha.Size.Width}x{alpha.Size.Height}, its colour item {image.Size.Width}x{image.Size.Height}; alpha of another size is not supported."
            );
        }

        if (model.Find(alpha.ItemId) is not { } alphaItem || !HeifTransformReader.HasTransforms(alphaItem.Properties))
        {
            return;
        }

        if (!Transformative(alphaItem).SequenceEqual(Transformative(primary)))
        {
            throw new UnsupportedFormatException(
                $"The alpha item {alpha.ItemId} has transformative properties other than its colour item {primary.Id}'s; that is not supported."
            );
        }
    }

    private static IEnumerable<HeifProperty> Transformative(HeifItem item) =>
        item.Properties.Select(p => p.Property).Where(p => p is HeifClap or HeifIrot or HeifImir);

    // The item of this type (and content type) that describes the primary item through cdsc.
    private static HeifItem? Describing(HeifMeta model, HeifItem primary, string type, string? contentType) =>
        model.Items.FirstOrDefault(i =>
            i.Type == type
            && (contentType is null || string.Equals(i.ContentType, contentType, StringComparison.Ordinal))
            && i.References.Any(r => r.Type == "cdsc" && r.To.Contains(primary.Id))
        );

    private static byte[] ReadMetadata(HeifMeta model, HeifItem item, DecodeLimits limits, ref long metadataBytes)
    {
        long declared = model.DeclaredLength(item);
        if (declared > limits.MaxMetadataBytes - metadataBytes)
        {
            throw new ImageLimitExceededException(
                $"The {item.Type} item {item.Id} declares {declared} bytes with {metadataBytes} metadata bytes already read, over the MaxMetadataBytes cap of {limits.MaxMetadataBytes}."
            );
        }

        metadataBytes += declared;
        return model.ReadItemData(item);
    }

    private sealed class Context(
        HeifMeta model,
        IReadOnlySet<string> understood,
        DecodeLimits limits,
        IReadOnlyDictionary<uint, uint> inputOf,
        CancellationToken cancellationToken
    )
    {
        public HeifImageNode Node(HeifItem item, int depth, HashSet<uint> path)
        {
            if (depth > limits.MaxNestingDepth)
            {
                throw new ImageLimitExceededException(
                    $"item {item.Id} is derived {depth} levels deep, over the MaxNestingDepth cap of {limits.MaxNestingDepth}."
                );
            }

            if (!path.Add(item.Id))
            {
                throw new MalformedFileException($"item {item.Id} is derived from itself through its dimg references.");
            }

            CheckEssential(item);
            HeifImageNode node = item.Type switch
            {
                "grid" => Grid(item, depth, path),
                "iden" => Identity(item, depth, path),
                "iovl" => throw new UnsupportedFormatException(
                    $"item {item.Id} is an image overlay (iovl), which is not supported."
                ),
                _ => Coded(item),
            };
            path.Remove(item.Id);
            return node;
        }

        public List<HeifAuxiliaryItem> Auxiliaries(HeifItem primary)
        {
            var auxiliaries = new List<HeifAuxiliaryItem>();
            foreach (HeifItem item in model.Items)
            {
                if (
                    !item.References.Any(r => r.Type == "auxl" && r.To.Contains(primary.Id))
                    || item.Properties.Select(p => p.Property).OfType<HeifAuxC>().FirstOrDefault() is not { } auxC
                )
                {
                    continue;
                }

                if (auxiliaries.Count == limits.MaxAuxiliaryItems)
                {
                    throw new ImageLimitExceededException(
                        $"item {primary.Id} has more than {limits.MaxAuxiliaryItems} auxiliary items, the MaxAuxiliaryItems cap."
                    );
                }

                HeifImageNode image = Node(item, 0, []);
                HeifTransforms own = HeifTransformReader.Read(item.Id, item.Properties, image.Size);
                bool premultiplied = primary.References.Any(r => r.Type == "prem" && r.To.Contains(item.Id));
                auxiliaries.Add(
                    new HeifAuxiliaryItem(item.Id, auxC.AuxType, auxC.Subtype, image.Size, own, primary.Id, image, premultiplied)
                );
            }

            return auxiliaries;
        }

        // libavif's avifMetaFindAlphaItem: a grid without alpha of its own whose every tile has one alpha item gets an
        // alpha grid of those items in the colour grid's layout; a tile without one means no alpha.
        public HeifAuxiliaryItem? TileAlpha(HeifItem primary, HeifGridNode grid)
        {
            // One pass over the items and their auxl references, so a tile's lookup does not rescan the file.
            var alphasOf = new Dictionary<uint, List<HeifItem>>();
            foreach (HeifItem candidate in model.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (
                    !candidate
                        .Properties.Select(p => p.Property)
                        .OfType<HeifAuxC>()
                        .Any(a => HeifAuxiliaryItem.IsAlphaUrn(a.AuxType))
                )
                {
                    continue;
                }

                foreach (uint target in candidate.References.Where(r => r.Type == "auxl").SelectMany(r => r.To))
                {
                    if (!alphasOf.TryGetValue(target, out List<HeifItem>? list))
                    {
                        alphasOf[target] = list = [];
                    }

                    if (list.Count == 0 || list[^1] != candidate)
                    {
                        list.Add(candidate);
                    }
                }
            }

            var tiles = new List<HeifImageNode>(grid.Tiles.Count);
            HeifAuxC? first = null;
            foreach (HeifImageNode tile in grid.Tiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HeifItem[] alphas = alphasOf.TryGetValue(tile.ItemId, out List<HeifItem>? found) ? [.. found] : [];
                if (alphas.Length == 0)
                {
                    return null;
                }

                if (alphas.Length > 1 || inputOf.ContainsKey(alphas[0].Id))
                {
                    throw new MalformedFileException(
                        $"grid {grid.ItemId}'s tile {tile.ItemId} has {alphas.Length} alpha items{(alphas.Length == 1 ? " that is an input of a derived image" : "")}; one alpha item per tile, in no grid, is allowed."
                    );
                }

                first ??= alphas[0].Properties.Select(p => p.Property).OfType<HeifAuxC>().First();
                tiles.Add(Tile(alphas[0], 1, [primary.Id]));
            }

            uint id = 1;
            while (model.Find(id) is not null)
            {
                id++;
            }

            HeifGridNode alpha = GridOf(id, grid.Grid, tiles);
            return new HeifAuxiliaryItem(
                id,
                first!.AuxType,
                first.Subtype,
                alpha.Size,
                new HeifTransforms(null, 1),
                primary.Id,
                alpha,
                false
            );
        }

        private void CheckEssential(HeifItem item)
        {
            foreach (HeifPropertyAssociation association in item.Properties.Where(p => p.Essential))
            {
                string type = PropertyType(association.Property);
                if (!LayerProperties.Contains(type) && !understood.Contains(type))
                {
                    throw new UnsupportedFormatException(
                        $"item {item.Id} marks property '{type}' essential, and it is not understood."
                    );
                }
            }
        }

        private HeifGridNode Grid(HeifItem item, int depth, HashSet<uint> path)
        {
            IReadOnlyList<uint> inputs = Inputs(item);
            HeifGrid grid = model.ReadGrid(item);
            if (inputs.Count != grid.Rows * grid.Columns)
            {
                throw new MalformedFileException(
                    $"grid {item.Id} is {grid.Rows}x{grid.Columns} tiles and names {inputs.Count} input images."
                );
            }

            var tiles = new List<HeifImageNode>(inputs.Count);
            foreach (uint id in inputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                tiles.Add(Tile(Input(item, id), depth + 1, path));
            }

            return GridOf(item.Id, grid, tiles);
        }

        private HeifIdentityNode Identity(HeifItem item, int depth, HashSet<uint> path)
        {
            IReadOnlyList<uint> inputs = Inputs(item);
            if (inputs.Count != 1)
            {
                throw new MalformedFileException($"identity item {item.Id} names {inputs.Count} input images; one is allowed.");
            }

            HeifImageNode source = Tile(Input(item, inputs[0]), depth + 1, path);
            return new HeifIdentityNode(item.Id, source.Size, source);
        }

        // An input of a derived image: transforms belong to the derived image, never to its inputs.
        private HeifImageNode Tile(HeifItem item, int depth, HashSet<uint> path)
        {
            if (HeifTransformReader.HasTransforms(item.Properties))
            {
                throw new UnsupportedFormatException(
                    $"item {item.Id} is an input of a derived image and has transformative properties of its own; that is not supported."
                );
            }

            return Node(item, depth, path);
        }

        private HeifGridNode GridOf(uint id, HeifGrid grid, List<HeifImageNode> tiles)
        {
            SizeI tile = tiles[0].Size;
            if (tiles.Any(t => t.Size != tile))
            {
                throw new MalformedFileException($"grid {id}'s tiles are not all {tile.Width}x{tile.Height}.");
            }

            // HEIF 6.6.2.3.1: the tiles cover the output; MIAF 7.3.11.4.2: the last row and column overlap it.
            long w = grid.OutputWidth;
            long h = grid.OutputHeight;
            if (
                w == 0
                || h == 0
                || (long)tile.Width * grid.Columns < w
                || (long)tile.Height * grid.Rows < h
                || (long)tile.Width * (grid.Columns - 1) >= w
                || (long)tile.Height * (grid.Rows - 1) >= h
            )
            {
                throw new MalformedFileException(
                    $"grid {id} of {grid.Rows}x{grid.Columns} {tile.Width}x{tile.Height} tiles cannot make a {w}x{h} image: the tiles must cover it and overhang it by less than one tile."
                );
            }

            CheckSize(id, w, h);
            return new HeifGridNode(id, new SizeI((int)w, (int)h), grid, tiles);
        }

        private HeifCodedNode Coded(HeifItem item)
        {
            if (!Configurations.TryGetValue(item.Type, out string? configuration))
            {
                throw new UnsupportedFormatException(
                    $"item {item.Id} of type '{item.Type}' is not an image this reader decodes."
                );
            }

            byte[] payload =
                item.Properties.Select(p => p.Property)
                    .OfType<HeifOtherProperty>()
                    .FirstOrDefault(p => p.Box.TypeName == configuration)
                    ?.Payload
                ?? throw new MalformedFileException($"item {item.Id} of type '{item.Type}' has no {configuration} property.");
            HeifIspe ispe =
                item.Properties.Select(p => p.Property).OfType<HeifIspe>().FirstOrDefault()
                ?? throw new MalformedFileException($"image item {item.Id} has no ispe property.");
            if (ispe.Width == 0 || ispe.Height == 0)
            {
                throw new MalformedFileException($"image item {item.Id} has an ispe of {ispe.Width}x{ispe.Height}.");
            }

            CheckSize(item.Id, ispe.Width, ispe.Height);
            return new HeifCodedNode(item.Id, new SizeI((int)ispe.Width, (int)ispe.Height), item, item.Properties, payload);
        }

        private void CheckSize(uint id, long width, long height)
        {
            if (width > int.MaxValue || height > int.MaxValue)
            {
                throw new ImageLimitExceededException($"item {id} is {width}x{height}, past what an image can hold.");
            }

            limits.CheckImage((int)width, (int)height);
        }

        private static IReadOnlyList<uint> Inputs(HeifItem item)
        {
            HeifReference[] references = [.. item.References.Where(r => r.Type == "dimg")];
            return references.Length == 1
                ? references[0].To
                : throw new MalformedFileException(
                    $"derived item {item.Id} has {references.Length} dimg references; one is allowed."
                );
        }

        private HeifItem Input(HeifItem derived, uint id) =>
            model.Find(id)
            ?? throw new MalformedFileException($"derived item {derived.Id} names item {id}, which box 'iinf' does not list.");
    }
}
