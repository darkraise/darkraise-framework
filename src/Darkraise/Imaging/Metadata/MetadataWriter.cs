using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Metadata.Xmp;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>
/// Rewrites the metadata blocks of an image file, copying everything else, or applies an edit to a block set about to
/// be encoded. The whole edit and the source's structure are validated before the first byte is written.
/// </summary>
public static class MetadataWriter
{
    private const MetadataKinds ExifXmpIcc = MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Icc;

    // The kinds each container's rewrite writes. Thumbnail edits go to EXIF's IFD1, which only the JPEG rewrite
    // writes; a TIFF's IFD1 is a page, not a thumbnail. CR3 and RAF are read only: neither has a writer.
    private static readonly Dictionary<string, MetadataKinds> Capabilities = new(StringComparer.Ordinal)
    {
        ["jpeg"] = ExifXmpIcc | MetadataKinds.Iptc | MetadataKinds.Thumbnail,
        ["png"] = ExifXmpIcc,
        ["webp"] = ExifXmpIcc,
        ["gif"] = MetadataKinds.Xmp | MetadataKinds.Icc,
        ["tiff"] = ExifXmpIcc | MetadataKinds.Iptc,
        ["heif"] = ExifXmpIcc,
        ["avif"] = ExifXmpIcc,
        ["jxl"] = ExifXmpIcc,
    };

    private static readonly MetadataKinds[] BlockKinds =
    [
        MetadataKinds.Exif,
        MetadataKinds.Xmp,
        MetadataKinds.Iptc,
        MetadataKinds.Icc,
        MetadataKinds.Thumbnail,
    ];

    /// <summary>Writes a copy of a file with its metadata edited; the source is never written to.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="output">Receives the edited file. After a failure past its first byte the output is incomplete.</param>
    /// <param name="edit">The changes.</param>
    /// <param name="options">The limits and the treatment of unreadable blocks; <see cref="MetadataWriteOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Cancels the rewrite.</param>
    /// <returns>What the rewrite wrote.</returns>
    /// <exception cref="UnsupportedFormatException">The file is not a container the module reads.</exception>
    /// <exception cref="MalformedFileException">
    /// The file's structure is broken; the edit touches a block that did not parse or is incomplete and
    /// <see cref="MetadataWriteOptions.ReplaceUnreadableBlocks"/> is not set; or, in a TIFF-family file, a directory, value
    /// or image data that the output keeps runs past the end of the file (a few wrong sizes that cameras are known to write are
    /// a warning instead), the image data cannot be located, a directory the edit concerns could not be read or holds a tag
    /// twice, the edit would change bytes that the image data or another structure holds too, or something it removes cannot
    /// be located or is in another page or a SubIFD too (refused before a byte is written).
    /// </exception>
    /// <exception cref="ImageLimitExceededException">A limit is passed.</exception>
    /// <exception cref="NotSupportedException">The container cannot hold a block the edit writes, or is read only.</exception>
    /// <exception cref="OperationCanceledException">The rewrite was cancelled.</exception>
    public static MetadataWriteResult Rewrite(
        IByteSource source,
        Stream output,
        MetadataEdit edit,
        MetadataWriteOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(edit);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream is not writable.", nameof(output));
        }

        options ??= MetadataWriteOptions.Default;
        var scan = MetadataReader.Scan(source, new MetadataReadOptions { Limits = options.Limits }, cancellationToken);
        string id = scan.Set.ContainerId!;
        if (!Capabilities.TryGetValue(id, out var capabilities))
        {
            throw new NotSupportedException($"Rewriting the metadata of a {id} container is not supported.");
        }

        if (scan.HasContainerWarning)
        {
            var broken = scan.Set.Warnings.First(w => w.Kind == MetadataWarningKind.Container);
            throw new MalformedFileException(
                $"The {id} container's element sequence breaks at {broken.Offset}, so it is not rewritten: {broken.Message}"
            );
        }

