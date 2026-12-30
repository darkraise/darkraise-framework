namespace Darkraise.Video.Encoders;

/// <summary>The brightness of a picture with its edge samples repeated around it, so that vectors may lead a little beyond it.</summary>
internal sealed class PaddedPlane
{
    /// <summary>How many samples there are on each side.</summary>
    internal const int Margin = 96;

    internal PaddedPlane(int width, int height)
    {
        (Width, Height, Stride) = (width, height, width + 2 * Margin + 15 & ~15);
        // Kernels read whole vectors, also of the last samples.
        Samples = new ushort[Stride * (height + 2 * Margin) + 64];
    }

    internal int Width { get; }

    internal int Height { get; }

    internal int Stride { get; }

    internal ushort[] Samples { get; }

    /// <summary>Tells where a sample is; its place may lie in the margin.</summary>
    internal int PlaceOf(int x, int y) => (y + Margin) * Stride + x + Margin;

    /// <summary>Takes the samples of a picture.</summary>
    internal void CopyFrom(ReadOnlySpan<ushort> samples, int stride)
    {
        for (int row = 0; row < Height; row++)
            samples.Slice(row * stride, Width).CopyTo(Samples.AsSpan(PlaceOf(0, row)));
        Pad();
    }

    /// <summary>Repeats the samples at the edges.</summary>
    internal void Pad()
    {
        for (int row = 0; row < Height; row++)
        {
            int at = PlaceOf(0, row);
            Samples.AsSpan(at - Margin, Margin).Fill(Samples[at]);
            Samples.AsSpan(at + Width, Stride - Width - Margin).Fill(Samples[at + Width - 1]);
        }

        Span<ushort> first = Samples.AsSpan(Margin * Stride, Stride),
            last = Samples.AsSpan((Margin + Height - 1) * Stride, Stride);
        for (int row = 0; row < Margin; row++)
        {
            first.CopyTo(Samples.AsSpan(row * Stride));
            last.CopyTo(Samples.AsSpan((Margin + Height + row) * Stride));
        }
    }
}
