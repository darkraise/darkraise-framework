using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>The colour mode of a file, with the numbers of the format.</summary>
public enum PsdColorMode : ushort
{
    /// <summary>Black and white.</summary>
    Bitmap = 0,

    /// <summary>Grey.</summary>
    Grayscale = 1,

    /// <summary>A palette.</summary>
    Indexed = 2,

    /// <summary>Red, green and blue.</summary>
    Rgb = 3,

    /// <summary>Cyan, magenta, yellow and black.</summary>
    Cmyk = 4,

    /// <summary>Channels of inks.</summary>
    Multichannel = 7,

    /// <summary>Grey, printed with chosen inks.</summary>
    Duotone = 8,

    /// <summary>CIE L*a*b*.</summary>
    Lab = 9,
}

/// <summary>What a layer record stands for, with the numbers of the format.</summary>
public enum PsdSectionKind : byte
{
    /// <summary>A layer.</summary>
    Layer = 0,

    /// <summary>A group that is shown open.</summary>
    OpenFolder = 1,

    /// <summary>A group that is shown closed.</summary>
    ClosedFolder = 2,

    /// <summary>The end of a group, which is no layer.</summary>
    Divider = 3,
}

/// <summary>
/// One entry of a layer's channel table. The length covers the channel's two-byte compression word as
/// well as its data, and the channels of every layer are stored back to back in record order, so a
/// layer's own <see cref="PsdLayerRecord.ChannelDataOffset"/> plus these lengths is what locates a
/// plane in the file.
/// </summary>
public readonly record struct PsdChannelInfo(short Id, long Length);

/// <summary>
/// A user mask's own rectangle, which is independent of the layer's, and whether the file marks the mask
/// switched off (flags bit 1).
/// </summary>
public sealed record PsdMaskInfo(RectI Bounds, byte DefaultValue, bool Disabled);

/// <summary>
/// Layer kinds whose stored channel data is Photoshop's rasterization of something this build cannot
/// re-edit, so importing their pixels is faithful but lossy (doc 10 §PSD import tier 2).
/// </summary>
public enum PsdRasterizedKind : byte
{
    /// <summary>Nothing: the pixels are the layer.</summary>
    None = 0,

    /// <summary>A text layer.</summary>
    Text = 1,

    /// <summary>A smart object.</summary>
    SmartObject = 2,
}

