using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>One picture of a model alone, in dull grey or its colours and as large as it fits, seen from several sides at one scale.</summary>
[Experimental("DRMODEL001")]
public static class ModelSheet
{
    /// <summary>The height of the picture when none is given.</summary>
    public const int UsualHeight = 780;

    private const int Gap = 6;
    private const int Margin = 12;
    private const long MostPixels = 100_000_000;

    /// <summary>How many times its own size the viewer stands away: far enough that near and far edges look alike.</summary>
    private const float Away = 12;

    /// <summary>The front, the own left side, the back, the own right side, and halfway between front and left.</summary>
    public static IReadOnlyList<double> UsualTurns { get; } = [0, 90, 180, 270, 45];

    /// <summary>Draws the picture.</summary>
    /// <param name="model">The model, its up +Y and its front +Z.</param>
    /// <param name="turns">How far the viewer has walked round it for each view, in degrees, as in <see cref="ReferenceView.Turn"/>; <see cref="UsualTurns"/> when null.</param>
    /// <param name="height">The height of the picture, from 64 to 4,000 pixels.</param>
    /// <param name="inColour">Whether the model is drawn in its colours, in <see cref="FigureColours.Light"/>, not in grey.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The picture as a <see cref="PixelFormat.Bgra8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">The model draws nothing.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or the picture would be too large.</exception>
    public static PixelBuffer Draw(
        Model model,
        IReadOnlyList<double>? turns = null,
        int height = UsualHeight,
        bool inColour = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 64);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, 4000);
        turns ??= UsualTurns;
        ArgumentOutOfRangeException.ThrowIfZero(turns.Count, nameof(turns));

        using IPreparedModel shown = new SoftwareRenderer().Prepare(inColour ? model : GreyModel.Of(model), cancellationToken);
        ModelBounds bounds = shown.Bounds;
        if (bounds.IsEmpty || bounds.Size == Vector3.Zero)
            throw new ArgumentException("The model draws nothing.", nameof(model));

        (Vector3 Towards, float Half)[] views =
        [
            .. turns.Select(turn =>
            {
                (double sin, double cos) = Math.SinCos(turn * Math.PI / 180);
                var right = new Vector3((float)cos, 0, (float)-sin);
                float half = bounds.Corners().Max(corner => Math.Abs(Vector3.Dot(corner - bounds.Center, right)));
                return (new Vector3((float)sin, 0, (float)cos), half);
            }),
        ];
        float tall = Math.Max(bounds.Size.Y / 2, views.Max(view => view.Half) / 8);
        float distance = Away * Math.Max(bounds.Size.Length(), tall);
        // What stands nearest looks a little larger; the margin holds it.
        float dots = (height - (2 * Margin)) / (2 * tall);
        int[] widths = [.. views.Select(view => (int)Math.Ceiling(2 * view.Half * dots) + (2 * Margin))];
        long width = widths.Sum(w => (long)w + Gap) - Gap;
        if (width * height > MostPixels)
            throw new ModelLimitExceededException(
                $"the picture would have {width} by {height} pixels, allowed are {MostPixels} in all: ask for a smaller height"
            );

        PixelBuffer sheet = PixelBuffer.Allocate((int)width, height, PixelFormat.Bgra8);
        try
        {
            for (int y = 0; y < height; y++)
                sheet.GetRow(0, y).Fill(40);
            int left = 0;
            for (int v = 0; v < views.Length; v++)
            {
                var camera = new ModelCamera
                {
                    Position = bounds.Center + (views[v].Towards * distance),
                    Target = bounds.Center,
                    VerticalFieldOfView = 2 * MathF.Atan(height / (2 * dots * distance)),
                    Near = distance / 2,
                    Far = distance * 2,
                };
                var options = new RenderOptions
                {
                    Supersampling = 2,
                    Background = new RenderColor(190, 190, 192, 255),
                    Lighting = inColour ? FigureColours.Light : RenderLighting.Default,
                };
                using PixelBuffer view = PixelBuffer.Allocate(widths[v], height, PixelFormat.Bgra8);
                new SoftwareRenderer().Render(shown, camera, view, options, cancellationToken);
                for (int y = 0; y < height; y++)
                    view.GetRow(0, y)[..(widths[v] * 4)].CopyTo(sheet.GetRow(0, y)[(left * 4)..]);
                left += widths[v] + Gap;
            }

            for (int y = 0; y < height; y++)
            {
                Span<byte> row = sheet.GetRow(0, y);
                for (int x = 0; x < (int)width; x++)
                    row[(x * 4) + 3] = 255;
            }

            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }
}
