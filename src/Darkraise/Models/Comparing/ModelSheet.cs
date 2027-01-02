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
    ) => Draw(model, turns, height, inColour, out _, cancellationToken);

    /// <summary>Draws the picture and tells its scale, so that pictures of several models can be brought to one.</summary>
    /// <param name="model">The model, its up +Y and its front +Z.</param>
    /// <param name="turns">How far the viewer has walked round it for each view, in degrees; <see cref="UsualTurns"/> when null.</param>
    /// <param name="height">The height of the picture, from 64 to 4,000 pixels.</param>
    /// <param name="inColour">Whether the model is drawn in its colours, not in grey.</param>
    /// <param name="pixelsPerMetre">How many pixels a metre has at the model's middle.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The picture as a <see cref="PixelFormat.Bgra8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">The model draws nothing.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or the picture would be too large.</exception>
    public static PixelBuffer Draw(
        Model model,
        IReadOnlyList<double>? turns,
        int height,
        bool inColour,
        out double pixelsPerMetre,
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

        var views = new SideViews(bounds, turns, height);
        pixelsPerMetre = views.PixelsPerMetre;
        PixelBuffer sheet = SideViews.Sheet(views.Widths.Sum(width => (long)width + SideViews.Gap) - SideViews.Gap, height);
        try
        {
            int left = 0;
            for (int v = 0; v < turns.Count; v++)
            {
                views.Draw(shown, v, inColour, sheet, left, 0, cancellationToken);
                left += views.Widths[v] + SideViews.Gap;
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
