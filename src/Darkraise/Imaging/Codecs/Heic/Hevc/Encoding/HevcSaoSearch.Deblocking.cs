// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/filter.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

internal sealed partial class HevcSaoSearch
{
    private const int IntraBs = 2;

    // Edges are filtered in pieces of four samples, and lie on a grid of eight in the plane's own samples.
    private const int Piece = 4;
    private const int Grid = 8;

    // Copies the plane's block of the CTU and filters every edge whose samples on both sides are there: its vertical edges,
    // the left one included, then its horizontal ones, the top one included, without the last piece of each. That piece may
    // still change with the next CTU's left edge and is filtered with that CTU, unless the picture ends here.
    private void Deblock(HevcSaoSearchPlane plane)
    {
        int stride = plane.Stride;
        ushort[] samples = plane.Deblocked;
        ushort[] unfiltered = plane.Unfiltered;
        for (int row = 0; row < plane.Height; row++)
        {
            int at = plane.Start + (row * stride);
            unfiltered.AsSpan(at, plane.Width).CopyTo(samples.AsSpan(at));
        }

        int right = plane.X + plane.Width;
        int bottom = plane.Y + plane.Height;
        for (int y = plane.Y; y < bottom; y += Piece)
        {
            for (int x = Math.Max(plane.X, Grid); x < right; x += Grid)
            {
                if (IsTransformEdge(x << plane.Shift, x << plane.Shift, y << plane.Shift))
                    Filter(plane, (y * stride) + x, across: 1, along: stride);
            }
        }

        int from = plane.X == 0 ? 0 : plane.X - Piece;
        int to = right == stride ? right : right - Piece;
        for (int y = Math.Max(plane.Y, Grid); y < bottom; y += Grid)
        {
            for (int x = from; x < to; x += Piece)
            {
                if (IsTransformEdge(y << plane.Shift, x << plane.Shift, y << plane.Shift))
                    Filter(plane, (y * stride) + x, across: stride, along: 1);
            }
        }
    }

    // Whether a transform unit starts at position, the x or y of the luma sample (x, y). Every coding unit's edge is one.
    private bool IsTransformEdge(int position, int x, int y) =>
        (position & ((HevcCtu.Size >> _picture.CellAt(x, y).TransformDepth) - 1)) == 0;

    private void Filter(HevcSaoSearchPlane plane, int q0, int across, int along)
    {
        int bitDepth = _picture.Settings.BitDepth;
        if (plane.Shift == 0)
            HevcDeblocking.FilterLuma(plane.Deblocked, q0, across, along, _beta, _tcLuma, noP: false, noQ: false, bitDepth);
        else
            HevcDeblocking.FilterChroma(plane.Deblocked, q0, across, along, Piece, _tcChroma, noP: false, noQ: false, bitDepth);
    }
}
