using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Models.Comparing;

/// <summary>
/// One picture that shows many, row by row in their order, each as large as it is and with its number in its upper left corner.
/// </summary>
/// <remarks>
/// <see cref="Place"/> says from the sizes alone how many sheets there are and what lies where, so the pictures can come in any
/// order and none has to be kept.
/// </remarks>
[Experimental("DRMODEL001")]
public sealed class PictureSheet : IDisposable
{
    /// <summary>The most columns and rows a sheet has: a larger one is shown smaller by programs that look at pictures.</summary>
    public const int MostSide = 1900;

    /// <summary>What lies between two pictures, in dots.</summary>
    public const int Gap = 4;
    private static readonly (byte R, byte G, byte B) Ground = (255, 255, 255);

    private readonly List<RectI> _cells = [];
    private readonly HashSet<int> _shown = [];
    private PixelBuffer? _picture;

    private PictureSheet(int first) => First = first;

    /// <summary>The number of its first picture; those of all sheets are counted on from 1.</summary>
    public int First { get; }

    /// <summary>Where its pictures lie, in their order.</summary>
    public IReadOnlyList<RectI> Cells => _cells;

    /// <summary>How many columns it has.</summary>
    public int Width => _cells.Max(cell => cell.Right);

    /// <summary>How many rows it has.</summary>
    public int Height => _cells.Max(cell => cell.Bottom);

    /// <summary>Whether all its pictures have been shown.</summary>
    public bool IsFull => _shown.Count == _cells.Count;

    /// <summary>
    /// The sheet as it is by now, a <see cref="PixelFormat.Rgba8"/> buffer that <see cref="Dispose"/> frees; white where no
    /// picture is.
    /// </summary>
    public PixelBuffer Picture
    {
        get
        {
            if (_picture is null)
            {
                _picture = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
                PictureDigits.Fill(_picture, 0, 0, Width, Height, Ground);
            }

            return _picture;
        }
    }

    /// <summary>Places pictures on as many sheets as they need.</summary>
    /// <param name="sizes">Their sizes, in their order.</param>
    /// <returns>The sheets, which the caller disposes; none for no picture.</returns>
    /// <exception cref="ArgumentException">One is empty, or larger than <see cref="MostSide"/>.</exception>
    public static IReadOnlyList<PictureSheet> Place(IReadOnlyList<SizeI> sizes)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        var sheets = new List<PictureSheet>();
        (int left, int top, int bottom) = (0, 0, 0);
        for (int i = 0; i < sizes.Count; i++)
        {
            SizeI size = sizes[i];
            if (size.Width is < 1 or > MostSide || size.Height is < 1 or > MostSide)
                throw new ArgumentException(
                    $"The picture {i + 1} has {size.Width} by {size.Height} dots, a sheet takes from 1 to {MostSide} each way.",
                    nameof(sizes)
                );
            if (left + size.Width > MostSide)
                (left, top) = (0, bottom + Gap);
            if (sheets.Count == 0 || top + size.Height > MostSide)
            {
                sheets.Add(new PictureSheet(i + 1));
                (left, top, bottom) = (0, 0, 0);
            }

            sheets[^1]._cells.Add(new RectI(left, top, size.Width, size.Height));
            left += size.Width + Gap;
            bottom = Math.Max(bottom, top + size.Height);
        }

        return sheets;
    }

    /// <summary>Shows a picture in its place; what is clear in it is white.</summary>
    /// <param name="number">Its number, from <see cref="First"/> on.</param>
    /// <param name="picture">The picture, <see cref="PixelFormat.Rgba8"/> or <see cref="PixelFormat.Bgra8"/>, of the size that was named for it.</param>
    /// <exception cref="ArgumentException">The picture has another size or format.</exception>
    /// <exception cref="ArgumentOutOfRangeException">No picture of this number is on this sheet.</exception>
    public void Show(int number, PixelBuffer picture)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, First);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, First + _cells.Count);
        RectI cell = _cells[number - First];
        bool isBlueFirst = picture.Format == PixelFormat.Bgra8;
        if (picture.Width != cell.Width || picture.Height != cell.Height || !(isBlueFirst || picture.Format == PixelFormat.Rgba8))
            throw new ArgumentException(
                $"The picture {number} has {picture.Width} by {picture.Height} dots as {picture.Format}, its place on the sheet {cell.Width} by {cell.Height} for Rgba8 or Bgra8.",
                nameof(picture)
            );
        for (int y = 0; y < cell.Height; y++)
        {
            ReadOnlySpan<byte> from = picture.GetRow(0, y);
            Span<byte> to = Picture.GetRow(0, cell.Y + y).Slice(cell.X * 4, cell.Width * 4);
            for (int at = 0; at < to.Length; at += 4)
            {
                int alpha = from[at + 3];
                PictureDigits.Set(
                    to[at..],
                    (
                        Shown(from[at + (isBlueFirst ? 2 : 0)], alpha),
                        Shown(from[at + 1], alpha),
                        Shown(from[at + (isBlueFirst ? 0 : 2)], alpha)
                    )
                );
            }
        }

        // Three dots for one of a digit can be read when a large sheet is looked at; on a small picture they would hide it.
        int scale = Math.Min(cell.Width, cell.Height) switch
        {
            >= 160 => 3,
            >= 64 => 2,
            _ => 1,
        };
        int margin = scale * 2;
        int width = Math.Min(PictureDigits.LengthOf(number, scale) + (2 * margin), cell.Width);
        int height = Math.Min((PictureDigits.Height * scale) + (2 * margin), cell.Height);
        PictureDigits.Fill(Picture, cell.X, cell.Y, width, height, Ground);
        PictureDigits.Write(Picture, number, cell.X + margin, cell.Y + margin, scale);
        _shown.Add(number);
    }

    /// <summary>Frees the picture.</summary>
    public void Dispose()
    {
        _picture?.Dispose();
        _picture = null;
    }

    private static byte Shown(int part, int alpha) => (byte)(((part * alpha) + (255 * (255 - alpha)) + 127) / 255);
}