        var resolved = Resolve(scan, capabilities, edit, options, cancellationToken);
        var warnings = new List<MetadataWarning>(scan.Set.Warnings);
        var makerNote = MetadataReader.Container(id).Rewrite(scan, resolved, output, options, warnings, cancellationToken);
        return new MetadataWriteResult
        {
            BlocksWritten = Written(resolved, scan.Set.Exif is not null),
            BlocksMapped = resolved.Mapped,
            UnplacedProperties = resolved.Unplaced,
            MakerNote = makerNote,
            ReplacedBlocks = resolved.Replaced,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// Applies an edit to raw blocks for a caller about to encode them into a file of a format: the blocks parsed as
    /// <see cref="MetadataReader.Parse"/> parses them, edited, and only the kinds that format holds returned.
    /// </summary>
    /// <param name="blocks">The blocks.</param>
    /// <param name="edit">The changes; thumbnail edits are refused, because the blocks carry no thumbnail to edit.</param>
    /// <param name="targetFormatId">The container id of the file the blocks are encoded into, such as <c>png</c>.</param>
    /// <returns>The edited blocks; an unchanged block keeps its bytes.</returns>
    /// <exception cref="MalformedFileException">The edit touches a block that did not parse or is incomplete.</exception>
    /// <exception cref="NotSupportedException">The format cannot hold a block the edit writes.</exception>
    public static ImageMetadata Apply(ImageMetadata blocks, MetadataEdit edit, string targetFormatId)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentException.ThrowIfNullOrEmpty(targetFormatId);
        var capabilities = Capabilities.GetValueOrDefault(targetFormatId) & ~MetadataKinds.Thumbnail;
        var set = MetadataReader.Parse(blocks);
        var unreadable = new Dictionary<MetadataKinds, long>();
        if (blocks.Exif is not null && set.Exif is not { IsIncomplete: false })
        {
            unreadable[MetadataKinds.Exif] = 0;
        }

        if (blocks.Xmp is not null && set.Xmp is not { IsIncomplete: false })
        {
            unreadable[MetadataKinds.Xmp] = 0;
        }

        if (blocks.Iptc is not null && set.Iptc is null)
        {
            unreadable[MetadataKinds.Iptc] = 0;
        }

        if (blocks.IccProfile is not null && set.Icc is null)
        {
            unreadable[MetadataKinds.Icc] = 0;
        }

        var resolved = Resolve(
            set,
            unreadable,
            capabilities,
            targetFormatId,
            $"{targetFormatId} file",
            edit,
            MetadataWriteOptions.Default,
            CancellationToken.None
        );
        using var exifSource = ByteSource.FromMemory(blocks.Exif ?? []);
        return new ImageMetadata(
            Block(resolved.Icc, capabilities, MetadataKinds.Icc, blocks.IccProfile, profile => profile),
            Block(resolved.Exif, capabilities, MetadataKinds.Exif, blocks.Exif, exif => exif.ToBytes(exifSource)),
            Block(resolved.Xmp, capabilities, MetadataKinds.Xmp, blocks.Xmp, xmp => xmp.ToBytes()),
            Block(resolved.Iptc, capabilities, MetadataKinds.Iptc, blocks.Iptc, iptc => iptc.ToBytes())
        );
    }

    private static byte[]? Block<T>(
        BlockChange<T> change,
        MetadataKinds capabilities,
        MetadataKinds kind,
        byte[]? stored,
        Func<T, byte[]> write
    )
        where T : class =>
        (capabilities & kind) == 0 ? null
        : change.Action == BlockAction.Keep ? stored
        : change.Action == BlockAction.Remove ? null
        : write(change.Value!);

    // A thumbnail edit writes the EXIF block anew, IFD1 being part of it, unless the EXIF block is being removed.
    private static MetadataKinds Written(ResolvedEdit edit, bool storedExif) =>
        (
            edit.Exif.Action == BlockAction.Replace
            || (
                edit.Exif.Action == BlockAction.Keep
                && (edit.Thumbnail.Action == BlockAction.Replace || (edit.Thumbnail.Action == BlockAction.Remove && storedExif))
            )
                ? MetadataKinds.Exif
                : 0
        )
        | (edit.Xmp.Action == BlockAction.Replace ? MetadataKinds.Xmp : 0)
        | (edit.Iptc.Action == BlockAction.Replace ? MetadataKinds.Iptc : 0)
        | (edit.Icc.Action == BlockAction.Replace ? MetadataKinds.Icc : 0)
        | (edit.Thumbnail.Action == BlockAction.Replace ? MetadataKinds.Thumbnail : 0);

