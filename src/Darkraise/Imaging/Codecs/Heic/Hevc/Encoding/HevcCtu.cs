using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// One CTU's result: written by the CTU search and then the SAO search, read by the syntax writer. The picture encoder
// owns the only instance and reuses it, so nobody keeps a span of it past the CTU.
internal sealed class HevcCtu
{
    internal const int Size = 64;

    // The CTU's position in luma samples, multiples of 64.
    internal int X { get; set; }
    internal int Y { get; set; }

    // Quantised levels. A TU's levels are contiguous and row by row; the TU at (x, y) of the component's block starts at
    // the z-order index of its 4x4 unit times 16. Entries of a TU whose coded block flag is clear are undefined.
    internal readonly short[] LevelsY = new short[Size * Size];
    internal readonly short[] LevelsCb = new short[Size * Size / 4];
    internal readonly short[] LevelsCr = new short[Size * Size / 4];

    // Index 0 to 2 for Y, Cb, Cr. The parameters are the merged ones when MergeLeft or MergeUp is set, so the CTUs to the
    // right and below read their merge candidates here through HevcEncoderPicture.Sao.
    internal bool MergeLeft { get; set; }
    internal bool MergeUp { get; set; }
    internal readonly HevcSaoParameters[] Sao = new HevcSaoParameters[3];

    // Where the levels of the TU at (x, y) of a component's block start.
    internal static int LevelsAt(int x, int y)
    {
        int index = 0;
        for (int bit = 0; bit < 4; bit++)
            index |= (((x >> (bit + 2)) & 1) << (2 * bit)) | (((y >> (bit + 2)) & 1) << ((2 * bit) + 1));
        return index << 4;
    }
}
