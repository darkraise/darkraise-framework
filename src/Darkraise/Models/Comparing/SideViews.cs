using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>A model seen from several sides at one scale, each view as wide as it needs, to be put beside each other on a sheet.</summary>
[Experimental("DRMODEL001")]
internal sealed class SideViews
{
    /// <summary>The dark pixels between two views.</summary>
    public const int Gap = 6;

    private const int Margin = 12;
    private const long MostPixels = 100_000_000;

    /// <summary>How many times its own size the viewer stands away: far enough that near and far edges look alike.</summary>
    private const float Away = 12;

    private readonly ModelBounds _bounds;
    private readonly (Vector3 Towards, float Half)[] _views;
    private readonly float _dots;
    private readonly float _distance;
    private readonly int _height;

    /// <summary>Plans the views.</summary>
    /// <param name="bounds">What has to be seen whole; it has a size.</param>
    /// <param name="turns">How far the viewer has walked round it for each view, in degrees.</param>
    /// <param name="height">The height of every view, in pixels.</param>
    public SideViews(ModelBounds bounds, IReadOnlyList<double> turns, int height)
    {
        _bounds = bounds;
        _height = height;
        _views =
        [
            .. turns.Select(turn =>
            {
                (double sin, double cos) = Math.SinCos(turn * Math.PI / 180);
                var right = new Vector3((float)cos, 0, (float)-sin);
                float half = bounds.Corners().Max(corner => Math.Abs(Vector3.Dot(corner - bounds.Center, right)));
                return (new Vector3((float)sin, 0, (float)cos), half);
            }),
        ];
        float tall = Math.Max(bounds.Size.Y / 2, _views.Max(view => view.Half) / 8);
        _distance = Away * Math.Max(bounds.Size.Length(), tall);
        // What stands nearest looks a little larger; the margin holds it.
        _dots = (height - (2 * Margin)) / (2 * tall);
        Tall = 2 * tall;
        Widths = [.. _views.Select(view => (int)Math.Ceiling(2 * view.Half * _dots) + (2 * Margin))];
    }

    /// <summary>The width of every view, in pixels.</summary>
    public IReadOnlyList<int> Widths { get; }

    /// <summary>How much of the model's height every view has room for, in metres: all of it, more when it is very wide.</summary>
    public float Tall { get; }

    /// <summary>How many pixels a metre has at the model's middle.</summary>
    public double PixelsPerMetre => _dots;

    /// <summary>The camera of one view, for a picture of its width and the height of all.</summary>
    /// <param name="view">The number of the view.</param>
    public ModelCamera Camera(int view) =>
        new()
        {
            Position = _bounds.Center + (_views[view].Towards * _distance),
            Target = _bounds.Center,
            VerticalFieldOfView = 2 * MathF.Atan(_height / (2 * _dots * _distance)),
            Near = _distance / 2,
            Far = _distance * 2,
        };

    /// <summary>A dark sheet to put views on.</summary>
    /// <exception cref="ModelLimitExceededException">It would be too large.</exception>
    public static PixelBuffer Sheet(long width, int height)
    {
        if (width * height > MostPixels)
            throw new ModelLimitExceededException(
                $"the picture would have {width} by {height} pixels, allowed are {MostPixels} in all: ask for a smaller height"
            );
        PixelBuffer sheet = PixelBuffer.Allocate((int)width, height, PixelFormat.Bgra8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = sheet.GetRow(0, y);
            row.Fill(40);
            for (int x = 0; x < (int)width; x++)
                row[(x * 4) + 3] = 255;
        }

        return sheet;
    }

    /// <summary>Draws one view onto a sheet.</summary>
    /// <param name="shown">The model, in the pose it is to be seen in.</param>
    /// <param name="view">The number of the view.</param>
    /// <param name="inColour">Whether it is lit for its colours, not for its shape.</param>
    /// <param name="sheet">The sheet.</param>
    /// <param name="left">The view's left edge on it.</param>
    /// <param name="top">The view's upper edge on it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public void Draw(
        IPreparedModel shown,
        int view,
        bool inColour,
        PixelBuffer sheet,
        int left,
        int top,
        CancellationToken cancellationToken
    )
    {
        var options = new RenderOptions
        {
            Supersampling = 2,
            Background = new RenderColor(190, 190, 192, 255),
            Lighting = inColour ? FigureColours.Light : RenderLighting.Default,
        };
        int width = Widths[view];
        using PixelBuffer drawn = PixelBuffer.Allocate(width, _height, PixelFormat.Bgra8);
        new SoftwareRenderer().Render(shown, Camera(view), drawn, options, cancellationToken);
        for (int y = 0; y < _height; y++)
        {
            Span<byte> row = drawn.GetRow(0, y)[..(width * 4)];
            for (int x = 0; x < width; x++)
                row[(x * 4) + 3] = 255;
            row.CopyTo(sheet.GetRow(0, top + y)[(left * 4)..]);
        }
    }
}
