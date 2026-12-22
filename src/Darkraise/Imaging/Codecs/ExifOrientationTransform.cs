namespace Darkraise.Imaging.Codecs;

internal static class ExifOrientationTransform
{
    // Classic EXIF orientation (1-8) decomposed into an exact integer permutation of destination pixels.
    // Gather semantics (destination -> source), verified against the canonical EXIF Row-0/Column-0 table:
    //   dx' = FlipX ? destW-1-dx : dx;  dy' = FlipY ? destH-1-dy : dy;
    //   (sx, sy) = Transpose ? (dy', dx') : (dx', dy')
    // where destination dimensions swap for the transposed values (5-8). Values outside 1-8 fall back to
    // the identity so an out-of-range tag never rotates a valid image.
    //   2 flip-H, 3 rotate-180, 4 flip-V, 5 transpose, 6 rotate-90-CW, 7 transverse, 8 rotate-90-CCW.
    internal static (bool Transpose, bool FlipX, bool FlipY) For(int exif) =>
        exif switch
        {
            1 => (false, false, false),
            2 => (false, true, false),
            3 => (false, true, true),
            4 => (false, false, true),
            5 => (true, false, false),
            6 => (true, true, false),
            7 => (true, true, true),
            8 => (true, false, true),
            _ => (false, false, false),
        };
}
