// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/dec_jpeg_data.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Jpeg;

// DecodeJPEGData: a jbrd box's bundle, then one Brotli stream holding, in order, the APP segments of unknown kind, the
// COM segments, the data between markers and the data after EOI. The segments of known kind get their marker, length
// and tag here and their payload later (the ICC profile, the Exif and xml boxes). Every byte the stream inflates to is
// charged to the budget before its array is requested.
internal static class JxlJpegDataReader
{
    // "ICC_PROFILE" with its terminating zero.
    private static ReadOnlySpan<byte> IccTag => "ICC_PROFILE\0"u8;

    // "Exif" and two zeros.
    private static ReadOnlySpan<byte> ExifTag => "Exif\0\0"u8;

    // "http://ns.adobe.com/xap/1.0/" with its terminating zero.
    private static ReadOnlySpan<byte> XmpTag => "http://ns.adobe.com/xap/1.0/\0"u8;

    public static JxlJpegData Decode(ReadOnlyMemory<byte> encoded, JxlDecodeBudget budget, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(budget);
        var reader = new JxlBitReader(encoded);
        var data = JxlJpegData.Read(reader, cancellationToken);
        reader.JumpToByteBoundary();

        // Every array the stream fills, charged before any is allocated.
        foreach (uint size in data.AppSizes)
        {
            budget.Charge(size, "jbrd segment");
        }

        foreach (uint size in data.ComSizes.Concat(data.InterMarkerSizes))
        {
            budget.Charge(size, "jbrd segment");
        }

        budget.Charge(data.TailSize, "jbrd tail data");
        JxlCheckpoints.Check(JxlCheckpoint.JpegData, 0, cancellationToken);

        using var stream = new SegmentStream(encoded[(int)(reader.Position >> 3)..]);
        int numIcc = 0;
        long segment = 0;
        for (int i = 0; i < data.AppSizes.Length; i++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegData, ++segment, cancellationToken);
            var marker = new byte[data.AppSizes[i]];
            data.AppData[i] = marker;
            if (data.AppMarkerTypes[i] != JxlAppMarkerType.Unknown)
            {
                int sizeMinus1 = marker.Length - 1;
                marker[1] = (byte)(sizeMinus1 >> 8);
                marker[2] = (byte)sizeMinus1;
                if (data.AppMarkerTypes[i] == JxlAppMarkerType.Icc)
                {
                    if (marker.Length < 17)
                    {
                        throw JxlJpegData.Malformed("A JPEG XL jbrd ICC segment is shorter than 17 bytes.");
                    }

                    marker[0] = 0xE2;
                    IccTag.CopyTo(marker.AsSpan(3));
                    marker[15] = (byte)++numIcc;
                }
            }
            else
            {
                stream.Read(marker);
                CheckSegmentLength(marker);
            }
        }

        for (int i = 0; i < data.AppSizes.Length; i++)
        {
            byte[] marker = data.AppData[i];
            switch (data.AppMarkerTypes[i])
            {
                case JxlAppMarkerType.Icc:
                    marker[16] = (byte)numIcc;
                    break;
                case JxlAppMarkerType.Exif:
                    marker[0] = 0xE1;
                    if (marker.Length < 3 + ExifTag.Length)
                    {
                        throw JxlJpegData.Malformed("A JPEG XL jbrd Exif segment is too short for its tag.");
                    }

                    ExifTag.CopyTo(marker.AsSpan(3));
                    break;
                case JxlAppMarkerType.Xmp:
                    marker[0] = 0xE1;
                    if (marker.Length < 3 + XmpTag.Length)
                    {
                        throw JxlJpegData.Malformed("A JPEG XL jbrd XMP segment is too short for its tag.");
                    }

                    XmpTag.CopyTo(marker.AsSpan(3));
                    break;
            }
        }

        for (int i = 0; i < data.ComSizes.Length; i++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegData, ++segment, cancellationToken);
            var marker = new byte[data.ComSizes[i]];
            stream.Read(marker);
            CheckSegmentLength(marker);
            data.ComData[i] = marker;
        }

        data.InterMarkerData = new byte[data.InterMarkerSizes.Length][];
        for (int i = 0; i < data.InterMarkerSizes.Length; i++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.JpegData, ++segment, cancellationToken);
            var bytes = new byte[data.InterMarkerSizes[i]];
            stream.Read(bytes);
            data.InterMarkerData[i] = bytes;
        }

        JxlCheckpoints.Check(JxlCheckpoint.JpegData, ++segment, cancellationToken);
        data.TailData = new byte[data.TailSize];
        stream.Read(data.TailData);
        stream.CheckEnd();
        return data;
    }

    private static void CheckSegmentLength(byte[] marker)
    {
        if ((marker[1] * 256) + marker[2] + 1 != marker.Length)
        {
            throw JxlJpegData.Malformed("A JPEG XL jbrd segment's length bytes disagree with its size.");
        }
    }

    // The box's Brotli stream read segment by segment: each read fills its destination, and the stream must end after
    // the last one with no input left over.
    private sealed class SegmentStream(ReadOnlyMemory<byte> input) : IDisposable
    {
        private BrotliDecoder _decoder;
        private ReadOnlyMemory<byte> _input = input;
        private bool _finished;

        public void Read(Span<byte> destination)
        {
            while (!destination.IsEmpty)
            {
                if (_finished)
                {
                    throw JxlJpegData.Malformed("The JPEG XL jbrd box's Brotli stream ends before the segments it declares.");
                }

                var status = _decoder.Decompress(_input.Span, destination, out int consumed, out int written);
                _input = _input[consumed..];
                destination = destination[written..];
                switch (status)
                {
                    case OperationStatus.InvalidData:
                        throw Corrupt();
                    case OperationStatus.Done:
                        _finished = true;
                        break;
                    case OperationStatus.NeedMoreData when consumed == 0 && written == 0:
                        throw Incomplete();
                }
            }
        }

        public void CheckEnd()
        {
            if (!_finished)
            {
                Span<byte> probe = stackalloc byte[1];
                var status = _decoder.Decompress(_input.Span, probe, out int consumed, out int written);
                _input = _input[consumed..];
                if (written != 0 || status == OperationStatus.DestinationTooSmall)
                {
                    throw JxlJpegData.Malformed("The JPEG XL jbrd box's Brotli stream holds more than the segments it declares.");
                }

                switch (status)
                {
                    case OperationStatus.NeedMoreData:
                        throw Incomplete();
                    case OperationStatus.InvalidData:
                        throw Corrupt();
                }
            }

            if (!_input.IsEmpty)
            {
                throw JxlJpegData.Malformed("The JPEG XL jbrd box has data after its Brotli stream.");
            }
        }

        public void Dispose() => _decoder.Dispose();

        private static MalformedFileException Incomplete() => new("The JPEG XL jbrd box's Brotli stream is incomplete.");

        private static MalformedFileException Corrupt() => new("The JPEG XL jbrd box's Brotli stream is corrupt.");
    }
}
