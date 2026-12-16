// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Text;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Avif.Container;

// libavif's repetition count: -1 infinite, -2 unknown (no edts), else the number of repetitions after the first play.
internal static class AvifRepetition
{
    public const int Infinite = -1;
    public const int Unknown = -2;
}

// One track of an AVIF image sequence with an AV1 sample entry: its id, tkhd size, the track it is an auxiliary of
// (auxl) and the track premultiplied by it (prem), the av1C payload, the colour of its colr boxes and the aux type of
// its auxi box, and libavif's repetition count.
internal sealed record AvifDecodeTrack(
    IsoTrack Samples,
    uint Id,
    int Width,
    int Height,
    uint AuxForId,
    uint PremultipliedById,
    byte[] Configuration,
    CicpColour? Nclx,
    byte[]? IccProfile,
    string? AuxType,
    int RepetitionCount
);

// avifParseMovieBox and avifParseTrackBox: the tracks of moov that carry av01 samples.
internal static class AvifTrackReader
{
    // A VisualSampleEntry's fields before its child boxes: SampleEntry's 8 bytes and VisualSampleEntry's 70.
    private const int VisualSampleEntryBytes = 78;

    private const ulong IndefiniteDuration = ulong.MaxValue;

    public static IReadOnlyList<AvifDecodeTrack> Read(IsoBmffReader reader, IsoBox moov, DecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(limits);
        var tracks = new List<AvifDecodeTrack>();
        bool hasTrak = false;
        foreach (IsoBox trak in reader.Children(moov))
        {
            if (trak.TypeName != "trak")
            {
                continue;
            }

            hasTrak = true;
            if (Track(reader, trak, limits) is { } track)
            {
                tracks.Add(track);
            }
        }

        if (!hasTrak)
        {
            throw new MalformedFileException("box 'moov' holds no track.");
        }

        return tracks;
    }

    // avifDecoderReset's AVIF_DECODER_SOURCE_TRACKS: the first track with av01 samples that is no track's auxiliary,
    // and the first track with av01 samples that is the colour track's auxiliary and whose auxi, when present, names
    // alpha.
    public static (AvifDecodeTrack Colour, AvifDecodeTrack? Alpha)? Choose(IReadOnlyList<AvifDecodeTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        AvifDecodeTrack? colour = tracks.FirstOrDefault(t => t.AuxForId == 0);
        if (colour is null)
        {
            return null;
        }

        AvifDecodeTrack? alpha = tracks.FirstOrDefault(t =>
            t.AuxForId == colour.Id && (t.AuxType is null || Heif.HeifAuxiliaryItem.IsAlphaUrn(t.AuxType))
        );
        return (colour, alpha);
    }

    private static AvifDecodeTrack? Track(IsoBmffReader reader, IsoBox trak, DecodeLimits limits)
    {
        IReadOnlyList<IsoBox> boxes = reader.Children(trak);
        IsoBox? tkhd = Unique(boxes, "tkhd", trak);
        if (tkhd is not { } header)
        {
            throw new MalformedFileException($"box 'trak' at {trak.Offset} holds no box 'tkhd'.");
        }

        (uint id, ulong duration, int width, int height) = TrackHeader(reader.ReadPayload(header), header);
        var samples = IsoTrack.Read(reader, trak);
        if (samples.Handler is "pict" or "vide" or "auxv")
        {
            if (width == 0 || height == 0)
            {
                throw new MalformedFileException($"track {id} has the invalid size {width}x{height}.");
            }

            limits.CheckImage(width, height);
        }

        IsoBox? entry = samples.SampleEntries.Cast<IsoBox?>().FirstOrDefault(e => e!.Value.TypeName == "av01");
        if (id == 0 || samples.SampleCount == 0 || entry is not { } av01)
        {
            return null;
        }

        (uint auxFor, uint premultipliedBy) = References(reader, boxes);
        int repetitions = Unique(boxes, "edts", trak) is { } edts ? Repetitions(reader, edts, duration) : AvifRepetition.Unknown;
        byte[]? configuration = null;
        CicpColour? nclx = null;
        byte[]? icc = null;
        string? auxType = null;
        foreach (IsoBox child in reader.Children(av01, VisualSampleEntryBytes))
        {
            switch (child.TypeName)
            {
                case "av1C" when configuration is null:
                    configuration = Kept(reader, child, limits);
                    break;
                case "colr":
                    byte[] colr = Kept(reader, child, limits);
                    if (colr.AsSpan(0, Math.Min(4, colr.Length)).SequenceEqual("nclx"u8) && colr.Length >= 11 && nclx is null)
                    {
                        nclx = new CicpColour(
                            BinaryPrimitives.ReadUInt16BigEndian(colr.AsSpan(4)),
                            BinaryPrimitives.ReadUInt16BigEndian(colr.AsSpan(6)),
                            BinaryPrimitives.ReadUInt16BigEndian(colr.AsSpan(8)),
                            (colr[10] & 0x80) != 0
                        );
                    }
                    else if (
                        colr.Length >= 4
                        && (colr.AsSpan(0, 4).SequenceEqual("prof"u8) || colr.AsSpan(0, 4).SequenceEqual("rICC"u8))
                        && icc is null
                    )
                    {
                        icc = colr[4..];
                    }

                    break;
                case "auxi":
                    byte[] auxi = Kept(reader, child, limits);
                    int end = auxi.AsSpan(Math.Min(4, auxi.Length)).IndexOf((byte)0);
                    auxType = Encoding.UTF8.GetString(
                        auxi,
                        Math.Min(4, auxi.Length),
                        end < 0 ? Math.Max(0, auxi.Length - 4) : end
                    );
                    break;
            }
        }

        if (configuration is null)
        {
            throw new MalformedFileException($"track {id}'s av01 sample entry has no box 'av1C'.");
        }

        return new AvifDecodeTrack(
            samples,
            id,
            width,
            height,
            auxFor,
            premultipliedBy,
            configuration,
            nclx,
            icc,
            auxType,
            repetitions
        );
    }

