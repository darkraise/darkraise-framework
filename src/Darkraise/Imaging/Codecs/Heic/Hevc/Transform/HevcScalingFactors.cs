// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComTrQuant.cpp, source/Lib/TLibCommon/TComRom.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

// ScalingFactor of 7.4.5 for every sizeId and matrixId of one scaling_list_data(), raster order (y * size + x), as
// HM's processScalingListDec expands them: the 4x4 or 8x8 list, each entry repeated over a ratio x ratio square for
// 16x16 and 32x32, the DC value at (0, 0). The 32x32 size has matrixIds 0 and 3 only (4:2:0 and 4:0:0).
internal sealed class HevcScalingFactors
{
    private readonly int[]?[] _factors = new int[HevcScalingList.Sizes * HevcScalingList.Matrices][];

    private HevcScalingFactors() { }

    internal ReadOnlySpan<int> Factors(int sizeId, int matrixId) =>
        _factors[(sizeId * HevcScalingList.Matrices) + matrixId]
        ?? throw new InvalidOperationException($"No scaling factors for sizeId {sizeId}, matrixId {matrixId}.");

    internal static HevcScalingFactors Create(HevcScalingList list)
    {
        var factors = new HevcScalingFactors();
        Span<int> matrix = stackalloc int[64];
        for (int sizeId = 0; sizeId < HevcScalingList.Sizes; sizeId++)
        {
            int step = sizeId == 3 ? 3 : 1;
            int listSize = sizeId == 0 ? 4 : 8;
            Span<int> raster = matrix[..(listSize * listSize)];
            for (int matrixId = 0; matrixId < HevcScalingList.Matrices; matrixId += step)
            {
                if (list.Coefficients(sizeId, matrixId) is { } coded)
                {
                    ReadOnlySpan<byte> scan = HevcScan.Diagonal(listSize);
                    for (int i = 0; i < coded.Length; i++)
                        raster[scan[i]] = coded[i];
                }
                else
                {
                    DefaultMatrix(sizeId, list.DefaultOf(sizeId, matrixId)).CopyTo(raster);
                }

                factors._factors[(sizeId * HevcScalingList.Matrices) + matrixId] = Expand(
                    raster,
                    list.Dc(sizeId, matrixId),
                    sizeId
                );
            }
        }

        return factors;
    }

    // Tables 7-5 and 7-6 in raster order: flat 16 for 4x4, else the intra list for matrixIds 0 to 2 and the inter
    // list for 3 to 5.
    internal static ReadOnlySpan<int> DefaultMatrix(int sizeId, int matrixId) =>
        sizeId == 0 ? Flat4x4
        : matrixId < 3 ? Intra8x8
        : Inter8x8;

    // processScalingListDec without the quantizer scale: matrix is the 4x4 (sizeId 0) or 8x8 list in raster order.
    internal static int[] Expand(ReadOnlySpan<int> matrix, int dc, int sizeId)
    {
        int size = 4 << sizeId;
        int listSize = sizeId == 0 ? 4 : 8;
        int ratio = size / listSize;
        int[] factors = new int[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
                factors[(y * size) + x] = matrix[(listSize * (y / ratio)) + (x / ratio)];
        }

        if (ratio > 1)
            factors[0] = dc;
        return factors;
    }

    private static ReadOnlySpan<int> Flat4x4 => [16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16];

    private static ReadOnlySpan<int> Intra8x8 =>
        [
            16,
            16,
            16,
            16,
            17,
            18,
            21,
            24,
            16,
            16,
            16,
            16,
            17,
            19,
            22,
            25,
            16,
            16,
            17,
            18,
            20,
            22,
            25,
            29,
            16,
            16,
            18,
            21,
            24,
            27,
            31,
            36,
            17,
            17,
            20,
            24,
            30,
            35,
            41,
            47,
            18,
            19,
            22,
            27,
            35,
            44,
            54,
            65,
            21,
            22,
            25,
            31,
            41,
            54,
            70,
            88,
            24,
            25,
            29,
            36,
            47,
            65,
            88,
            115,
        ];

    private static ReadOnlySpan<int> Inter8x8 =>
        [
            16,
            16,
            16,
            16,
            17,
            18,
            20,
            24,
            16,
            16,
            16,
            17,
            18,
            20,
            24,
            25,
            16,
            16,
            17,
            18,
            20,
            24,
            25,
            28,
            16,
            17,
            18,
            20,
            24,
            25,
            28,
            33,
            17,
            18,
            20,
            24,
            25,
            28,
            33,
            41,
            18,
            20,
            24,
            25,
            28,
            33,
            41,
            54,
            20,
            24,
            25,
            28,
            33,
            41,
            54,
            71,
            24,
            25,
            28,
            33,
            41,
            54,
            71,
            91,
        ];
}