    // An edit resolved against the blocks of another picture of the file being rewritten.
    internal static ResolvedEdit Resolve(
        ContainerScan scan,
        MetadataEdit edit,
        MetadataWriteOptions options,
        CancellationToken cancellationToken
    ) => Resolve(scan, Capabilities[scan.Set.ContainerId!], edit, options, cancellationToken);

    private static ResolvedEdit Resolve(
        ContainerScan scan,
        MetadataKinds capabilities,
        MetadataEdit edit,
        MetadataWriteOptions options,
        CancellationToken cancellationToken
    )
    {
        var unreadable = new Dictionary<MetadataKinds, long>();
        foreach (var block in scan.Blocks)
        {
            if (!block.Parsed)
            {
                unreadable.TryAdd(block.Kind, block.Offset);
            }
        }

        string id = scan.Set.ContainerId!;
        return Resolve(scan.Set, unreadable, capabilities, id, $"{id} container", edit, options, cancellationToken);
    }

    private static ResolvedEdit Resolve(
        MetadataSet set,
        Dictionary<MetadataKinds, long> unreadable,
        MetadataKinds capabilities,
        string formatId,
        string target,
        MetadataEdit edit,
        MetadataWriteOptions options,
        CancellationToken cancellationToken
    )
    {
        var resolution = new Resolution(set, unreadable, capabilities, formatId, target, options);
        foreach (var operation in edit.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            resolution.Apply(operation, cancellationToken);
        }

        return resolution.ToResolvedEdit();
    }