    // avifParseTrackHeaderBox: track_ID, duration (indefinite when all ones), and the 16.16 width and height.
    private static (uint Id, ulong Duration, int Width, int Height) TrackHeader(byte[] payload, IsoBox box)
    {
        int at =
            payload.Length > 0 && payload[0] == 1 ? 4 + 8 + 8
            : payload.Length > 0 && payload[0] == 0 ? 4 + 4 + 4
            : -1;
        if (at < 0)
        {
            throw new MalformedFileException(
                $"box 'tkhd' at {box.Offset} has version {payload.FirstOrDefault()}; 0 and 1 are read."
            );
        }

        bool wide = payload[0] == 1;
        int sizeAt = at + 4 + 4 + (wide ? 8 : 4) + 52;
        if (payload.Length < sizeAt + 8)
        {
            throw new MalformedFileException($"box 'tkhd' at {box.Offset} holds {payload.Length} bytes, {sizeAt + 8} needed.");
        }

        uint id = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(at));
        ulong duration = wide
            ? BinaryPrimitives.ReadUInt64BigEndian(payload.AsSpan(at + 8))
            : BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(at + 8));
        if (!wide && duration == uint.MaxValue)
        {
            duration = IndefiniteDuration;
        }

        int width = (int)(BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(sizeAt)) >> 16);
        int height = (int)(BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(sizeAt + 4)) >> 16);
        return (id, duration, width, height);
    }

    // avifTrackReferenceBox: the first track id of auxl and of prem.
    private static (uint AuxFor, uint PremultipliedBy) References(IsoBmffReader reader, IReadOnlyList<IsoBox> boxes)
    {
        uint auxFor = 0;
        uint premultipliedBy = 0;
        foreach (IsoBox tref in boxes.Where(b => b.TypeName == "tref"))
        {
            foreach (IsoBox reference in reader.Children(tref))
            {
                if (reference.TypeName is not ("auxl" or "prem"))
                {
                    continue;
                }

                byte[] ids = reader.ReadPayload(reference);
                if (ids.Length < 4)
                {
                    throw new MalformedFileException($"box '{reference.TypeName}' at {reference.Offset} names no track.");
                }

                uint to = BinaryPrimitives.ReadUInt32BigEndian(ids);
                if (reference.TypeName == "auxl")
                {
                    auxFor = to;
                }
                else
                {
                    premultipliedBy = to;
                }
            }
        }

        return (auxFor, premultipliedBy);
    }

    // avifParseEditBox, avifParseEditListBox and avifParseTrackBox's repetition count.
    private static int Repetitions(IsoBmffReader reader, IsoBox edts, ulong trackDuration)
    {
        IsoBox[] lists = [.. reader.Children(edts).Where(b => b.TypeName == "elst")];
        if (lists.Length != 1)
        {
            throw new MalformedFileException($"box 'edts' at {edts.Offset} holds {lists.Length} boxes 'elst'; one is required.");
        }

        byte[] elst = reader.ReadPayload(lists[0]);
        if (elst.Length < 4)
        {
            throw new MalformedFileException($"box 'elst' at {lists[0].Offset} holds no full box header.");
        }

        if ((elst[3] & 1) == 0)
        {
            return 0;
        }

        int version = elst[0];
        if (version > 1 || elst.Length < (version == 1 ? 16 : 12))
        {
            throw new MalformedFileException($"box 'elst' at {lists[0].Offset} has version {version} or too few bytes.");
        }

        if (BinaryPrimitives.ReadUInt32BigEndian(elst.AsSpan(4)) != 1)
        {
            throw new MalformedFileException($"box 'elst' at {lists[0].Offset} holds other than one entry.");
        }

        ulong segment =
            version == 1
                ? BinaryPrimitives.ReadUInt64BigEndian(elst.AsSpan(8))
                : BinaryPrimitives.ReadUInt32BigEndian(elst.AsSpan(8));
        if (segment == 0)
        {
            throw new MalformedFileException($"box 'elst' at {lists[0].Offset} has a segment duration of 0.");
        }

        if (trackDuration == IndefiniteDuration)
        {
            return AvifRepetition.Infinite;
        }

        if (trackDuration == 0)
        {
            throw new MalformedFileException("A repeating track has a duration of 0.");
        }

        ulong repetitions = (trackDuration / segment) + (trackDuration % segment != 0 ? 1UL : 0UL) - 1;
        return repetitions > int.MaxValue ? AvifRepetition.Infinite : (int)repetitions;
    }

    private static IsoBox? Unique(IReadOnlyList<IsoBox> boxes, string type, IsoBox parent)
    {
        IsoBox? found = null;
        foreach (IsoBox box in boxes)
        {
            if (box.TypeName != type)
            {
                continue;
            }

            if (found is not null)
            {
                throw new MalformedFileException($"box '{parent.TypeName}' at {parent.Offset} holds two boxes '{type}'.");
            }

            found = box;
        }

        return found;
    }

    private static byte[] Kept(IsoBmffReader reader, IsoBox box, DecodeLimits limits)
    {
        if (box.PayloadSize > limits.MaxItemBytes)
        {
            throw new ImageLimitExceededException(
                $"box '{box.TypeName}' at {box.Offset} declares {box.PayloadSize} payload bytes, over the MaxItemBytes cap of {limits.MaxItemBytes}."
            );
        }

        return reader.ReadPayload(box);
    }
}
