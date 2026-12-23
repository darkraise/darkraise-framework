// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/context_predict.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// The samples around (x, y) as the predictors and properties see them, each edge replaced as the decoder replaces it.
internal readonly struct JxlNeighbours
{
    public const int GradientProperty = 9;
    public const int WeightedProperty = 15;
    public const int Properties = 16;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public JxlNeighbours(ReadOnlySpan<int> samples, int width, int x, int y)
    {
        int at = (y * width) + x;
        int above = at - width;
        Left =
            x != 0 ? samples[at - 1]
            : y != 0 ? samples[above]
            : 0;
        Top = y != 0 ? samples[above] : Left;
        TopLeft = x != 0 && y != 0 ? samples[above - 1] : Left;
        TopRight = x + 1 < width && y != 0 ? samples[above + 1] : Top;
        LeftLeft = x > 1 ? samples[at - 2] : Left;
        TopTop = y > 1 ? samples[above - width] : Top;
    }

    public int Left { get; }

    public int Top { get; }

    public int TopLeft { get; }

    public int TopRight { get; }

    public int LeftLeft { get; }

    public int TopTop { get; }

    // Property 9, the gradient before it is clamped.
    public int PlainGradient => unchecked(Left + Top - TopLeft);

    public int Gradient => JxlModularDecoder.ClampedGradient(Top, Left, TopLeft);

    // libjxl's PackSigned.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Pack(int value) => (uint)((value << 1) ^ (value >> 31));

    // The weighted predictor's guess at (x, y); the largest error around it, property 15, goes to error[0].
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Weighted(JxlWeightedState state, int width, int x, int y, int[] error) =>
        unchecked((int)state.Predict(x, y, width, Top, Left, TopRight, TopLeft, TopTop, error, 0));
}
