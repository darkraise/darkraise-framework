using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Tiff;

// Brings a decompressed row to the form TiffSampleRows reads (D7): samples of 16, 24 and 32 bits little-endian, every
// other depth as stored. As libtiff's tif_predict.c does, a big-endian file's samples are swapped before horizontal
// differencing (2) is undone, and the floating-point predictor (3) both undoes its byte differencing and brings its byte
// planes, stored most significant first, back together in little-endian order.
internal static class TiffPredictor
{
    // stride is the samples of a pixel in the row: the page's for chunky data, 1 for a plane.
    public static void Apply(Span<byte> row, int predictor, int bitsPerSample, int stride, bool littleEndian, Span<byte> scratch)
    {
        if (predictor == 3)
        {
            UndoFloatingPoint(row, bitsPerSample / 8, stride, scratch);
            return;
        }

        if (!littleEndian && bitsPerSample is 16 or 24 or 32)
        {
            Swap(row, bitsPerSample / 8);
        }

        if (predictor == 2)
        {
            UndoHorizontal(row, bitsPerSample, stride);
        }
    }

    private static void Swap(Span<byte> row, int bytes)
    {
        for (int i = 0; i + bytes <= row.Length; i += bytes)
        {
            row.Slice(i, bytes).Reverse();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void UndoHorizontal(Span<byte> row, int bitsPerSample, int stride)
    {
        switch (bitsPerSample)
        {
            case 8:
                for (int i = stride; i < row.Length; i++)
                {
                    row[i] = (byte)(row[i] + row[i - stride]);
                }

                break;
            case 16:
                for (int i = stride; i < row.Length / 2; i++)
                {
                    ushort sum = (ushort)(
                        BinaryPrimitives.ReadUInt16LittleEndian(row[(i * 2)..])
                        + BinaryPrimitives.ReadUInt16LittleEndian(row[((i - stride) * 2)..])
                    );
                    BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], sum);
                }

                break;
            case 32:
                for (int i = stride; i < row.Length / 4; i++)
                {
                    uint sum =
                        BinaryPrimitives.ReadUInt32LittleEndian(row[(i * 4)..])
                        + BinaryPrimitives.ReadUInt32LittleEndian(row[((i - stride) * 4)..]);
                    BinaryPrimitives.WriteUInt32LittleEndian(row[(i * 4)..], sum);
                }

                break;
        }
    }

    // fpAcc: the row's bytes were differenced as one sequence with the pixel's stride, after each sample's bytes were
    // split into planes, most significant first.
    private static void UndoFloatingPoint(Span<byte> row, int bytes, int stride, Span<byte> scratch)
    {
        for (int i = stride; i < row.Length; i++)
        {
            row[i] = (byte)(row[i] + row[i - stride]);
        }

        int samples = row.Length / bytes;
        Span<byte> planes = scratch[..row.Length];
        row.CopyTo(planes);
        for (int s = 0; s < samples; s++)
        {
            for (int b = 0; b < bytes; b++)
            {
                row[(s * bytes) + b] = planes[((bytes - b - 1) * samples) + s];
            }
        }
    }
}
