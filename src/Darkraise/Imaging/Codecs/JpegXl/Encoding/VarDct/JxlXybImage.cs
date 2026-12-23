namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The X, Y and B planes of a lossy frame, padded to whole blocks by repeating the last sample of each row and column.
// Stride is the padded width; there is no other padding.
internal sealed class JxlXybImage(int width, int height)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public int Stride { get; } = checked((width + 7) & ~7);

    public int PaddedHeight { get; } = checked((height + 7) & ~7);

    public float[][] Planes { get; } = NewPlanes(checked(((width + 7) & ~7) * ((height + 7) & ~7)));

    private static float[][] NewPlanes(int samples) => [new float[samples], new float[samples], new float[samples]];
}
