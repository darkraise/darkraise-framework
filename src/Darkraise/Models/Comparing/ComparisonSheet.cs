using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>
/// One picture to compare a model with its references by eye: a column per view, in the set's order, with the figure of
/// the reference above, the model in grey or in its colours below it and their difference at the bottom, all at one scale.
/// </summary>
/// <remarks>
/// In the difference, grey is covered by both, red only by the model, blue only by the reference, and a darker ground is
/// left out. What lies below the end of a picture shorter than the others is as dark as the gaps.
/// </remarks>
[Experimental("DRMODEL001")]
public static class ComparisonSheet
{
    /// <summary>The height of each of the three pictures of a view when none is given.</summary>
    public const int UsualHeight = 780;

    /// <summary>The dots between two pictures.</summary>
    internal const int Gap = 6;

    private const int Margin = 5;
    private const long MostPixels = 100_000_000;
    private static readonly (byte R, byte G, byte B) Ground = (190, 190, 192);
    private static readonly (byte R, byte G, byte B) Between = (40, 40, 42);
    private static readonly (byte R, byte G, byte B) LeftOut = (160, 160, 162);

    internal static (byte R, byte G, byte B) Shared => (120, 120, 120);

    internal static (byte R, byte G, byte B) TooWide => (220, 40, 40);

    internal static (byte R, byte G, byte B) TooNarrow => (40, 80, 230);

    /// <summary>Draws the sheet.</summary>
    /// <param name="model">The model.</param>
    /// <param name="references">The pictures.</param>
    /// <param name="comparison">What <see cref="OutlineComparison.Compare"/> found for the two.</param>
    /// <param name="height">The height of each picture of the sheet, from 16 to 4,000 pixels.</param>
    /// <param name="inColour">Whether the model is drawn in its colours, in <see cref="FigureColours.Light"/>, not in grey.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The sheet as a <see cref="PixelFormat.Rgba8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException"><paramref name="comparison"/> is of other pictures.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or the sheet would be too large.</exception>
    public static PixelBuffer Draw(
        Model model,
        ReferenceSet references,
        OutlineComparison comparison,
        int height = UsualHeight,
        bool inColour = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(references);
        ArgumentNullException.ThrowIfNull(comparison);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, 4000);
        if (comparison.ReferenceHash != references.Hash || comparison.Views.Count != references.Views.Count)
            throw new ArgumentException("The comparison is of other pictures.", nameof(comparison));

        RectI[] frames = Frames(references, comparison);
        double scale = (double)height / frames[0].Height;
        int[] widths = [.. frames.Select(frame => Math.Max(1, (int)Math.Round(frame.Width * scale)))];
        long width = widths.Sum(w => (long)w + Gap) - Gap;
        int all = (3 * (height + Gap)) - Gap;
        if (width * all > MostPixels)
            throw new ModelLimitExceededException(
                $"the sheet would have {width} by {all} pixels, allowed are {MostPixels} in all: ask for a smaller height"
            );

        using IPreparedModel shown = new SoftwareRenderer().Prepare(inColour ? model : GreyModel.Of(model), cancellationToken);
        var options = new RenderOptions { Supersampling = 2, Lighting = inColour ? FigureColours.Light : RenderLighting.Default };
        PixelBuffer sheet = PixelBuffer.Allocate((int)width, all, PixelFormat.Rgba8);
        try
        {
            Fill(sheet, Between);
            int left = 0;
            for (int v = 0; v < frames.Length; v++)
            {
                ReferenceView view = references.Views[v];
                var size = new SizeI(widths[v], height);
                using (PixelBuffer picture = view.OpenPicture())
                using (PixelBuffer reference = OnGround(view, picture, 0, 0, view.Figure))
                    Put(sheet, reference, frames[v], size, left, 0, ResampleFilter.Lanczos3, cancellationToken);

                var camera = new ReferenceCamera(references, view, shown.Bounds);
                using (PixelBuffer image = camera.Draw(shown, options, cancellationToken))
                using (PixelBuffer drawn = OnGround(view, image, camera.Left, camera.Top, null))
                    Put(sheet, drawn, frames[v], size, left, height + Gap, ResampleFilter.Lanczos3, cancellationToken);

                using PixelBuffer difference = Difference(view, comparison.Views[v].Model);
                Put(sheet, difference, frames[v], size, left, 2 * (height + Gap), ResampleFilter.Box, cancellationToken);
                left += widths[v] + Gap;
            }

            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }

    /// <summary>What each view shows: its own columns, and the same rows for all, so that heights can be compared across.</summary>
    private static RectI[] Frames(ReferenceSet references, OutlineComparison comparison)
    {
        (int Left, int Top, int Right, int Bottom)[] boxes =
        [
            .. references.Views.Zip(
                comparison.Views,
                (view, compared) =>
                {
                    (int left, int top, int right, int bottom) = view.Figure.Bounds()!.Value;
                    if (compared.Model.Bounds() is (int, int, int, int) box)
                    {
                        (left, top) = (Math.Min(left, box.Left), Math.Min(top, box.Top));
                        (right, bottom) = (Math.Max(right, box.Right), Math.Max(bottom, box.Bottom));
                    }

                    return (left, top, right, bottom);
                }
            ),
        ];
        int first = Math.Max(0, boxes.Min(box => box.Top) - Margin);
        int lowest = references.Views.Max(view => view.Height) - 1;
        int last = Math.Min(lowest, boxes.Max(box => box.Bottom) + Margin);
        return
        [
            .. boxes.Select(
                (box, i) =>
                {
                    int left = Math.Max(0, box.Left - Margin);
                    int right = Math.Min(references.Views[i].Width - 1, box.Right + Margin);
                    return new RectI(left, first, right + 1 - left, last + 1 - first);
                }
            ),
        ];
    }

    /// <summary>A copy of the view's part of <paramref name="source"/>, which begins at the given place, on the sheet's ground.</summary>
    private static PixelBuffer OnGround(ReferenceView view, PixelBuffer source, int left, int top, PictureMask? only)
    {
        PixelBuffer copy = PixelBuffer.Allocate(view.Width, view.Height, PixelFormat.Rgba8);
        bool blueFirst = source.Format == PixelFormat.Bgra8;
        for (int y = 0; y < view.Height; y++)
        {
            ReadOnlySpan<byte> from = source.GetRow(0, y + top)[(left * 4)..];
            Span<byte> to = copy.GetRow(0, y);
            for (int x = 0; x < view.Width; x++)
            {
                ReadOnlySpan<byte> pixel = from.Slice(x * 4, 4);
                // A filled place belongs to the figure although its picture may be transparent there: it shows as ground.
                int alpha = only is null || only[x, y] ? pixel[3] : 0;
                Set(
                    to[(x * 4)..],
                    (
                        Mix(Ground.R, pixel[blueFirst ? 2 : 0], alpha),
                        Mix(Ground.G, pixel[1], alpha),
                        Mix(Ground.B, pixel[blueFirst ? 0 : 2], alpha)
                    )
                );
            }
        }

        return copy;
    }

    private static PixelBuffer Difference(ReferenceView view, PictureMask model)
    {
        PixelBuffer picture = PixelBuffer.Allocate(view.Width, view.Height, PixelFormat.Rgba8);
        for (int y = 0; y < view.Height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < view.Width; x++)
            {
                (byte, byte, byte) colour = (view.Figure[x, y], model[x, y]) switch
                {
                    _ when view.LeftOut?[x, y] == true => LeftOut,
                    (true, true) => Shared,
                    (true, false) => TooNarrow,
                    (false, true) => TooWide,
                    _ => Ground,
                };
                Set(row[(x * 4)..], colour);
            }
        }

        return picture;
    }

    /// <summary>
    /// Puts what a frame shows of a picture on the sheet at the given size. A picture that ends within the frame fills only
    /// its own share of the height; the sheet stays dark below it.
    /// </summary>
    private static void Put(
        PixelBuffer sheet,
        PixelBuffer picture,
        RectI frame,
        SizeI size,
        int left,
        int top,
        ResampleFilter filter,
        CancellationToken cancellationToken
    )
    {
        if (frame.Bottom > picture.Height)
        {
            int rows = picture.Height - frame.Y;
            size = new SizeI(size.Width, Math.Max(1, (int)Math.Round((double)size.Height * rows / frame.Height)));
            frame = new RectI(frame.X, frame.Y, frame.Width, rows);
        }

        var options = new ResampleOptions { Filter = filter, SourceRegion = frame };
        using PixelBuffer sized = Resampler.Resize(picture, size, options, cancellationToken);
        for (int y = 0; y < size.Height; y++)
            sized.GetRow(0, y)[..(size.Width * 4)].CopyTo(sheet.GetRow(0, top + y)[(left * 4)..]);
    }

    private static void Fill(PixelBuffer sheet, (byte R, byte G, byte B) colour)
    {
        for (int y = 0; y < sheet.Height; y++)
        {
            Span<byte> row = sheet.GetRow(0, y);
            for (int x = 0; x < sheet.Width; x++)
                Set(row[(x * 4)..], colour);
        }
    }

    private static void Set(Span<byte> pixel, (byte R, byte G, byte B) colour)
    {
        pixel[0] = colour.R;
        pixel[1] = colour.G;
        pixel[2] = colour.B;
        pixel[3] = 255;
    }

    private static byte Mix(byte under, byte over, int alpha) => (byte)(((under * (255 - alpha)) + (over * alpha) + 127) / 255);
}
