using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Painting;

/// <summary>An area of a picture, laid on as seen from its side.</summary>
[Experimental("DRMODEL001")]
internal sealed class PictureLayer : PaintLayer
{
    /// <summary>A skin that faces the viewer less than this gets nothing, and one that does more than the second all of it.</summary>
    private const double Edgewise = 0.05;
    private const double Open = 0.3;

    /// <summary>How far before the skin it is looked whether something of the part hides it, in dots.</summary>
    private const double OffTheSkin = 1;

    private static readonly FormatKey View = new(
        "view",
        "a view's name",
        "The reference view it is taken out of. The figure's cut-out counts: what lies beside it is not taken."
    );
    private static readonly FormatKey Picture = new(
        "picture",
        "the path of a picture",
        "Another picture instead of a view, such as a close-up of the face or a badge. Its clear pixels are not taken."
    );
    private static readonly FormatKey Crop = new(
        "crop",
        "[left, top, right, bottom]",
        "Only with picture: the area of it, in its own pixels, that is laid on; all of it when missing. Take it as wide for its height as the area between from and to, or it is stretched."
    );
    private static readonly NumberKey Turn = new(
        "turn",
        -360,
        360,
        0,
        "Only with picture: the side it is laid on from, as the turn of a view: 0 is the front, 90 the figure's own left side."
    );
    private static readonly FormatKey From = new(
        "from",
        "[x, r]",
        "The left top corner of the area it covers, as seen from that side: x in dots from the figure's middle, to the left of it below 0, and r the row, as the zoom of look has them below and beside it."
    );
    private static readonly FormatKey To = new("to", "[x, r]", "The right bottom corner, the same way.");
    private static readonly NumberKey Edge = new(
        "edge",
        0,
        1000,
        3,
        "How many dots inside the area's rim it takes to be there in full."
    );
    private static readonly FlagKey OnlyMarks = new(
        "onlyMarks",
        false,
        "Whether only what differs from the ground round it is taken, such as eyes, brows and a mouth from a face, or a print from cloth; the paint below stays wherever the picture shows bare ground. The ground is the main colour along the area's rim, light or dark; where the picture is clear all along the rim there is none, and everything it shows is a mark."
    );
    private static readonly FlagKey Mirror = new(
        "mirror",
        false,
        "Whether it is laid on the figure's other side too, turned round. A part a mirror made gets nothing of the other side without it."
    );

    public static readonly LayerKind Kind = new(
        new FormatPage(
            "picture",
            "An area of a reference view or of another picture, laid on the part as seen from that side: eyes, brows, a mouth, a badge. What faces away or lies behind the part itself stays as it is; but what hides the part in the picture, such as hair before a face, is laid on too, so choose the area round it. It counts as copied paint, of which --strict allows little: take small areas, and paint the rest with other layers.",
            [View, Picture, Crop, Turn, From, To, Edge, OnlyMarks, Mirror, By],
            """
            { "name": "head", "shape": "loft", "colour": "#E8C09A", "steps": 14,
              "rows": { "20": [-3, 3, -3, 3], "28": [-15, 15, -15, 15], "44": [-20, 20, -19, 20], "60": [-13, 13, -15, 13], "70": [-6, 6, -6, 7] },
              "paint": [
                { "kind": "picture", "view": "front", "from": [3, 40], "to": [15, 50], "edge": 2, "onlyMarks": true, "mirror": true },
                { "kind": "picture", "picture": "close-up.png", "crop": [80, 150, 120, 170], "turn": 0, "from": [-6, 55], "to": [6, 61], "by": 0.9 }] }
            """
        ),
        (node, part) => new PictureLayer(node, part)
    );

    private readonly string? _view;
    private readonly string? _picture;
    private readonly (double Left, double Top, double Right, double Bottom)? _crop;
    private readonly double _turn;
    private readonly (double Left, double Top, double Right, double Bottom) _area;
    private readonly double _edge;
    private readonly bool _onlyMarks;
    private readonly bool _mirror;
    private readonly double _by;