/// <summary>A layer record of a file, without its pixels.</summary>
/// <param name="Name">The name.</param>
/// <param name="Bounds">The place on the canvas.</param>
/// <param name="Blend">The blend mode.</param>
/// <param name="BlendRecognized">Whether the file's blend mode is one the engine has; if not, <paramref name="Blend"/> stands in for it.</param>
/// <param name="Opacity">The opacity, 0 to 255.</param>
/// <param name="Clipping">Whether the layer is clipped to the one below.</param>
/// <param name="Hidden">Whether the layer is switched off.</param>
/// <param name="Channels">The channels, in the order of their data.</param>
/// <param name="Section">What the record stands for.</param>
/// <param name="Mask">The user mask, if there is one.</param>
/// <param name="Rasterized">What the pixels are a picture of.</param>
/// <param name="ChannelDataOffset">Where the data of the first channel begins in the file.</param>
public sealed record PsdLayerRecord(
    string Name,
    RectI Bounds,
    BlendMode Blend,
    bool BlendRecognized,
    byte Opacity,
    bool Clipping,
    bool Hidden,
    ImmutableArray<PsdChannelInfo> Channels,
    PsdSectionKind Section,
    PsdMaskInfo? Mask,
    PsdRasterizedKind Rasterized,
    long ChannelDataOffset
)
{
    /// <summary>Colour channel ids are 0-based; -1 is transparency and -2 a user mask.</summary>
    public const short TransparencyChannel = -1;

    /// <summary>The id of the channel of a user mask.</summary>
    public const short UserMaskChannel = -2;

    /// <summary>True for the two folder kinds, which open a group rather than being a layer.</summary>
    public bool IsGroupStart => Section is PsdSectionKind.OpenFolder or PsdSectionKind.ClosedFolder;

    /// <summary>A layer with a user mask carries channel id -2 (doc 10 §PSD import).</summary>
    public bool HasUserMask
    {
        get
        {
            foreach (var channel in Channels)
            {
                if (channel.Id == UserMaskChannel)
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>Zero-area bounds mark a layer with no pixels of its own, such as an adjustment.</summary>
    public bool IsZeroArea => Bounds.Width == 0 || Bounds.Height == 0;
}

/// <summary>What a file says of itself: its head and its layer records, bottom first.</summary>
/// <param name="Size">The size of the canvas.</param>
/// <param name="Channels">The number of channels of the merged picture.</param>
/// <param name="Depth">The bits a channel.</param>
/// <param name="ColorMode">The colour mode.</param>
/// <param name="Layers">The layer records in the order of the file.</param>
/// <param name="FirstAlphaIsTransparency">Whether the first extra channel of the merged picture is its transparency.</param>
public sealed record PsdStructure(
    SizeI Size,
    ushort Channels,
    ushort Depth,
    PsdColorMode ColorMode,
    ImmutableArray<PsdLayerRecord> Layers,
    bool FirstAlphaIsTransparency
);

/// <summary>
/// Parses a PSD's header and layer records (FR-FILE-06 tier 1). Structure only — pixel data is a
/// separate pass. Every length is read through <see cref="SafeBinaryReader"/> so a hostile section
/// length cannot walk off the buffer (NFR-10).
/// </summary>
public static class PsdReader
{
    /// <summary>Reads the head and the layer records of a file.</summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <exception cref="FileFormatException">The file cannot be read.</exception>
    public static PsdStructure ReadStructure(ReadOnlySpan<byte> bytes, CancellationToken ct = default) =>
        ReadStructure(bytes, FormatReadLimits.Default, ct);

    internal static PsdStructure ReadStructure(ReadOnlySpan<byte> bytes, FormatReadLimits limits, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var r = new SafeBinaryReader(bytes);

        if (!r.ReadBytes(4).SequenceEqual("8BPS"u8))
        {
            throw new MalformedFileException("Not a PSD: missing the 8BPS signature.");
        }

        ushort version = r.ReadU16BE();
        if (version != 1)
        {
            // Version 2 is PSB, whose section lengths are 64-bit; parsing it as PSD would misread
            // every offset rather than fail cleanly.
            throw new UnsupportedFormatException($"PSD version {version} (PSB) is not supported.");
        }

        r.Skip(6); // reserved, must be zero
        ushort channels = r.ReadU16BE();
        uint height = r.ReadU32BE();
        uint width = r.ReadU32BE();
        ushort depth = r.ReadU16BE();
        var colorMode = (PsdColorMode)r.ReadU16BE();

        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new MalformedFileException($"Declared dimensions {width}x{height} out of range.");
        }
        limits.CheckDimensions((int)width, (int)height); // before anything is sized from them

        r.Skip(ReadLength(ref r)); // colour mode data
        r.Skip(ReadLength(ref r)); // image resources

        int layerAndMask = ReadLength(ref r);
        var size = new SizeI((int)width, (int)height);
        if (layerAndMask == 0)
        {
            return new PsdStructure(size, channels, depth, colorMode, [], false);
        }

        long sectionEnd = (long)r.Position + layerAndMask;
        uint layerInfo = r.ReadU32BE();

        if (layerInfo != 0)
        {
            var (records, firstAlpha) = ReadLayerRecords(ref r, limits, ct);
            return new PsdStructure(size, channels, depth, colorMode, records, firstAlpha);
        }

        // A 16- or 32-bit document leaves the ordinary layer-info length at zero and relocates its
        // records into an Lr16/Lr32 additional-information block. Without this the parser reports a
        // deep-colour document as having no layers at all — a silent wrong answer, not a failure.
        r.Skip(ReadLength(ref r)); // global layer mask info
        bool mergedTransparency = false;
        while (r.Position + 12 <= sectionEnd)
        {
            ct.ThrowIfCancellationRequested();
            var signature = r.ReadBytes(4);
            if (!signature.SequenceEqual("8BIM"u8) && !signature.SequenceEqual("8B64"u8))
            {
                break;
            }

            var key = r.ReadBytes(4);
            bool isRelocated = key.SequenceEqual("Lr16"u8) || key.SequenceEqual("Lr32"u8);
            // A relocated document writes a POSITIVE count in its Lr16/Lr32 block and marks its merged
            // transparency with this zero-length "Saving Merged Transparency" key instead, so trusting
            // the sign alone reports a deep-colour document as opaque — a silent wrong answer, since
            // the composite's extra plane would then be read as a saved user channel. Photoshop emits
            // the key ahead of the records; one written after them would still be missed.
            mergedTransparency =
                mergedTransparency || key.SequenceEqual("Mtrn"u8) || key.SequenceEqual("Mt16"u8) || key.SequenceEqual("Mt32"u8);
            int blockLength = ReadLength(ref r);
            if (isRelocated)
            {
                var (records, firstAlpha) = ReadLayerRecords(ref r, limits, ct);
                return new PsdStructure(size, channels, depth, colorMode, records, firstAlpha || mergedTransparency);
            }

            r.Skip(blockLength);
            r.Skip(blockLength & 1); // blocks are word-aligned
        }

        return new PsdStructure(size, channels, depth, colorMode, [], false);
    }

    private static (ImmutableArray<PsdLayerRecord> Records, bool FirstAlphaIsTransparency) ReadLayerRecords(
        ref SafeBinaryReader r,
        FormatReadLimits limits,
        CancellationToken ct
    )
    {
        // A negative count means the first alpha channel is the document's transparency.
        short rawCount = unchecked((short)r.ReadU16BE());
        int count = Math.Abs((int)rawCount);
        limits.CheckLayerCount(count);

        var layers = ImmutableArray.CreateBuilder<PsdLayerRecord>(count);
        for (int i = 0; i < count; i++)
        {
            layers.Add(ReadLayerRecord(ref r, ct));
        }

        // Channel image data follows the last record, one layer's channels after another in record
        // order, so each layer's start is only knowable once every record has been read. Carrying it on
        // the record is what lets the raster pass find a plane without re-walking the section.
        long cursor = r.Position;
        for (int i = 0; i < count; i++)
        {
            layers[i] = layers[i] with { ChannelDataOffset = cursor };
            foreach (var channel in layers[i].Channels)
            {
                cursor += channel.Length;
            }
        }
        return (layers.ToImmutable(), rawCount < 0);
    }

    // Every length of the format is an unsigned 32-bit count, and no buffer read here is as long as one with its top bit
    // set, so such a count is refused by name before a cast makes it negative.
    private static int ReadLength(ref SafeBinaryReader r)
    {
        uint length = r.ReadU32BE();
        if (length > int.MaxValue)
            throw new MalformedFileException($"PSD declares a block of {length} bytes at {r.Position - 4}.");
        return (int)length;
    }

    private static PsdLayerRecord ReadLayerRecord(ref SafeBinaryReader r, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        int top = unchecked((int)r.ReadU32BE());
        int left = unchecked((int)r.ReadU32BE());
        int bottom = unchecked((int)r.ReadU32BE());
        int right = unchecked((int)r.ReadU32BE());

        ushort channelCount = r.ReadU16BE();
        var channels = ImmutableArray.CreateBuilder<PsdChannelInfo>(channelCount);
        for (int c = 0; c < channelCount; c++)
        {
            short id = unchecked((short)r.ReadU16BE());
            channels.Add(new PsdChannelInfo(id, r.ReadU32BE()));
        }

        if (!r.ReadBytes(4).SequenceEqual("8BIM"u8))
        {
            throw new MalformedFileException("Layer record is missing its 8BIM signature.");
        }

        bool recognized = PsdBlendKeyTable.TryMap(r.ReadBytes(4), out BlendMode blend);
        byte opacity = r.ReadU8();
        bool clipping = r.ReadU8() != 0;
        byte flags = r.ReadU8();
        r.Skip(1); // filler

        int extraStart = r.Position;
        int extra = ReadLength(ref r);
        var mask = ReadMaskInfo(ref r);
        r.Skip(ReadLength(ref r)); // blending ranges

        byte nameLength = r.ReadU8();
        string name = System.Text.Encoding.Latin1.GetString(r.ReadBytes(nameLength));
        r.Skip((-(1 + nameLength)) & 3); // the Pascal name is padded to a multiple of four

        long extraEnd = (long)extraStart + 4 + extra;
        var section = PsdSectionKind.Layer;
        var rasterized = PsdRasterizedKind.None;
        while (r.Position + 12 <= extraEnd)
        {
            ct.ThrowIfCancellationRequested();
            var signature = r.ReadBytes(4);
            if (!signature.SequenceEqual("8BIM"u8) && !signature.SequenceEqual("8B64"u8))
            {
                break;
            }

            var key = r.ReadBytes(4);
            bool isSection = key.SequenceEqual("lsct"u8);
            if (key.SequenceEqual("TySh"u8))
            {
                rasterized = PsdRasterizedKind.Text;
            }
            else if (
                rasterized == PsdRasterizedKind.None
                && (key.SequenceEqual("SoLd"u8) || key.SequenceEqual("SoLE"u8) || key.SequenceEqual("PlLd"u8))
            )
            {
                rasterized = PsdRasterizedKind.SmartObject;
            }

            int blockLength = ReadLength(ref r);
            if (isSection && blockLength >= 4)
            {
                uint kind = r.ReadU32BE();
                section = kind <= 3 ? (PsdSectionKind)kind : PsdSectionKind.Layer;
                r.Skip(blockLength - 4);
            }
            else
            {
                r.Skip(blockLength);
            }
            r.Skip(blockLength & 1); // blocks are word-aligned
        }

        // Whatever remains of the extra block is sections we do not consume yet; skipping to its
        // declared end is what keeps the reader aligned for the next record.
        SkipTo(ref r, extraEnd);

        return new PsdLayerRecord(
            name,
            new RectI(left, top, right - left, bottom - top),
            recognized ? blend : BlendMode.Normal,
            recognized,
            opacity,
            clipping,
            Hidden: (flags & 0x02) != 0,
            channels.ToImmutable(),
            section,
            mask,
            rasterized,
            ChannelDataOffset: 0 // filled in by ReadLayerRecords once every record is known
        );
    }

    // A user mask's raster is sized by the rectangle recorded here, NOT by the layer's bounds — a mask
    // routinely covers the canvas while its layer stores no pixels at all. Everything past the rectangle
    // and its flags byte (mask parameters, the "real" mask of a vector-masked layer) is skipped to the
    // block's declared end, which is what keeps the reader aligned for the blending ranges.
    //
    // Of the flags, only bit 1 — "layer mask disabled" — is carried. Bit 0 is "position relative to
    // layer", which is where the rectangle is measured from rather than whether the mask travels with
    // the layer, so it is NOT the chain-link the engine's LayerMask.LinkedToLayer models; the format
    // records no such link at all.
    private static PsdMaskInfo? ReadMaskInfo(ref SafeBinaryReader r)
    {
        int length = ReadLength(ref r);
        long end = (long)r.Position + length;
        PsdMaskInfo? mask = null;
        if (length >= 20)
        {
            int top = unchecked((int)r.ReadU32BE());
            int left = unchecked((int)r.ReadU32BE());
            int bottom = unchecked((int)r.ReadU32BE());
            int right = unchecked((int)r.ReadU32BE());
            byte defaultValue = r.ReadU8();
            byte flags = r.ReadU8();
            mask = new PsdMaskInfo(new RectI(left, top, right - left, bottom - top), defaultValue, Disabled: (flags & 0x02) != 0);
        }
        SkipTo(ref r, end);
        return mask;
    }

    private static void SkipTo(ref SafeBinaryReader r, long end)
    {
        long left = end - r.Position;
        if (left is < 0 or > int.MaxValue)
            throw new MalformedFileException($"A PSD block that ends at {end} was read up to {r.Position}.");
        r.Skip((int)left);
    }
}
