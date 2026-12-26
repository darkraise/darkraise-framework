using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Comparing;

/// <summary>Where a view says nothing about its figure: what it leaves out, in its picture and beyond, and the legs its picture cuts off.</summary>
[Experimental("DRMODEL001")]
internal sealed class NotCompared
{
    private readonly ReferenceView _view;
    private readonly double _cutOffTo;
    private readonly int _left;
    private readonly int _top;
    private readonly PictureMask? _beyond;

    /// <param name="references">The set, for its ground row and its viewer.</param>
    /// <param name="view">The view.</param>
    /// <param name="left">The first column that will be asked for.</param>
    /// <param name="top">The first row that will be asked for.</param>
    /// <param name="width">The number of columns.</param>
    /// <param name="height">The number of rows.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public NotCompared(
        ReferenceSet references,
        ReferenceView view,
        int left,
        int top,
        int width,
        int height,
        CancellationToken cancellationToken
    )
    {
        _view = view;
        _cutOffTo = CutOffTo(references, view);
        (_left, _top) = (left, top);
        bool isBeyond = view.LeaveOut.Any(polygon =>
            polygon.ToArray().Any(p => p.X < 0 || p.Y < 0 || p.X > view.Width || p.Y > view.Height)
        );
        if (!isBeyond)
            return;
        _beyond = new PictureMask(width, height);
        var start = new Vector2(-left, -top);
        _beyond.Paint(
            [.. view.LeaveOut.Select(polygon => (ReadOnlyMemory<Vector2>)polygon.ToArray().Select(p => p + start).ToArray())],
            1,
            cancellationToken
        );
    }

    /// <summary>Whether a pixel of the picture, or one beyond it, is not compared.</summary>
    public bool this[int x, int y]
    {
        get
        {
            if ((uint)x < (uint)_view.Width && (uint)y < (uint)_view.Height)
                return _view.LeftOut is not null && _view.LeftOut[x, y];
            return (y >= _view.Height && y < _cutOffTo) || (_beyond is not null && _beyond[x - _left, y - _top]);
        }
    }

    /// <summary>
    /// The row from which on a model counts below a picture. One that ends above the ground its figure stands on cuts the
    /// legs off, and says nothing of what the model has there: down to the ground, and what stands in front of the
    /// figure's middle a little lower. On no other side is a figure taken to be cut off: it may just touch the edge.
    /// </summary>
    public static double CutOffTo(ReferenceSet references, ReferenceView view)
    {
        if (
            references.GroundRow <= view.Height
            || view.Figure.Bounds() is not (_, int top, _, int bottom)
            || bottom < view.Height - 1
        )
            return view.Height;
        double deep = Math.Min((references.GroundRow - top) / 4, references.Distance / 2);
        double lower = Math.Abs(references.GroundRow - references.EyeRow) * deep / (references.Distance - deep);
        return references.GroundRow + Math.Min(lower, references.GroundRow - view.Height);
    }
}
