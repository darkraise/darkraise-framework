using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>
/// Draws a model as the viewer of a reference picture saw the figure. That viewer looks level, with the eye's row and
/// the figure's middle anywhere in the picture; a <see cref="ModelCamera"/> has both in the middle of its image. So a
/// larger image is drawn around that point, and the picture is a window of it.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class ReferenceCamera
{
    /// <summary>The most pixels of a drawn image.</summary>
    private const long MostPixels = 64_000_000;

    private readonly ModelCamera _camera;

    public ReferenceCamera(ReferenceSet references, ReferenceView view, ModelBounds bounds)
    {
        double metres = references.MetresPerDot;
        double turn = view.Turn * Math.PI / 180;
        var towards = new Vector3((float)Math.Sin(turn), 0, (float)Math.Cos(turn));
        var right = new Vector3((float)Math.Cos(turn), 0, (float)-Math.Sin(turn));

        // The image's middle lies on the edge or the middle of a pixel, so that both rasters are one; the camera moves
        // aside by what is left, at most a quarter of a dot.
        double column = Math.Round(view.Centre * 2) / 2;
        double row = Math.Round(references.EyeRow * 2) / 2;
        double eye = (references.GroundRow - row) * metres;
        double distance = references.Distance * metres;
        double across = Math.Max(column, view.Width - column);
        double down = Math.Max(row, view.Height - row);

        // What sticks out of the picture is drawn too, up to the picture's own size beyond it.
        double moreAcross = across;
        double moreDown = down;
        double reach = metres;
        double cutOffTo = NotCompared.CutOffTo(references, view);
        if (!bounds.IsEmpty)
        {
            foreach (Vector3 corner in bounds.Corners())
            {
                reach = Math.Max(reach, corner.Length() * 1.01);
                double nearer = Math.Max(distance - Vector3.Dot(corner, towards), distance * 0.01);
                double dots = references.Distance / nearer;
                moreAcross = Math.Max(moreAcross, Math.Abs(Vector3.Dot(corner, right)) * dots + 1);
                // The legs of a picture that ends above them are not compared, so they are not drawn.
                double below = ((eye - corner.Y) * dots) + row;
                if (below < view.Height || below > cutOffTo)
                    moreDown = Math.Max(moreDown, Math.Abs(corner.Y - eye) * dots + 1);
            }
        }

        moreAcross = across + Math.Ceiling(Math.Min(moreAcross - across, view.Width));
        moreDown = down + Math.Ceiling(Math.Min(moreDown - down, view.Height));
        if (4 * moreAcross * moreDown <= MostPixels)
            (across, down) = (moreAcross, moreDown);
        else
            throw new ModelLimitExceededException(
                4 * across * down > MostPixels
                    ? $"{view.Name}: the picture is too large to draw the model for it ({view.Width} by {view.Height} dots around its middle, allowed are {MostPixels} in all)"
                    : $"{view.Name}: the model reaches so far beyond this large picture that it cannot be drawn to compare it (allowed are {MostPixels} dots in all): make it smaller, or give smaller pictures"
            );

        Width = (int)(2 * across);
        Height = (int)(2 * down);
        Left = (int)(across - column);
        Top = (int)(down - row);
        Vector3 target = (right * (float)((column - view.Centre) * metres)) + new Vector3(0, (float)eye, 0);
        _camera = new ModelCamera
        {
            Position = target + (towards * (float)distance),
            Target = target,
            VerticalFieldOfView = (float)(2 * Math.Atan(down / references.Distance)),
            Near = (float)Math.Max(distance - reach, distance * 0.01),
            Far = (float)(distance + reach),
        };
    }

    /// <summary>The drawn image's width.</summary>
    public int Width { get; }

    /// <summary>The drawn image's height.</summary>
    public int Height { get; }

    /// <summary>The column of the drawn image at which the picture begins.</summary>
    public int Left { get; }

    /// <summary>The row of the drawn image at which the picture begins.</summary>
    public int Top { get; }

    /// <summary>Draws the model into a new <see cref="PixelFormat.Bgra8"/> image of <see cref="Width"/> by <see cref="Height"/>, transparent where it is not.</summary>
    public PixelBuffer Draw(IPreparedModel model, RenderOptions options, CancellationToken cancellationToken)
    {
        PixelBuffer image = PixelBuffer.Allocate(Width, Height, PixelFormat.Bgra8);
        try
        {
            new SoftwareRenderer().Render(model, _camera, image, options, cancellationToken);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }
}