    private PictureLayer(FileNode node, PaintedPart part)
    {
        FileNode? view = View.Find(node);
        FileNode? picture = Picture.Find(node);
        if (view is null && picture is null)
            throw node.Refuse("'view' or 'picture' is missing");
        if (view is not null)
        {
            if (picture is not null)
                throw picture.Value.Refuse("there is a 'view' already; give one of the two");
            foreach (FormatKey key in (FormatKey[])[Crop, Turn])
                if (key.Find(node) is FileNode only)
                    throw only.Refuse("this is only for a 'picture'; a view has it already");
            _view = view.Value.String();
            part.Pictures.Add(new PictureNeed(_view, true, view.Value));
        }
        else
        {
            _picture = picture!.Value.String();
            FileNode? crop = Crop.Find(node);
            _crop = crop is null ? null : ReadCrop(crop.Value);
            part.Pictures.Add(new PictureNeed(_picture, false, picture.Value, found => CheckCrop(crop, found)));
        }

        _turn = Turn.Read(node);
        _area = PaintSpec.ReadArea(node);
        _edge = Edge.Read(node);
        _onlyMarks = OnlyMarks.Read(node);
        _mirror = Mirror.Read(node);
        _by = By.Read(node);
    }

    public override bool IsCopied => true;

    public override (Vector3 Colour, double Share) At(in PaintPoint point) =>
        throw new InvalidOperationException("the picture is not opened yet");

    public override PaintLayer For(FigureFile file, in PaintedMesh mesh, ParallelOptions parallel) =>
        new Laid(this, file, mesh, parallel.CancellationToken);

    private static (double Left, double Top, double Right, double Bottom) ReadCrop(FileNode node)
    {
        FileNode[] sides = node.Items(4, 4);
        double[] at = [.. sides.Select(side => side.Number(0, ReferenceSet.FarthestDot))];
        return at[0] < at[2] && at[1] < at[3]
            ? (at[0], at[1], at[2], at[3])
            : throw node.Refuse("the left has to lie before the right, and the top above the bottom");
    }

    private void CheckCrop(FileNode? node, PaintPicture picture)
    {
        if (_crop is { } crop && (crop.Right > picture.Width || crop.Bottom > picture.Height))
            throw node!.Value.Refuse($"this reaches beyond the picture, which is {picture.Width} by {picture.Height} pixels");
    }

    /// <summary>The layer with its picture, on the skin it is laid on.</summary>
    private sealed class Laid : PaintLayer
    {
        private readonly PictureLayer _layer;
        private readonly PaintPicture _picture;
        private readonly SeenFrom _seen;

        /// <summary>The picture's column and row at the middle and row 0 of what is seen, and the pixels of a dot.</summary>
        private readonly (double Column, double Row) _start;
        private readonly (double Across, double Down) _scale;

        /// <summary>The ground marks are told from; null when all of the picture is laid on, or when it has no ground.</summary>
        private readonly GroundColours? _ground;
        private readonly MeshSurfaceIndex _skin;
        private readonly double _metresPerDot;
        private readonly double _groundRow;

        public Laid(PictureLayer layer, FigureFile file, in PaintedMesh mesh, CancellationToken cancellationToken)
        {
            _layer = layer;
            (_metresPerDot, _groundRow) = (file.MetresPerDot, file.GroundRow);
            (double Left, double Top, double Right, double Bottom) area = layer._area;
            if (layer._view is not null)
            {
                ReferenceView view = file.References!.Views.First(view => view.Name == layer._view);
                _picture = FigureFile.PictureOf(view);
                _seen = new SeenFrom(view.Turn, file.References);
                (_start, _scale) = ((view.Centre, 0), (1, 1));
            }
            else
            {
                _picture = file.Pictures[layer._picture!];
                _seen = new SeenFrom(layer._turn, file.References);
                (double left, double top, double right, double bottom) = layer._crop ?? (0, 0, _picture.Width, _picture.Height);
                _scale = ((right - left) / (area.Right - area.Left), (bottom - top) / (area.Bottom - area.Top));
                _start = (left - (area.Left * _scale.Across), top - (area.Top * _scale.Down));
            }

            if (layer._onlyMarks)
            {
                (double left, double top) = PixelOf(area.Left, area.Top);
                (double right, double bottom) = PixelOf(area.Right, area.Bottom);
                var ground = new GroundColours(_picture, (left, top, right, bottom), cancellationToken);
                _ground = ground.IsNone ? null : ground;
            }

            _skin = mesh.Surface.Value;
        }

