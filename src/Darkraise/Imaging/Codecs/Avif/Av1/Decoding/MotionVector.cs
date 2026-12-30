namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// A motion vector in 1/8 sample.
internal readonly record struct MotionVector(short Row, short Col)
{
    internal static MotionVector Zero => default;
}