    // The blocks as the edit's operations leave them, in order. An unreadable block an operation touches is refused,
    // so stored bytes the read could not model are never lost silently, or with ReplaceUnreadableBlocks replaced: what
    // was read of it (nothing for a block that did not parse, the readable part of an incomplete one) is the base the
    // edit applies to.
    private sealed class Resolution(
        MetadataSet set,
        Dictionary<MetadataKinds, long> unreadable,
        MetadataKinds capabilities,
        string formatId,
        string target,
        MetadataWriteOptions options
    )
    {
        private readonly Dictionary<MetadataKinds, BlockAction> _actions = [];
        private readonly List<string> _unplaced = [];
        private MetadataKinds _mapped;
        private ExifData? _exif = set.Exif;
        private XmpPacket? _xmp = set.Xmp;
        private IptcData? _iptc = set.Iptc;
        private byte[]? _icc;
        private byte[]? _thumbnail;
        private MetadataKinds _replaced;
        private readonly HashSet<ushort> _removedPointers = [];
        private MetadataKinds _removedKinds;
        private bool _removesPosition;

        public void Apply(MetadataEdit.Operation operation, CancellationToken cancellationToken)
        {
            switch (operation)
            {
                case MetadataEdit.SetExifEntryOperation o:
                    Touch(MetadataKinds.Exif);
                    _exif = (_exif ?? new ExifData(ExifByteOrder.BigEndian, ExifDirectory.Empty)).With(o.Ifd, o.Entry);
                    Change(MetadataKinds.Exif, BlockAction.Replace);
                    break;
                case MetadataEdit.RemoveExifEntryOperation o:
                    Touch(MetadataKinds.Exif);
                    if (_exif is not null)
                    {
                        _exif = _exif.Without(o.Ifd, o.Tag);
                        Change(MetadataKinds.Exif, BlockAction.Replace);
                    }

                    if (o.Ifd == ExifIfdKind.Ifd0 && o.Tag is ExifTags.ExifIfd or ExifTags.GpsIfd)
                    {
                        _removedPointers.Add(o.Tag);
                    }
                    else if (o.Ifd is ExifIfdKind.Exif or ExifIfdKind.Gps)
                    {
                        _removedPointers.Add(o.Ifd == ExifIfdKind.Exif ? ExifTags.ExifIfd : ExifTags.GpsIfd);
                    }

                    break;
                case MetadataEdit.SetXmpPropertyOperation o:
                    Touch(MetadataKinds.Xmp);
                    _xmp = (_xmp ?? XmpPacket.Empty).Set(o.Namespace, o.Path, o.Value);
                    Change(MetadataKinds.Xmp, BlockAction.Replace);
                    break;
                case MetadataEdit.RemoveXmpPropertyOperation o:
                    Touch(MetadataKinds.Xmp);
                    if (_xmp is not null)
                    {
                        _xmp = _xmp.Remove(o.Namespace, o.Path);
                        Change(MetadataKinds.Xmp, BlockAction.Replace);
                    }

                    break;
                case MetadataEdit.SetXmpPacketOperation o:
                    Touch(MetadataKinds.Xmp);
                    _xmp =
                        XmpReader.Read(
                            o.Packet,
                            new MetadataReadOptions { Limits = options.Limits, Strict = true },
                            [],
                            cancellationToken
                        ) ?? throw new MalformedFileException("The XMP packet given to SetXmpPacket does not parse.");
                    Change(MetadataKinds.Xmp, BlockAction.Replace);
                    break;
                case MetadataEdit.SetIptcOperation o:
                    Touch(MetadataKinds.Iptc);
                    _iptc = (_iptc ?? new IptcData([])).With(o.Record, o.Number, o.Values);
                    Change(MetadataKinds.Iptc, BlockAction.Replace);
                    break;
                case MetadataEdit.RemoveIptcOperation o:
                    Touch(MetadataKinds.Iptc);
                    if (_iptc is not null)
                    {
                        _iptc = _iptc.Without(o.Record, o.Number);
                        Change(MetadataKinds.Iptc, BlockAction.Replace);
                    }

                    break;
                case MetadataEdit.SetIccProfileOperation o:
                    Touch(MetadataKinds.Icc);
                    _icc = o.Profile;
                    Change(MetadataKinds.Icc, BlockAction.Replace);
                    break;
                case MetadataEdit.RemoveOperation o:
                    // A kind the file holds is removed even when the container cannot write it: a PNG's raw IPTC
                    // profile is read as IPTC, so a strip must not leave it behind.
                    Remove(o.Kinds & (capabilities | Held()));
                    break;
                case MetadataEdit.RemoveThumbnailOperation:
                    TouchThumbnail();
                    _thumbnail = null;
                    Change(MetadataKinds.Thumbnail, BlockAction.Remove);
                    break;
                case MetadataEdit.SetThumbnailOperation o:
                    TouchThumbnail();
                    _thumbnail = o.Jpeg;
                    Change(MetadataKinds.Thumbnail, BlockAction.Replace);
                    break;
                case MetadataEdit.TypedOperation o:
                    ApplyTyped(o);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown edit operation {operation.GetType().Name}.");
            }
        }

        public ResolvedEdit ToResolvedEdit() =>
            new(
                Changed(MetadataKinds.Exif, _exif),
                Changed(MetadataKinds.Xmp, _xmp),
                Changed(MetadataKinds.Iptc, _iptc),
                Changed(MetadataKinds.Icc, _icc),
                Changed(MetadataKinds.Thumbnail, _thumbnail),
                _replaced,
                _unplaced,
                _mapped,
                _removedPointers,
                _removedKinds,
                _removesPosition
            );

        private BlockChange<T> Changed<T>(MetadataKinds kind, T? value)
            where T : class
        {
            var action = _actions.GetValueOrDefault(kind, BlockAction.Keep);
            return new BlockChange<T>(action, action == BlockAction.Replace ? value : null);
        }

        private void Change(MetadataKinds kind, BlockAction action) => _actions[kind] = action;

        // Spec §5's writing rules through MwgWriter. Every kind the property is written to is touched first, so an
        // unreadable block it would change is refused; IPTC counts as present when the source has the block, readable
        // or not.
        private void ApplyTyped(MetadataEdit.TypedOperation o)
        {
            if (o.Slot == MwgSlots.Orientation && MwgWriter.HasOwnOrientation(formatId))
            {
                throw new NotSupportedException(
                    $"A {target}'s orientation is its own, not EXIF's, so SetOrientation is refused."
                );
            }

            _removesPosition |= o.Slot == MwgSlots.Gps && o.Value is null;
            bool hasIptc = _iptc is not null || unreadable.ContainsKey(MetadataKinds.Iptc);
            var kinds = MwgWriter.Kinds(o.Slot, capabilities, hasIptc);
            if (kinds == 0)
            {
                if (!_unplaced.Contains(o.Slot.Property))
                {
                    _unplaced.Add(o.Slot.Property);
                }

                return;
            }

            // Kinds the property belongs in that the container cannot hold; IPTC absent from the source is not
            // written by rule, not for want of a place.
            _mapped |= MwgWriter.Kinds(o.Slot, ~capabilities, hasIptc);

            foreach (var kind in BlockKinds)
            {
                if ((kinds & kind) != 0)
                {
                    Touch(kind);
                }
            }

            if ((kinds & MetadataKinds.Exif) != 0)
            {
                if (o.Slot == MwgSlots.Gps && o.Value is null)
                {
                    _removedPointers.Add(ExifTags.GpsIfd);
                }

                var exif = _exif ?? new ExifData(ExifByteOrder.BigEndian, ExifDirectory.Empty);
                var written = MwgWriter.WriteExif(exif, o.Slot, o.Value);
                if (!ReferenceEquals(written, exif))
                {
                    _exif = written;
                    Change(MetadataKinds.Exif, BlockAction.Replace);
                }
            }

            if ((kinds & MetadataKinds.Xmp) != 0)
            {
                var xmp = _xmp ?? XmpPacket.Empty;
                var written = MwgWriter.WriteXmp(xmp, o.Slot, o.Value);
                if (!ReferenceEquals(written, xmp))
                {
                    _xmp = written;
                    Change(MetadataKinds.Xmp, BlockAction.Replace);
                }
            }

            if ((kinds & MetadataKinds.Iptc) != 0)
            {
                var iptc = _iptc ?? new IptcData([]);
                var written = MwgWriter.WriteIptc(iptc, o.Slot, o.Value);
                if (!ReferenceEquals(written, iptc))
                {
                    _iptc = written;
                    Change(MetadataKinds.Iptc, BlockAction.Replace);
                }
            }
        }

        private void Touch(MetadataKinds kind)
        {
            if ((capabilities & kind) == 0)
            {
                throw new NotSupportedException($"A {target} cannot hold a {kind} block, so the edit is refused.");
            }

            if (unreadable.Remove(kind, out long offset))
            {
                if (!options.ReplaceUnreadableBlocks)
                {
                    throw new MalformedFileException(
                        $"The {kind} block at {offset} did not parse or is incomplete, so an edit cannot change it; remove the block, or set ReplaceUnreadableBlocks to replace it."
                    );
                }

                _replaced |= kind;
                // The block is replaced even when no operation changes what was read of it; with nothing read, the
                // replacement is no block.
                if (!_actions.ContainsKey(kind))
                {
                    Change(kind, Current(kind) is null ? BlockAction.Remove : BlockAction.Replace);
                }
            }
        }

        private object? Current(MetadataKinds kind) =>
            kind switch
            {
                MetadataKinds.Exif => _exif,
                MetadataKinds.Xmp => _xmp,
                MetadataKinds.Iptc => _iptc,
                MetadataKinds.Icc => _icc,
                _ => _thumbnail,
            };

        // The thumbnail is EXIF's IFD1, so editing it touches the EXIF block too.
        private void TouchThumbnail()
        {
            Touch(MetadataKinds.Thumbnail);
            Touch(MetadataKinds.Exif);
        }

        private MetadataKinds Held()
        {
            var held = MetadataKinds.None;
            held |= set.Exif is null ? MetadataKinds.None : MetadataKinds.Exif;
            held |= set.Xmp is null ? MetadataKinds.None : MetadataKinds.Xmp;
            held |= set.Iptc is null ? MetadataKinds.None : MetadataKinds.Iptc;
            foreach (var kind in unreadable.Keys)
            {
                held |= kind;
            }

            return held;
        }

        // Removing a block needs no reading of it, so an unreadable one may be removed.
        private void Remove(MetadataKinds kinds)
        {
            if ((kinds & MetadataKinds.Thumbnail) != 0 && (kinds & MetadataKinds.Exif) == 0)
            {
                TouchThumbnail();
            }

            _removedKinds |= kinds & (MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc);
            foreach (var kind in BlockKinds)
            {
                if ((kinds & kind) == 0)
                {
                    continue;
                }

                unreadable.Remove(kind);
                Change(kind, BlockAction.Remove);
                switch (kind)
                {
                    case MetadataKinds.Exif:
                        _exif = null;
                        _removedPointers.UnionWith([ExifTags.ExifIfd, ExifTags.GpsIfd]);
                        break;
                    case MetadataKinds.Xmp:
                        _xmp = null;
                        break;
                    case MetadataKinds.Iptc:
                        _iptc = null;
                        break;
                    case MetadataKinds.Icc:
                        _icc = null;
                        break;
                    default:
                        _thumbnail = null;
                        break;
                }
            }
        }
    }
}
