// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/jpeg/jpeg_data.cc, enc_jpeg_data.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Jpeg;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Jpeg;

// EncodeJPEGData: the jbrd box's bundle, which JxlJpegData.Read reads (JPEGData::VisitFields for a writer), then one
// Brotli stream of the segments the box does not refer to and the other bytes kept. JxlJpegParser refuses what the
// fields cannot hold.
internal static class JxlJpegDataFields
{
    private const int BrotliQuality = 9;
    private const int BrotliWindow = 22;

    // What is compressed between two looks at the token.
    private const int BrotliPiece = 1 << 16;

    public static byte[] Write(JxlJpegData jpeg, CancellationToken cancellationToken)
    {
        var writer = new JxlBitWriter();
        WriteFields(new JxlFieldWriter(writer), jpeg, cancellationToken);
        writer.ZeroPadToByte();
        var box = new ArrayBufferWriter<byte>();
        box.Write(writer.Written);

        // Not a BrotliStream, which finishes what it holds when a cancelled write disposes it.
        var encoder = new BrotliEncoder(BrotliQuality, BrotliWindow);
        try
        {
            foreach (byte[] part in Content(jpeg))
            {
                for (int start = 0; start < part.Length; start += BrotliPiece)
                {
                    JxlCheckpoints.Check(JxlCheckpoint.JpegBytes, start, cancellationToken);
                    ReadOnlySpan<byte> piece = part.AsSpan(start, Math.Min(BrotliPiece, part.Length - start));
                    Compress(ref encoder, piece, isLast: false, box);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            Compress(ref encoder, [], isLast: true, box);
        }
        finally
        {
            encoder.Dispose();
        }

        return box.WrittenSpan.ToArray();
    }

    private static void Compress(ref BrotliEncoder encoder, ReadOnlySpan<byte> piece, bool isLast, ArrayBufferWriter<byte> box)
    {
        OperationStatus status;
        do
        {
            status = encoder.Compress(piece, box.GetSpan(BrotliPiece), out int read, out int written, isLast);
            piece = piece[read..];
            box.Advance(written);
        } while (status == OperationStatus.DestinationTooSmall);

        if (status != OperationStatus.Done)
        {
            throw new InvalidOperationException($"The Brotli encoder ended with {status}.");
        }
    }

    private static IEnumerable<byte[]> Content(JxlJpegData jpeg) =>
        jpeg
            .AppData.Where((_, i) => jpeg.AppMarkerTypes[i] == JxlAppMarkerType.Unknown)
            .Concat(jpeg.ComData)
            .Concat(jpeg.InterMarkerData)
            .Append(jpeg.TailData);

    private static void WriteFields(JxlFieldWriter fields, JxlJpegData jpeg, CancellationToken cancellationToken)
    {
        fields.Bool(false, jpeg.Components.Length == 1);
        foreach (byte marker in jpeg.MarkerOrder)
        {
            fields.Bits(6, 0, (uint)(marker - 0xC0));
        }

        for (int i = 0; i < jpeg.AppData.Length; i++)
        {
            fields.U32(
                JxlU32.Val(0),
                JxlU32.Val(1),
                JxlU32.BitsOffset(1, 2),
                JxlU32.BitsOffset(2, 4),
                0,
                (uint)jpeg.AppMarkerTypes[i]
            );
            fields.Bits(16, 0, (uint)jpeg.AppData[i].Length - 1);
        }

        foreach (byte[] segment in jpeg.ComData)
        {
            fields.Bits(16, 0, (uint)segment.Length - 1);
        }

        WriteQuantTables(fields, jpeg);
        fields.U32(
            JxlU32.Val(4),
            JxlU32.BitsOffset(3, 2),
            JxlU32.BitsOffset(4, 10),
            JxlU32.BitsOffset(6, 26),
            4,
            (uint)jpeg.HuffmanCodes.Length
        );
        foreach (var code in jpeg.HuffmanCodes)
        {
            WriteHuffmanCode(fields, code);
        }

        foreach (var scan in jpeg.Scans)
        {
            WriteScan(fields, scan);
        }

        if (jpeg.MarkerOrder.Contains((byte)0xDD))
        {
            fields.Bits(16, 0, jpeg.RestartInterval);
        }

        foreach (var scan in jpeg.Scans)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteRuns(fields, scan);
        }

        foreach (byte[] between in jpeg.InterMarkerData)
        {
            fields.Bits(16, 0, (uint)between.Length);
        }

        fields.U32(
            JxlU32.Val(0),
            JxlU32.BitsOffset(8, 1),
            JxlU32.BitsOffset(16, 257),
            JxlU32.BitsOffset(22, 65793),
            0,
            (uint)jpeg.TailData.Length
        );
        fields.Bool(false, jpeg.HasZeroPaddingBit);
        if (jpeg.HasZeroPaddingBit)
        {
            fields.Bits(24, 0, (uint)jpeg.PaddingBits.Length);
            foreach (byte bit in jpeg.PaddingBits)
            {
                fields.Bool(false, bit != 0);
            }
        }
    }

    private static void WriteQuantTables(JxlFieldWriter fields, JxlJpegData jpeg)
    {
        fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 2, (uint)jpeg.Quant.Length);
        foreach (var table in jpeg.Quant)
        {
            fields.Bits(1, 0, table.Precision);
            fields.Bits(2, 0, table.Index);
            fields.Bool(true, table.IsLast);
        }

        // JPEGComponentType: gray, YCbCr, RGB or custom ids.
        const uint Custom = 3;
        uint[] ids = Array.ConvertAll(jpeg.Components, component => component.Id);
        uint type =
            ids is [1] ? 0
            : ids is [1, 2, 3] ? 1
            : ids is ['R', 'G', 'B'] ? 2
            : Custom;
        fields.Bits(2, 1, type);
        if (type == Custom)
        {
            fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 3, (uint)ids.Length);
            foreach (uint id in ids)
            {
                fields.Bits(8, 0, id);
            }
        }

