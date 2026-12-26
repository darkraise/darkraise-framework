using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Rigging;

/// <summary>One picture of a model in <see cref="Moments"/> moments of a clip, from the front above and from its own left side below.</summary>
[Experimental("DRMODEL001")]
public static class MotionSheet
{
    /// <summary>The moments shown, spread evenly over the clip from its beginning, from left to right.</summary>
    public const int Moments = 8;

    /// <summary>The height of each of the two rows when none is given.</summary>
    public const int UsualRowHeight = 480;

    private static readonly double[] s_turns = [0, 90];

    /// <summary>Draws the picture, in the model's colours when it has any and in dull grey when not.</summary>
    /// <param name="model">The model, its up +Y and its front +Z.</param>
    /// <param name="clip">One of its clips.</param>
    /// <param name="rowHeight">The height of each row, from 64 to 2,000 pixels.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The picture as a <see cref="PixelFormat.Bgra8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException">The model draws nothing.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or the picture would be too large.</exception>
    public static PixelBuffer Draw(
        Model model,
        ModelAnimation clip,
        int rowHeight = UsualRowHeight,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentOutOfRangeException.ThrowIfLessThan(rowHeight, 64);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowHeight, 2000);

        float[] times = [.. Enumerable.Range(0, Moments).Select(m => clip.Duration * m / Moments)];
        ModelBounds bounds = BoundsOf(model, clip, times, cancellationToken);
        if (bounds.IsEmpty || bounds.Size == Vector3.Zero)
            throw new ArgumentException("The model draws nothing.", nameof(model));

        bool inColour = FigureColours.Has(model);
        var views = new SideViews(bounds, s_turns, rowHeight);
        using IPreparedModel shown = new SoftwareRenderer().Prepare(inColour ? model : GreyModel.Of(model), cancellationToken);
        long width = (Moments * (long)(views.Widths.Max() + SideViews.Gap)) - SideViews.Gap;
        PixelBuffer sheet = SideViews.Sheet(width, (2 * rowHeight) + SideViews.Gap);
        try
        {
            var local = new Matrix4x4[model.Nodes.Count];
            var world = new Matrix4x4[local.Length];
            for (int m = 0; m < Moments; m++)
            {
                ModelPose.Sample(model, clip, times[m], local);
                ModelPose.World(model, local, world);
                shown.Pose(world);
                for (int v = 0; v < s_turns.Length; v++)
                    views.Draw(
                        shown,
                        v,
                        inColour,
                        sheet,
                        m * (views.Widths[v] + SideViews.Gap),
                        v * (rowHeight + SideViews.Gap),
                        cancellationToken
                    );
            }

            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }

    /// <summary>What holds the model in all the moments shown.</summary>
    private static ModelBounds BoundsOf(Model model, ModelAnimation clip, float[] times, CancellationToken cancellationToken)
    {
        var skin = new MovingSkin(model, cancellationToken);
        ModelBounds bounds = ModelBounds.Empty;
        foreach (float time in times)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Vector3[] points = skin.At(clip, time).Positions;
            for (int i = 0; i < points.Length; i++)
                if (skin.IsDrawn[i])
                    bounds = bounds.Include(points[i]);
        }

        return bounds;
    }
}
