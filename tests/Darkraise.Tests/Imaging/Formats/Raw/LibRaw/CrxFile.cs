using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.LibRaw;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// The track of the most samples of a CR3, found by the names of its boxes: the decoder is tested without the file's reader.
internal sealed record CrxFile(RawStream Stream, byte[] Header)
{
    private const int MostMovieBytes = 256 * 1024;

    public static CrxFile Read(IByteSource source)
    {
        byte[] file = new byte[(int)Math.Min(source.Length, MostMovieBytes)];
        source.ReadAt(0, file);
        CrxFile? largest = null;
        for (int at = 0; Find(file, "CMP1"u8, at) is var found && found >= 0; at = found + 4)
        {
            int length = (int)Integer(file, found - 4) - 8;
            byte[] header = file.AsSpan(found + 4, length).ToArray();
            int place = Find(file, "co64"u8, found) + 12;
            int size = Find(file, "stsz"u8, found) + 8;
            uint bytes = Integer(file, size) == 0 ? Integer(file, size + 8) : Integer(file, size);
            var stream = new RawStream(BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(place)), bytes, 14);
            if (largest is null || Samples(header) > Samples(largest.Header))
                largest = new CrxFile(stream, header);
        }

        return largest!;
    }

    public RawFrame Decode(
        IByteSource source,
        int workers,
        DecodeLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        var context = new RawDecodeContext(limits ?? DecodeLimits.Default, workers, cancellationToken);
        RawFrame frame = Frame((int)Integer(Header, 8), (int)Integer(Header, 12));
        try
        {
            LaterDecoders.Crx(source, Stream, Header, frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public static RawFrame Frame(int width, int height)
    {
        var area = new RectI(0, 0, width, height);
        var facts = new RawFrameFacts
        {
            ActiveArea = area,
            Crop = area,
            Levels = null!,
            Color = default,
        };
        return RawFrame.Create(width, height, 1, false, facts, DecodeLimits.Default);
    }

    private static long Samples(byte[] header) => (long)Integer(header, 8) * Integer(header, 12);

    private static uint Integer(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));

    private static int Find(byte[] file, ReadOnlySpan<byte> name, int start)
    {
        int found = file.AsSpan(start).IndexOf(name);
        return found < 0 ? -1 : start + found;
    }
}
