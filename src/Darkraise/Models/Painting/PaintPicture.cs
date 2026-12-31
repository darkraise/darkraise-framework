using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>A picture that paint is taken out of: its solid pixels.</summary>
/// <param name="Pixels">Its pixels, RGBA with 8 bits a channel, row by row.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="Figure">Which of its pixels count, or null when their opacity says so.</param>
[Experimental("DRMODEL001")]
internal sealed record PaintPicture(ReadOnlyMemory<byte> Pixels, int Width, int Height, PictureMask? Figure)
{
    /// <summary>The most samples each way that are mixed for one place.</summary>
    private const int MostSamples = 8;

    /// <summary>The mean colour of a small square of the picture.</summary>
    /// <param name="column">The square's middle, counted from the picture's left edge.</param>
    /// <param name="row">The square's middle, counted from its upper edge.</param>
    /// <param name="side">The square's side in pixels; below 1 the pixels round the middle are mixed.</param>
    /// <returns>The colour, red, green and blue from 0 to 1, and how solid the picture is there, from 0 to 1.</returns>
    public (Vector3 Colour, double Solid) At(double column, double row, double side)
    {
        int samples = Math.Clamp((int)Math.Ceiling(side), 1, MostSamples);
        Vector4 sum = default;
        for (int y = 0; y < samples; y++)
        for (int x = 0; x < samples; x++)
            sum += Between(
                column + ((((x + 0.5) / samples) - 0.5) * side) - 0.5,
                row + ((((y + 0.5) / samples) - 0.5) * side) - 0.5
            );
        return sum.W > 0 ? (new Vector3(sum.X, sum.Y, sum.Z) / (sum.W * 255), sum.W / (samples * samples)) : (default, 0);
    }

    /// <summary>One pixel: its colour from 0 to 255 times how solid it is, and that, from 0 to 1.</summary>
    public Vector4 Pixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return default;
        ReadOnlySpan<byte> pixel = Pixels.Span.Slice(((y * Width) + x) * 4, 4);
        float solid = Figure is null ? pixel[3] / 255f : (Figure[x, y] ? 1 : 0);
        return new Vector4(pixel[0], pixel[1], pixel[2], 1) * solid;
    }

    /// <summary>The four pixels round a place mixed, whose middles are whole numbers here.</summary>
    private Vector4 Between(double x, double y)
    {
        if (!(x > -1 && y > -1 && x < Width && y < Height))
            return default;
        (double left, double top) = (Math.Floor(x), Math.Floor(y));
        (float across, float down) = ((float)(x - left), (float)(y - top));
        (int column, int row) = ((int)left, (int)top);
        return Vector4.Lerp(
            Vector4.Lerp(Pixel(column, row), Pixel(column + 1, row), across),
            Vector4.Lerp(Pixel(column, row + 1), Pixel(column + 1, row + 1), across),
            down
        );
    }
}

/// <summary>A picture a layer takes paint out of, asked for while the parts are read and found once they are.</summary>
/// <param name="Name">The view's name, or the picture's path as the file gives it.</param>
/// <param name="IsView">Whether it is a view; without a name all of them.</param>
/// <param name="Node">Where the file asks for it.</param>
/// <param name="Check">Refuses a picture the layer cannot use, or null.</param>
[Experimental("DRMODEL001")]
internal sealed record PictureNeed(string? Name, bool IsView, FileNode Node, Action<PaintPicture>? Check = null);
