using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Painting;

/// <summary>A thin line of a colour along typed points.</summary>
[Experimental("DRMODEL001")]
internal sealed class LineLayer : PaintLayer
{
    private const int MostPoints = 200;
    private const int Widest = 1000;

    /// <summary>The straight pieces from one point to the next, which together look like a curve.</summary>
    private const int Pieces = 8;

    private static readonly FormatKey View = new(
        "view",
        "a view's name",
        "The reference view whose side the points are typed from. The line is then on the skin that is seen from there, and on nothing behind it."
    );
    private static readonly FormatKey Points = new(
        "points",
        "with view [[x, r], …], else [[x, y, r], …]",
        "The 2 to 200 points it runs through, softly; the same point twice makes a corner. Behind a point's place may stand the line's width there, [x, r, width] or [x, y, r, width]: 0 ends it in a tip. With view x is in dots from the figure's middle, to the left of it in the picture below 0 from every side, which is the picture's column less the view's centre, and r is the row. Without view every place of the line is laid on the skin nearest to it."
    );
    private static readonly NumberKey Width = new(
        "width",
        0,
        Widest,
        1,
        "How wide it is in dots where a point does not say; its edge is soft. Thinner than a texel of the sheet it gets fainter: give the part more detail, or the figure a larger sheet."
    );
    private static readonly FlagKey Both = new("both", false, "Whether it is at the same place on the figure's other side too.");

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "line",
            "A thin line of a colour along points you type: the fold inside an ear, the edge of a frill, a seam, an inked line. It counts as typed numbers, not as copied paint. For a melt too.",
            [Colour, View, Points, Width, Both, By],
            """
            { "name": "head", "shape": "loft", "colour": "#E8C09A", "steps": 14,
              "rows": { "20": [-3, 3, -3, 3], "28": [-15, 15, -15, 15], "44": [-20, 20, -19, 20], "60": [-13, 13, -15, 13], "70": [-6, 6, -6, 7] },
              "paint": [
                { "kind": "line", "colour": "#20140E", "view": "front", "points": [[-12, 40, 0.5], [-8, 38, 1.5], [-3, 39, 0.3]], "both": true },
                { "kind": "line", "colour": "#A06048", "width": 0.8, "points": [[19, 2, 40], [20, 5, 44], [19, 3, 49, 0]], "by": 0.7 }] }
            """
        )
        {
            Advice =
            [
                "What is dark inside an open sleeve or a hood is a line, or some, typed from the view that looks into it: the outside stays as it is.",
                "An inked line of a drawing is 1 to 2 dots wide in its middle and runs out to nothing at its ends: give the points widths of their own.",
            ],
        },
        (node, part) => new LineLayer(node, part)
    );

    private readonly Vector3 _colour;
    private readonly string? _view;

    /// <summary>The places the line runs through, <see cref="Pieces"/> to a point, and its width there. As a view sees them y is 0.</summary>
    private readonly Spot[] _places;
    private readonly double[] _widths;
    private readonly bool _both;
    private readonly double _by;

    private LineLayer(FileNode node, PaintedPart part)
    {
        _colour = part.ColourOf(Colour.Need(node));
        if (View.Find(node) is FileNode view)
        {
            _view = view.String();
            part.Pictures.Add(new PictureNeed(_view, true, view));
        }

        double usual = Width.Read(node);
        FileNode[] points = Points.Need(node).Items(MostPoints, 2);
        double[][] typed = [.. points.Select(point => ReadPoint(point, _view is not null, usual))];
        double[] at = [.. Enumerable.Range(0, typed.Length).Select(i => (double)i)];
        SoftCurve[] curves = [.. Enumerable.Range(0, 4).Select(m => new SoftCurve(at, [.. typed.Select(point => point[m])]))];
        _places = new Spot[((typed.Length - 1) * Pieces) + 1];
        _widths = new double[_places.Length];
        for (int i = 0; i < _places.Length; i++)
        {
            double place = (double)i / Pieces;
            _places[i] = new Spot(curves[0].At(place), curves[1].At(place), curves[2].At(place));
            _widths[i] = curves[3].At(place);
        }

        _both = Both.Read(node);
        _by = By.Read(node);
    }

    public override (Vector3 Colour, double Share) At(in PaintPoint point) =>
        throw new InvalidOperationException("the line does not lie on a part yet");

    public override PaintLayer For(FigureFile file, in PaintedMesh mesh, ParallelOptions parallel) =>
        new Laid(this, file, mesh, parallel.CancellationToken);

    /// <summary>x, y, r and the width.</summary>
    private static double[] ReadPoint(FileNode node, bool isSeen, double usual)
    {
        const double Far = ReferenceSet.FarthestDot;
        int count = isSeen ? 2 : 3;
        FileNode[] numbers = node.Items(count + 1, count);
        double[] place = [.. numbers.Take(count).Select(number => number.Number(-Far, Far))];
        double width = numbers.Length > count ? numbers[count].Number(0, Widest) : usual;
        return isSeen ? [place[0], 0, place[1], width] : [.. place, width];
    }

    /// <summary>The line on the part it is drawn on.</summary>
    private sealed class Laid : PaintLayer
    {
        private readonly LineLayer _layer;
        private readonly OwnSkin _skin;
        private readonly SeenFrom? _seen;

        /// <summary>The line on the side it is typed for, and as it lies on the other; the same when a view sees it.</summary>
        private readonly Stretch[] _typed;
        private readonly Stretch[] _turned;

        public Laid(LineLayer layer, FigureFile file, in PaintedMesh mesh, CancellationToken cancellationToken)
        {
            _layer = layer;
            _skin = new OwnSkin(file, mesh);
            if (layer._view is not null)
            {
                ReferenceView view = file.References!.Views.First(view => view.Name == layer._view);
                _seen = new SeenFrom(view.Turn, file.References);
                _typed = _turned = StretchesOf(layer._places, layer._widths, mesh.SideOfTexel);
                return;
            }

            _typed = OnSkin(isTurned: false, mesh.SideOfTexel, cancellationToken);
            _turned = layer._both || mesh.IsMirrored ? OnSkin(isTurned: true, mesh.SideOfTexel, cancellationToken) : _typed;
        }

        public override (Vector3 Colour, double Share) At(in PaintPoint point)
        {
            double share = ShareAt(point, point.IsMirrored);
            if (_layer._both)
                share = Math.Max(share, ShareAt(point, !point.IsMirrored));
            return (_layer._colour, _layer._by * share);
        }

        /// <param name="point">The place that is painted.</param>
        /// <param name="isTurned">Whether it gets the line as it lies on the figure's other side.</param>
        private double ShareAt(in PaintPoint point, bool isTurned)
        {
            if (_seen is not SeenFrom seen)
                return Of(isTurned ? _turned : _typed, point.OnFigure, point.Side);
            (Spot place, Spot facing) = isTurned
                ? (point.OnFigure.Turned(), point.Facing.Turned())
                : (point.OnFigure, point.Facing);
            Spot way = seen.WayFrom(place);
            double open = OpenTo(facing, way);
            if (open <= 0)
                return 0;
            (double x, double row) = seen.Of(place);
            double share = open * Of(_typed, new Spot(x, 0, row), point.Side);
            return share > 0 && !_skin.Hides(point.OnFigure, isTurned ? way.Turned() : way) ? share : 0;
        }

        private static double Of(Stretch[] stretches, Spot place, double side)
        {
            double share = 0;
            foreach (Stretch stretch in stretches)
            {
                share = stretch.Over(share, place, side);
                if (share >= 1)
                    break;
            }

            return share;
        }

        private Stretch[] OnSkin(bool isTurned, double side, CancellationToken cancellationToken)
        {
            var places = new Spot[_layer._places.Length];
            for (int i = 0; i < places.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                places[i] = _skin.Nearest(isTurned ? _layer._places[i].Turned() : _layer._places[i]);
            }

            return StretchesOf(places, _layer._widths, side);
        }

        private static Stretch[] StretchesOf(Spot[] places, double[] widths, double side) =>
            [
                .. Enumerable
                    .Range(0, (places.Length - 1) / Pieces)
                    .Select(i => i * Pieces)
                    .Select(first => new Stretch(places[first..(first + Pieces + 1)], widths[first..(first + Pieces + 1)], side)),
            ];
    }

    /// <summary>The line from one typed point to the next.</summary>
    private sealed class Stretch
    {
        private readonly Spot[] _places;
        private readonly double[] _widths;

        /// <summary>The middle of a box round all it colours, and half the box's sides.</summary>
        private readonly Spot _middle;
        private readonly Spot _half;

        /// <summary>How far that box reaches over the line itself, and the line's greatest width.</summary>
        private readonly double _reach;
        private readonly double _widest;

        public Stretch(Spot[] places, double[] widths, double side)
        {
            (_places, _widths) = (places, widths);
            var least = new Spot(places.Min(place => place.X), places.Min(place => place.Y), places.Min(place => place.R));
            var most = new Spot(places.Max(place => place.X), places.Max(place => place.Y), places.Max(place => place.R));
            _widest = widths.Max();
            _reach = Math.Max(_widest, side);
            _middle = (least + most) * 0.5;
            _half = ((most - least) * 0.5) + new Spot(_reach, _reach, _reach);
        }

        /// <summary>How much of the line's colour a place has, when the stretches before gave it <paramref name="share"/>.</summary>
        public double Over(double share, Spot place, double side)
        {
            Spot off = place - _middle;
            if (Math.Abs(off.X) > _half.X || Math.Abs(off.Y) > _half.Y || Math.Abs(off.R) > _half.R)
                return share;
            if (share >= Most(off))
                return share;
            for (int i = 0; i + 1 < _places.Length; i++)
            {
                (Spot from, Spot way) = (_places[i], _places[i + 1] - _places[i]);
                double squared = Spot.Dot(way, way);
                double at = squared > 0 ? Math.Clamp(Spot.Dot(place - from, way) / squared, 0, 1) : 0;
                double width = double.Lerp(_widths[i], _widths[i + 1], at);
                if (width <= 0)
                    continue;

                share = Math.Max(share, ShareOf((place - (from + (way * at))).Length, width, Math.Max(width, side)));
                if (share >= 1)
                    break;
            }

            return share;
        }

        /// <summary>The most a place can have of this stretch: as if the line were as near as its box, and there as wide as anywhere.</summary>
        private double Most(Spot off)
        {
            var beyond = new Spot(
                Math.Max(Math.Abs(off.X) - (_half.X - _reach), 0),
                Math.Max(Math.Abs(off.Y) - (_half.Y - _reach), 0),
                Math.Max(Math.Abs(off.R) - (_half.R - _reach), 0)
            );
            // A hair less than the distance, so that rounding never makes it the greater one.
            return ShareOf(beyond.Length * (1 - 1e-9) - 1e-9, _widest, _reach);
        }

        // Full in the inner half, nothing from three quarters of the width on. What is thinner than a texel is drawn as wide
        // as one and as much fainter, or it would be seen in some texels and not in others.
        private static double ShareOf(double distance, double width, double wide) =>
            Soft(1.5 - (2 * distance / wide)) * (width / wide);
    }
}