        public override bool IsCopied => true;

        public override (Vector3 Colour, double Share) At(in PaintPoint point)
        {
            (Vector3 colour, double share) = At(point, isTurned: false);
            if (!_layer._mirror)
                return (colour, share);
            (Vector3 other, double otherShare) = At(point, isTurned: true);
            return otherShare > share ? (other, otherShare) : (colour, share);
        }

        private static Spot Turned(Spot spot) => spot with { X = -spot.X };

        private (double Column, double Row) PixelOf(double x, double row) =>
            (_start.Column + (x * _scale.Across), _start.Row + (row * _scale.Down));

        /// <param name="point">The place that is painted.</param>
        /// <param name="isTurned">
        /// Whether it gets what the picture shows on the other side: then the picture is asked for the place, and the way
        /// the skin faces, turned round.
        /// </param>
        private (Vector3 Colour, double Share) At(in PaintPoint point, bool isTurned)
        {
            (Spot place, Spot facing) = isTurned
                ? (Turned(point.OnFigure), Turned(point.Facing))
                : (point.OnFigure, point.Facing);
            Spot way = _seen.WayFrom(place);
            double open = Soft((Spot.Dot(facing, way) - Edgewise) / (Open - Edgewise));
            if (open <= 0)
                return default;
            (double x, double row) = _seen.Of(place);
            (double left, double top, double right, double bottom) = _layer._area;
            double inside = Math.Min(Math.Min(x - left, right - x), Math.Min(row - top, bottom - row));
            if (inside < 0)
                return default;
            double share = _layer._by * open * (_layer._edge > 0 ? Soft(inside / _layer._edge) : 1);
            (double column, double line) = PixelOf(x, row);
            (Vector3 colour, double solid) = _picture.At(
                column,
                line,
                point.Side * Math.Min(Math.Abs(_scale.Across), Math.Abs(_scale.Down))
            );
            if (_ground is not null)
            {
                (colour, double marked) = MarkOn(_ground.At(column, line), colour);
                share *= marked;
            }

            share *= solid;
            return share > 0 && IsSeen(point.OnFigure, isTurned ? Turned(way) : way) ? (colour, share) : default;
        }

        /// <summary>
        /// The thinnest paint that makes the ground look like the colour seen, twice as thick: a dark line is black paint, a
        /// faint shadow a little of it, so both lie on another ground as they lay on this one.
        /// </summary>
        private static (Vector3 Colour, double Share) MarkOn(Vector3 ground, Vector3 seen)
        {
            // Below the first a difference is the grain of the picture, above both together a mark.
            const float Grain = 4 / 255f;
            const float Sure = 8 / 255f;
            Vector3 off = seen - ground;
            (float least, float most) = (0, 0);
            for (int c = 0; c < 3; c++)
            {
                float room = Math.Max(off[c] > 0 ? 1 - ground[c] : ground[c], 0.1f);
                least = Math.Max(least, Math.Abs(off[c]) / room);
                most = Math.Max(most, Math.Abs(off[c]));
            }

            float share = Math.Min(1, 2 * least);
            return share <= 0
                ? default
                : (Vector3.Clamp(ground + (off / share), default, Vector3.One), share * Soft((most - Grain) / Sure));
        }

        /// <summary>Whether nothing of the part stands between a place of it and the viewer.</summary>
        private bool IsSeen(Spot place, Spot way)
        {
            Spot from = place + (way * OffTheSkin);
            return _skin.Raycast(
                new Vector3((float)from.X, (float)(_groundRow - from.R), (float)-from.Y) * (float)_metresPerDot,
                new Vector3((float)way.X, (float)-way.R, (float)-way.Y)
            )
                is null;
        }
    }
}
