// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComPrediction.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

// Intra sample prediction, 8.4.4.2.4 to 8.4.4.2.6, from a reference line in HevcIntraReferences' layout (already
// substituted and, where filterFlag says so, filtered). The boundary filters of DC and of the pure horizontal and
// vertical modes apply to luma blocks below 32x32 only; disableIntraBoundaryFilter is a range extension.
internal static class HevcIntraPredictor
{
    internal const int Planar = 0;
    internal const int Dc = 1;
    internal const int Horizontal = 10;
    internal const int Vertical = 26;
    internal const int Modes = 35;

    // HM's angTable and invAngTable, indexed by the distance of the mode from pure horizontal or vertical: Table 8-4's
    // intraPredAngle and Table 8-5's invAngle without their signs.
    private static ReadOnlySpan<int> Angles => [0, 2, 5, 9, 13, 17, 21, 26, 32];

    private static ReadOnlySpan<int> InverseAngles => [0, 4096, 1638, 910, 630, 482, 390, 315, 256];

    // 8.4.3 for 4:2:0 (Table 8-2): intra_chroma_pred_mode 0 to 3 name planar, vertical, horizontal and DC, replaced by
    // mode 34 when the luma mode is that one; 4 takes the luma mode.
    internal static int ChromaMode(int intraChromaPredMode, int lumaMode)
    {
        if (intraChromaPredMode == 4)
            return lumaMode;
        int mode = intraChromaPredMode switch
        {
            0 => Planar,
            1 => Vertical,
            2 => Horizontal,
            3 => Dc,
            _ => throw new ArgumentOutOfRangeException(nameof(intraChromaPredMode)),
        };
        return mode == lumaMode ? 34 : mode;
    }

    internal static void Predict(
        ReadOnlySpan<ushort> line,
        Span<ushort> target,
        int stride,
        int log2Size,
        int mode,
        bool luma,
        int bitDepth
    )
    {
        bool boundary = luma && log2Size < 5;
        switch (mode)
        {
            case Planar:
                PredictPlanar(line, target, stride, log2Size);
                break;
            case Dc:
                PredictDc(line, target, stride, log2Size, boundary);
                break;
            default:
                PredictAngular(line, target, stride, log2Size, mode, boundary, bitDepth);
                break;
        }
    }

    // 8.4.4.2.5 (HM's xPredIntraPlanar).
    private static void PredictPlanar(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size)
    {
        int size = 1 << log2Size;
        int topRight = Above(line, size, size);
        int bottomLeft = Left(line, size, size);
        for (int y = 0; y < size; y++)
        {
            int left = Left(line, size, y);
            Span<ushort> row = target.Slice(y * stride, size);
            for (int x = 0; x < size; x++)
            {
                int value =
                    ((size - 1 - x) * left)
                    + ((x + 1) * topRight)
                    + ((size - 1 - y) * Above(line, size, x))
                    + ((y + 1) * bottomLeft)
                    + size;
                row[x] = (ushort)(value >> (log2Size + 1));
            }
        }
    }

    // 8.4.4.2.6 for DC (HM's predIntraGetPredValDC and xDCPredFiltering).
    private static void PredictDc(ReadOnlySpan<ushort> line, Span<ushort> target, int stride, int log2Size, bool boundary)
    {
        int size = 1 << log2Size;
        int sum = size;
        for (int i = 0; i < size; i++)
            sum += Above(line, size, i) + Left(line, size, i);
        int dc = sum >> (log2Size + 1);
        for (int y = 0; y < size; y++)
            target.Slice(y * stride, size).Fill((ushort)dc);
        if (!boundary)
            return;
        target[0] = (ushort)((Left(line, size, 0) + (2 * dc) + Above(line, size, 0) + 2) >> 2);
        for (int x = 1; x < size; x++)
            target[x] = (ushort)((Above(line, size, x) + (3 * dc) + 2) >> 2);
        for (int y = 1; y < size; y++)
            target[y * stride] = (ushort)((Left(line, size, y) + (3 * dc) + 2) >> 2);
    }

    // 8.4.4.2.6 for modes 2 to 34 (HM's xPredIntraAng). A horizontal mode predicts along the left column the way a
    // vertical mode predicts along the top row, so main is the column for horizontal modes and the output is written
    // transposed.
    private static void PredictAngular(
        ReadOnlySpan<ushort> line,
        Span<ushort> target,
        int stride,
        int log2Size,
        int mode,
        bool boundary,
        int bitDepth
    )
    {
        int size = 1 << log2Size;
        bool vertical = mode >= 18;
        int angleMode = vertical ? mode - Vertical : -(mode - Horizontal);
        int angle = Math.Sign(angleMode) * Angles[Math.Abs(angleMode)];

        // main[m + size] is ref[m] of 8.4.4.2.6, for m from -size to 2 * size.
        Span<int> main = stackalloc int[(3 * size) + 1];
        for (int m = 0; m <= 2 * size; m++)
            main[m + size] = vertical ? Above(line, size, m - 1) : Left(line, size, m - 1);
        if (angle < 0)
        {
            int inverse = InverseAngles[Math.Abs(angleMode)];
            int sum = 128;
            for (int m = -1; m > (size * angle) >> 5; m--)
            {
                sum += inverse;
                main[m + size] = vertical ? Left(line, size, (sum >> 8) - 1) : Above(line, size, (sum >> 8) - 1);
            }
        }

        for (int j = 0; j < size; j++)
        {
            int position = (j + 1) * angle;
            int whole = position >> 5;
            int fraction = position & 31;
            for (int i = 0; i < size; i++)
            {
                int at = i + whole + 1 + size;
                int value = fraction == 0 ? main[at] : (((32 - fraction) * main[at]) + (fraction * main[at + 1]) + 16) >> 5;
                target[vertical ? (j * stride) + i : (i * stride) + j] = (ushort)value;
            }
        }

        if (angle != 0 || !boundary)
            return;
        int corner = Left(line, size, -1);
        int maximum = (1 << bitDepth) - 1;
        for (int k = 0; k < size; k++)
        {
            int side = vertical ? Left(line, size, k) : Above(line, size, k);
            int index = vertical ? k * stride : k;
            target[index] = (ushort)Math.Clamp(target[index] + ((side - corner) >> 1), 0, maximum);
        }
    }

    // p[-1][y] for y from -1 to 2 * size - 1.
    private static int Left(ReadOnlySpan<ushort> line, int size, int y) => line[(2 * size) - 1 - y];

    // p[x][-1] for x from -1 to 2 * size - 1.
    private static int Above(ReadOnlySpan<ushort> line, int size, int x) => line[(2 * size) + 1 + x];
}
