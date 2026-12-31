using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc;

// Decodes one intra picture at a time (D3): parameter sets first (an hvcC's arrays, or in band), then the picture's NAL
// units in decoding order; the in-loop filters run once its last slice segment is decoded.
internal sealed class HevcDecoder
{
    private readonly HevcHeaderReader _headers = new();

    // When set, each picture's size is checked against these limits before anything is allocated for it.
    internal DecodeLimits? Limits { get; init; }

    // When set, each picture's planes and coding maps are charged through it before they are allocated.
    internal Action<long, string>? Charge { get; init; }

    // A test seam: the CTU-layer syntax elements of every slice segment decoded.
    internal HevcCtuTrace? Trace { get; init; }

    // Reads parameter sets and SEI messages ahead of the pictures (an hvcC's NAL unit arrays).
    internal void AcceptParameterSets(IEnumerable<ReadOnlyMemory<byte>> units, CancellationToken cancellationToken)
    {
        foreach (ReadOnlyMemory<byte> bytes in units)
        {
            if (_headers.Accept(HevcNalUnit.Parse(bytes.Span), cancellationToken) is not null)
                throw new MalformedFileException("An HEVC parameter set array holds a slice segment.");
        }
    }

    // One picture from its NAL units in decoding order; parameter sets and SEI messages may come among them.
    internal HevcPicture DecodePicture(IEnumerable<ReadOnlyMemory<byte>> units, CancellationToken cancellationToken)
    {
        HevcPicture? picture = null;
        HevcPictureMaps? maps = null;
        HevcPictureDecoder? decoder = null;
        foreach (ReadOnlyMemory<byte> bytes in units)
        {
            HevcNalUnit unit = HevcNalUnit.Parse(bytes.Span);
            if (_headers.Accept(unit, cancellationToken) is not { } segment)
                continue;
            if (segment.FirstInPicture)
            {
                if (picture is not null)
                    throw new MalformedFileException("An HEVC image holds more than one picture.");
                HevcSps sps = segment.Pps.Sps;
                Limits?.CheckImage(sps.Width, sps.Height);
                Charge?.Invoke(
                    HevcPicture.Bytes(sps) + HevcPictureMaps.Bytes(sps) + HevcSaoFilter.CopyBytes(sps),
                    $"an HEVC {sps.Width}x{sps.Height} picture"
                );
                picture = new HevcPicture(sps);
                maps = new HevcPictureMaps(sps);
                maps.Begin(segment.Pps, picture);
                decoder = new HevcPictureDecoder(maps, Trace);
            }
            else if (decoder is null)
            {
                throw new MalformedFileException("An HEVC picture's first slice segment is missing.");
            }

            decoder!.Decode(segment, unit, null, cancellationToken);
        }

        if (picture is null)
            throw new MalformedFileException("An HEVC image holds no slice segment.");
        maps!.CheckComplete();
        HevcDeblocking.Deblock(picture, maps, cancellationToken);
        HevcSaoFilter.Apply(picture, maps, cancellationToken);
        picture.Hash = _headers.PictureHash;
        return picture;
    }

    // One picture from a HEIF sample: NAL units each led by its size in lengthSize bytes (hvcC's lengthSizeMinusOne
    // plus 1).
    internal HevcPicture DecodeSample(ReadOnlyMemory<byte> sample, int lengthSize, CancellationToken cancellationToken) =>
        DecodePicture(SplitSample(sample, lengthSize), cancellationToken);

    // The SPS a HEIF sample's first slice segment activates, read from the headers alone.
    internal HevcSps ReadActiveSps(ReadOnlyMemory<byte> sample, int lengthSize, CancellationToken cancellationToken)
    {
        foreach (ReadOnlyMemory<byte> bytes in SplitSample(sample, lengthSize))
        {
            if (_headers.Accept(HevcNalUnit.Parse(bytes.Span), cancellationToken) is { } segment)
                return segment.Pps.Sps;
        }

        throw new MalformedFileException("An HEVC image holds no slice segment.");
    }

    // The units are read as they are used, so a sample of many tiny units costs no memory in proportion to their count:
    // each is parsed, and passes the heic.nal checkpoint, before the next is read.
    internal static IEnumerable<ReadOnlyMemory<byte>> SplitSample(ReadOnlyMemory<byte> sample, int lengthSize)
    {
        if (lengthSize is not (1 or 2 or 4))
            throw new MalformedFileException($"An HEVC NAL unit length size of {lengthSize} bytes is not 1, 2 or 4.");
        return Units(sample, lengthSize);
    }

    private static IEnumerable<ReadOnlyMemory<byte>> Units(ReadOnlyMemory<byte> sample, int lengthSize)
    {
        int position = 0;
        while (position < sample.Length)
        {
            if (sample.Length - position < lengthSize)
                throw new MalformedFileException("An HEVC sample ends inside a NAL unit length.");
            long length = 0;
            for (int i = 0; i < lengthSize; i++)
                length = (length << 8) | sample.Span[position + i];
            position += lengthSize;
            if (length > sample.Length - position)
                throw new MalformedFileException("An HEVC NAL unit runs past the end of its sample.");
            yield return sample.Slice(position, (int)length);
            position += (int)length;
        }
    }
}
