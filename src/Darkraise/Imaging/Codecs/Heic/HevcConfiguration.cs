using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

namespace Darkraise.Imaging.Codecs.Heic;

// An hvcC payload, HEVCDecoderConfigurationRecord of ISO/IEC 14496-15 8.3.3.1: the NAL unit length size of the item's
// data and the parameter set arrays, in their order. A HEIF image item carries its SPS here, so a record without one is
// malformed. Parse checks the whole record in one pass and keeps no list: a record of many tiny units would otherwise
// cost several times its own size, so Units walks the arrays again each time it is read.
internal sealed class HevcConfiguration
{
    private const int FixedBytes = 23;

    private readonly ReadOnlyMemory<byte> _payload;

    private HevcConfiguration(int lengthSize, ReadOnlyMemory<byte> payload)
    {
        LengthSize = lengthSize;
        _payload = payload;
    }

    public int LengthSize { get; }

    public IEnumerable<ReadOnlyMemory<byte>> Units
    {
        get
        {
            int arrays = _payload.Span[22];
            int at = FixedBytes;
            for (int array = 0; array < arrays; array++)
            {
                int count = BinaryPrimitives.ReadUInt16BigEndian(_payload.Span[(at + 1)..]);
                at += 3;
                for (int n = 0; n < count; n++)
                {
                    int length = BinaryPrimitives.ReadUInt16BigEndian(_payload.Span[at..]);
                    at += 2;
                    yield return _payload.Slice(at, length);
                    at += length;
                }
            }
        }
    }

    public static HevcConfiguration Parse(ReadOnlyMemory<byte> payload)
    {
        ReadOnlySpan<byte> bytes = payload.Span;
        if (bytes.Length < FixedBytes)
        {
            throw new MalformedFileException(
                $"box 'hvcC' holds {bytes.Length} bytes, fewer than its record's {FixedBytes} fixed bytes."
            );
        }

        int lengthSize = (bytes[21] & 3) + 1;
        int arrays = bytes[22];
        int at = FixedBytes;
        bool hasSps = false;
        for (int array = 0; array < arrays; array++)
        {
            if (bytes.Length - at < 3)
                throw Truncated(array);
            int type = bytes[at] & 63;
            int count = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 1)..]);
            at += 3;
            // Each NAL unit takes at least its two length bytes, so the count cannot exceed what is left.
            if (count > (bytes.Length - at) / 2)
                throw Truncated(array);
            for (int n = 0; n < count; n++)
            {
                if (bytes.Length - at < 2)
                    throw Truncated(array);
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
                at += 2;
                if (length > bytes.Length - at)
                    throw Truncated(array);
                at += length;
            }

            hasSps |= type == HevcNalTypes.Sps && count > 0;
        }

        if (!hasSps)
            throw new MalformedFileException("box 'hvcC' holds no SPS.");
        return new HevcConfiguration(lengthSize, payload);
    }

    private static MalformedFileException Truncated(int array) => new($"box 'hvcC' ends inside its NAL unit array {array}.");
}
