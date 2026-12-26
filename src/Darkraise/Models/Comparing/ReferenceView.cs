using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Comparing;

/// <summary>One reference picture of a figure, seen from one side, with the figure cut out of it.</summary>
[Experimental("DRMODEL001")]
public sealed class ReferenceView
{
    private readonly byte[] _pixels;

    internal ReferenceView(byte[] pixels, PictureMask figure, PictureMask? leftOut)
    {
        _pixels = pixels;
        Figure = figure;
        LeftOut = leftOut;
    }

    /// <summary>The view's name, such as <c>front</c>.</summary>
    public required string Name { get; init; }

    /// <summary>The picture's path as the file gives it.</summary>
    public required string Picture { get; init; }

    /// <summary>The column of the figure's middle, counted from the picture's left edge: 0 is that edge and 1 lies after the first pixel.</summary>
    public required double Centre { get; init; }

    /// <summary>
    /// How far the viewer has walked round the figure from its front towards its own left side, in degrees: 0 front, 90
    /// its left side, 180 back, 270 its right side.
    /// </summary>
    public required double Turn { get; init; }

    /// <summary>Areas that belong to the figure although the cut-out missed them, as polygons of column and row.</summary>
    public IReadOnlyList<ReadOnlyMemory<Vector2>> Fill { get; init; } = [];

    /// <summary>Areas that do not belong to the figure although the cut-out took them, as polygons of column and row.</summary>
    public IReadOnlyList<ReadOnlyMemory<Vector2>> Cut { get; init; } = [];

    /// <summary>Areas a comparison skips, as polygons of column and row; they may reach beyond the picture.</summary>
    public IReadOnlyList<ReadOnlyMemory<Vector2>> LeaveOut { get; init; } = [];

    /// <summary>The picture's width.</summary>
    public int Width => Figure.Width;

    /// <summary>The picture's height.</summary>
    public int Height => Figure.Height;

    /// <summary>The figure: what the cut-out found, with <see cref="Fill"/> added and <see cref="Cut"/> taken away.</summary>
    public PictureMask Figure { get; }

    /// <summary>The pixels of <see cref="LeaveOut"/>, or null when there are none.</summary>
    public PictureMask? LeftOut { get; }

    /// <summary>The picture's pixels, RGBA with 8 bits a channel, row by row.</summary>
    internal ReadOnlySpan<byte> Pixels => _pixels;

    /// <summary>The same pixels, to keep.</summary>
    internal ReadOnlyMemory<byte> KeptPixels => _pixels;

    /// <summary>The picture itself as a <see cref="PixelFormat.Rgba8"/> buffer over the view's own pixels; not to be written to.</summary>
    /// <returns>The buffer, which the caller disposes.</returns>
    public PixelBuffer OpenPicture() => PixelBuffer.Wrap(_pixels, Width, Height, PixelFormat.Rgba8, Width * 4);

    /// <summary>
    /// The figure cut out: the picture as a new <see cref="PixelFormat.Rgba8"/> buffer that is transparent beside
    /// <see cref="Figure"/> and solid on it. Written to a file it is a picture whose cut-out is this figure.
    /// </summary>
    /// <returns>The buffer, which the caller disposes.</returns>
    public PixelBuffer DrawCutout()
    {
        PixelBuffer cutout = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        for (int y = 0; y < Height; y++)
        {
            Span<byte> row = cutout.GetRow(0, y)[..(Width * 4)];
            Pixels.Slice(y * Width * 4, Width * 4).CopyTo(row);
            ReadOnlySpan<byte> figure = Figure.GetRow(y);
            for (int x = 0; x < figure.Length; x++)
            {
                if (figure[x] != 0)
                    row[(x * 4) + 3] = 255;
                else
                    row.Slice(x * 4, 4).Clear();
            }
        }

        return cutout;
    }

    /// <summary>The turn a view of this name has when none is given: <c>front</c>, <c>left</c>, <c>back</c> and <c>right</c> have one.</summary>
    /// <param name="name">The view's name.</param>
    /// <returns>The turn, or null for any other name.</returns>
    public static double? UsualTurn(string name) =>
        name switch
        {
            "front" => 0,
            "left" => 90,
            "back" => 180,
            "right" => 270,
            _ => null,
        };
}