        foreach (var component in jpeg.Components)
        {
            fields.Bits(2, 0, component.QuantIndex);
        }
    }

    private static void WriteHuffmanCode(JxlFieldWriter fields, JxlJpegHuffmanCode code)
    {
        fields.Bool(false, (code.SlotId & 0x10) != 0);
        fields.Bits(2, 0, (uint)code.SlotId & 0xF);
        fields.Bool(true, code.IsLast);
        uint symbols = 0;
        foreach (uint count in code.Counts)
        {
            fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.BitsOffset(3, 2), JxlU32.BitsOffset(8, 0), 0, count);
            symbols += count;
        }

        for (int i = 0; i < symbols; i++)
        {
            fields.U32(
                JxlU32.BitsOffset(2, 0),
                JxlU32.BitsOffset(2, 4),
                JxlU32.BitsOffset(4, 8),
                JxlU32.BitsOffset(8, 1),
                0,
                code.Values[i]
            );
        }
    }

    private static void WriteScan(JxlFieldWriter fields, JxlJpegScanInfo scan)
    {
        fields.U32(JxlU32.Val(1), JxlU32.Val(2), JxlU32.Val(3), JxlU32.Val(4), 1, (uint)scan.Components.Length);
        fields.Bits(6, 0, scan.Ss);
        fields.Bits(6, 63, scan.Se);
        fields.Bits(4, 0, scan.Al);
        fields.Bits(4, 0, scan.Ah);
        foreach (var component in scan.Components)
        {
            fields.Bits(2, 0, component.ComponentIndex);
            fields.Bits(2, 0, component.AcTable);
            fields.Bits(2, 0, component.DcTable);
        }

        // last_needed_pass, which libjxl leaves at 0.
        fields.U32(JxlU32.Val(0), JxlU32.Val(1), JxlU32.Val(2), JxlU32.BitsOffset(3, 3), 0, 0);
    }

    // The blocks of the reset points and extra zero runs, each as its distance from the block after the one before it.
    private static void WriteRuns(JxlFieldWriter fields, JxlJpegScanInfo scan)
    {
        WriteRunCount(fields, scan.ResetPoints.Length);
        uint next = 0;
        foreach (uint block in scan.ResetPoints)
        {
            WriteBlockDelta(fields, block - next);
            next = block + 1;
        }

        WriteRunCount(fields, scan.ExtraZeroRuns.Length);
        next = 0;
        foreach (var (block, count) in scan.ExtraZeroRuns)
        {
            fields.U32(JxlU32.Val(1), JxlU32.BitsOffset(2, 2), JxlU32.BitsOffset(4, 5), JxlU32.BitsOffset(8, 20), 1, count);
            WriteBlockDelta(fields, block - next);
            next = block + 1;
        }
    }

    private static void WriteRunCount(JxlFieldWriter fields, int count) =>
        fields.U32(JxlU32.Val(0), JxlU32.BitsOffset(2, 1), JxlU32.BitsOffset(4, 4), JxlU32.BitsOffset(16, 20), 0, (uint)count);

    private static void WriteBlockDelta(JxlFieldWriter fields, uint delta) =>
        fields.U32(JxlU32.Val(0), JxlU32.BitsOffset(3, 1), JxlU32.BitsOffset(5, 9), JxlU32.BitsOffset(28, 41), 0, delta);
}
