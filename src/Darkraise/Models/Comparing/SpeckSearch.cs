using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>Looks for the small places of one part among others in the drawn sides of a model, one side after the other.</summary>
[Experimental("DRMODEL001")]
internal sealed class SpeckSearch
{
    /// <summary>How many times the place itself its part covers just there when it is drawn alone.</summary>
    private const int LeastCovered = 2;

    /// <summary>The share of a place's edge where its part goes on right under the skin round it: there it comes through.</summary>
    private const double LeastTouching = 0.25;

    /// <summary>How far under that skin it may lie just beyond the edge, in pixels: a steep one sinks as much within one.</summary>
    private const double Touching = 2;

    /// <summary>After how many pixels a stop is asked for again: some hundredths of a second.</summary>
    private const int MostBetweenStops = 1 << 20;

    private readonly Model _model;
    private readonly IReadOnlyList<int> _nodes;
    private readonly SideViews _views;
    private readonly Matrix4x4[] _world;
    private readonly int _height;
    private readonly int _least;
    private readonly int _most;

    // One number for every pixel of a side, used again for the next.
    private readonly int[] _partAt;
    private readonly int[] _visited;
    private readonly int[] _drawn;
    private readonly float[] _depth;
    private readonly float[] _skin;

    /// <summary>Which parts touch a patch of the side: only their skin is looked at.</summary>
    private readonly bool[] _isAround;

    private readonly List<Patch> _patches = [];
    private readonly List<int> _pixels = [];
    private readonly List<int> _around = [];
    private readonly Stack<int> _pending = [];
    private int _width;

    /// <summary>The pixels looked at since a stop was last asked for: a triangle may be as large as the side.</summary>
    private int _looked;

    /// <param name="model">The model.</param>
    /// <param name="nodes">The node of every part, which has the number of its place here, counted from 1.</param>
    /// <param name="views">The sides.</param>
    /// <param name="height">The height they are drawn at.</param>
    public SpeckSearch(Model model, IReadOnlyList<int> nodes, SideViews views, int height)
    {
        _model = model;
        _nodes = nodes;
        _views = views;
        _world = EditTools.RestWorld(model);
        _height = height;
        double tall = views.Tall * views.PixelsPerMetre;
        _least = Math.Max((int)Math.Round(PartSpecks.LeastShare * tall * tall), 1);
        _most = (int)(PartSpecks.MostShare * tall * tall);
        int pixels = views.Widths.Max() * height;
        _partAt = new int[pixels];
        _visited = new int[pixels];
        _drawn = new int[pixels];
        _depth = new float[pixels];
        _skin = new float[pixels];
        _isAround = new bool[nodes.Count + 1];
    }

    /// <summary>Adds what one side shows to <paramref name="found"/>.</summary>
    /// <param name="view">The number of the side.</param>
    /// <param name="image">The side, every part in its number (<see cref="GreyModel.PartAt"/>).</param>
    /// <param name="found">The places.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public void Look(int view, PixelBuffer image, List<SeenSpeck> found, CancellationToken cancellationToken)
    {
        _width = image.Width;
        FindPatches(image, cancellationToken);
        if (_patches.Count == 0)
            return;

        Array.Clear(_visited);
        Array.Clear(_drawn);
        ModelCamera camera = _views.Camera(view);
        Matrix4x4 toImage = camera.View * camera.Projection((float)_width / _height);
        Matrix4x4.Invert(toImage, out Matrix4x4 toModel);
        bool hasSkin = false;
        _patches.Sort((a, b) => (a.Part, a.First).CompareTo((b.Part, b.First)));
        for (int from = 0, to; from < _patches.Count; from = to)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Patch first = _patches[from];
            Box box = first.Wide(_width, _height);
            for (to = from + 1; to < _patches.Count && _patches[to].Part == first.Part; to++)
                box = box.With(_patches[to].Wide(_width, _height));
            DrawAlone(first.Part, box, toImage, cancellationToken);
            for (int p = from; p < to; p++)
            {
                if (!IsMostlyHidden(_patches[p], p + 1))
                    continue;
                if (!hasSkin)
                {
                    DrawSkin(toImage, cancellationToken);
                    hasSkin = true;
                }

                if (ComesThrough(_patches[p], toModel) && PlaceOf(_patches[p], toModel) is Vector3 place)
                {
                    double area = _patches[p].Count / (_views.PixelsPerMetre * _views.PixelsPerMetre);
                    found.Add(new SeenSpeck(_patches[p].Part, _patches[p].Around, view, place, area));
                }
            }
        }
    }

    /// <summary>The connected patches of one part that are small, but not too small to matter, and have only other parts round them.</summary>
    private void FindPatches(PixelBuffer image, CancellationToken cancellationToken)
    {
        _patches.Clear();
        _pixels.Clear();
        Array.Clear(_isAround);
        Array.Clear(_visited);
        for (int y = 0; y < _height; y++)
        {
            ReadOnlySpan<byte> row = image.GetRow(0, y);
            for (int x = 0; x < _width; x++)
                _partAt[(y * _width) + x] = GreyModel.PartAt(row.Slice(x * 4, 4));
        }

        for (int at = 0; at < _width * _height; at++)
        {
            if (at % _width == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (_partAt[at] == 0 || _visited[at] != 0)
                continue;
            int first = _pixels.Count;
            if (Follow(at) is Patch patch)
                _patches.Add(patch);
            else
                _pixels.RemoveRange(first, _pixels.Count - first);
        }
    }

    /// <summary>Visits all of the patch a pixel belongs to; null when it is too large or too small or lies beside the background.</summary>
    private Patch? Follow(int start)
    {
        int part = _partAt[start];
        int first = _pixels.Count;
        int count = 0;
        bool isOpen = false;
        var box = new Box(_width, _height, -1, -1);
        _around.Clear();
        _visited[start] = 1;
        _pending.Push(start);
        while (_pending.TryPop(out int at))
        {
            (int y, int x) = Math.DivRem(at, _width);
            bool isSmall = ++count <= _most;
            if (isSmall)
            {
                _pixels.Add(at);
                box = box.With(new Box(x, y, x, y));
            }

            for (int i = 0; i < 9; i++)
            {
                (int nextX, int nextY) = (x + (i % 3) - 1, y + (i / 3) - 1);
                if ((uint)nextX >= (uint)_width || (uint)nextY >= (uint)_height)
                {
                    isOpen = true;
                    continue;
                }

                int next = (nextY * _width) + nextX;
                int other = _partAt[next];
                if (other == 0)
                {
                    isOpen = true;
                }
                else if (other != part)
                {
                    if (isSmall)
                        _around.Add(other);
                }
                else if (_visited[next] == 0)
                {
                    _visited[next] = 1;
                    _pending.Push(next);
                }
            }
        }

        if (isOpen || count < _least || count > _most || _around.Count == 0)
            return null;
        foreach (int other in _around)
            _isAround[other] = true;
        return new Patch(part, MostOften(_around), first, count, box);
    }

    private static int MostOften(List<int> numbers)
    {
        numbers.Sort();
        (int best, int most) = (0, 0);
        for (int from = 0, to; from < numbers.Count; from = to)
        {
            for (to = from + 1; to < numbers.Count && numbers[to] == numbers[from]; to++) { }
            if (to - from > most)
                (best, most) = (numbers[from], to - from);
        }

        return best;
    }

    /// <summary>How far away the skin is that each pixel beside a patch shows; infinitely far where a material may cut it away.</summary>
    private void DrawSkin(in Matrix4x4 toImage, CancellationToken cancellationToken)
    {
        Array.Fill(_skin, float.PositiveInfinity);
        Box near = _patches[0].Wide(_width, _height);
        foreach (Patch patch in _patches)
            near = near.With(patch.Wide(_width, _height));
        for (int part = 1; part <= _nodes.Count; part++)
        {
            if (_isAround[part])
                Draw(part, near, isAlone: false, toImage, cancellationToken);
        }
    }

    /// <summary>Draws one part as if there were no other, within a box: which pixels it covers, and how far away its nearest skin is.</summary>
    private void DrawAlone(int part, in Box box, in Matrix4x4 toImage, CancellationToken cancellationToken) =>
        Draw(part, box, isAlone: true, toImage, cancellationToken);

    private void Draw(int part, in Box box, bool isAlone, in Matrix4x4 toImage, CancellationToken cancellationToken)
    {
        int node = _nodes[part - 1];
        ModelMesh mesh = _model.Meshes[_model.Nodes[node].Mesh!.Value];
        Placement placement = Placement.Of(_model, node, _world);
        float[] weights = [.. mesh.Weights];
        foreach (MeshPrimitive primitive in mesh.Primitives)
        {
            if (GreyModel.HasHoles(_model, primitive))
                continue;
            Vector3[] points = placement.Positions(primitive, weights);
            for (int i = 0; i < points.Length; i++)
            {
                Vector4 clip = Vector4.Transform(points[i], toImage);
                points[i] = new Vector3(
                    ((clip.X / clip.W) + 1) / 2 * _width,
                    (1 - (clip.Y / clip.W)) / 2 * _height,
                    clip.Z / clip.W
                );
            }

            ReadOnlySpan<uint> indices = primitive.Indices.Span;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (t % 3072 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                if (indices[t] < points.Length && indices[t + 1] < points.Length && indices[t + 2] < points.Length)
                    DrawTriangle(
                        part,
                        box,
                        isAlone,
                        points[indices[t]],
                        points[indices[t + 1]],
                        points[indices[t + 2]],
                        cancellationToken
                    );
            }
        }
    }

    private void DrawTriangle(
        int part,
        in Box box,
        bool isAlone,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        CancellationToken cancellationToken
    )
    {
        Vector3 low = Vector3.Min(a, Vector3.Min(b, c));
        Vector3 high = Vector3.Max(a, Vector3.Max(b, c));
        int left = Math.Max(box.Left, (int)MathF.Ceiling(low.X - 0.5f));
        int right = Math.Min(box.Right, (int)MathF.Floor(high.X - 0.5f));
        int top = Math.Max(box.Top, (int)MathF.Ceiling(low.Y - 0.5f));
        int bottom = Math.Min(box.Bottom, (int)MathF.Floor(high.Y - 0.5f));
        if (left > right || top > bottom)
            return;
        double area = Twice(a, b, c.X, c.Y);
        if (!(Math.Abs(area) > 0))
            return;
        for (int y = top; y <= bottom; y++)
        {
            _looked += right - left + 1;
            if (_looked >= MostBetweenStops)
            {
                _looked = 0;
                cancellationToken.ThrowIfCancellationRequested();
            }

            for (int x = left; x <= right; x++)
            {
                double ofA = Twice(b, c, x + 0.5, y + 0.5) / area;
                double ofB = Twice(c, a, x + 0.5, y + 0.5) / area;
                double ofC = 1 - ofA - ofB;
                if (ofA < 0 || ofB < 0 || ofC < 0)
                    continue;
                float depth = (float)((ofA * a.Z) + (ofB * b.Z) + (ofC * c.Z));
                int at = (y * _width) + x;
                if (!isAlone)
                {
                    if (_partAt[at] == part && depth < _skin[at])
                        _skin[at] = depth;
                    continue;
                }

                if (_drawn[at] == part && _depth[at] <= depth)
                    continue;
                _drawn[at] = part;
                _depth[at] = depth;
            }
        }

        static double Twice(Vector3 from, Vector3 to, double x, double y) =>
            (((double)to.X - from.X) * (y - from.Y)) - (((double)to.Y - from.Y) * (x - from.X));
    }

    /// <summary>Whether the part, drawn alone, goes on round the patch: within a box three times as wide and as high.</summary>
    private bool IsMostlyHidden(in Patch patch, int visit)
    {
        Box box = patch.Wide(_width, _height);
        _pending.Clear();
        foreach (int at in Pixels(patch))
        {
            _visited[at] = visit;
            _pending.Push(at);
        }

        int count = patch.Count;
        while (count < LeastCovered * patch.Count && _pending.TryPop(out int at))
        {
            (int y, int x) = Math.DivRem(at, _width);
            for (int nextY = Math.Max(y - 1, box.Top); nextY <= Math.Min(y + 1, box.Bottom); nextY++)
            {
                for (int nextX = Math.Max(x - 1, box.Left); nextX <= Math.Min(x + 1, box.Right); nextX++)
                {
                    int next = (nextY * _width) + nextX;
                    if (_drawn[next] != patch.Part || _visited[next] == visit)
                        continue;
                    _visited[next] = visit;
                    _pending.Push(next);
                    count++;
                }
            }
        }

        return count >= LeastCovered * patch.Count;
    }

    /// <summary>
    /// Whether the part goes on right under the skin round the patch, along enough of its edge. Where it only shows through
    /// a gap, that skin lies well before it.
    /// </summary>
    private bool ComesThrough(in Patch patch, in Matrix4x4 toModel)
    {
        (int edge, int touching) = (0, 0);
        double most = Touching / _views.PixelsPerMetre;
        foreach (int at in Pixels(patch))
        {
            // No pixel of a patch lies at the image's border: such a one is open.
            foreach (int next in (ReadOnlySpan<int>)[at - 1, at + 1, at - _width, at + _width])
            {
                if (_partAt[next] == patch.Part)
                    continue;
                edge++;
                if (
                    _drawn[next] == patch.Part
                    && float.IsFinite(_skin[next])
                    && Vector3.Distance(PointAt(next, _depth[next], toModel), PointAt(next, _skin[next], toModel)) < most
                )
                    touching++;
            }
        }

        return touching >= LeastTouching * edge;
    }

    /// <summary>The place on the part's skin that the patch's pixel nearest its middle shows.</summary>
    private Vector3? PlaceOf(in Patch patch, in Matrix4x4 toModel)
    {
        (double middleX, double middleY) = (0, 0);
        foreach (int at in Pixels(patch))
        {
            middleX += (double)(at % _width) / patch.Count;
            middleY += (double)(at / _width) / patch.Count;
        }

        int best = -1;
        double nearest = double.PositiveInfinity;
        foreach (int at in Pixels(patch))
        {
            (double x, double y) = ((at % _width) - middleX, (at / _width) - middleY);
            double away = (x * x) + (y * y);
            // At its very edge a pixel can be the part's in one drawing and not in the other.
            if (_drawn[at] == patch.Part && away < nearest)
                (best, nearest) = (at, away);
        }

        return best < 0 ? null : PointAt(best, _depth[best], toModel);
    }

    /// <summary>The point of the model's space that a pixel shows at a depth.</summary>
    private Vector3 PointAt(int at, float depth, in Matrix4x4 toModel)
    {
        var seen = new Vector3((((at % _width) + 0.5f) / _width * 2) - 1, 1 - (((at / _width) + 0.5f) / _height * 2), depth);
        Vector4 place = Vector4.Transform(seen, toModel);
        return new Vector3(place.X, place.Y, place.Z) / place.W;
    }

    private ReadOnlySpan<int> Pixels(in Patch patch) => CollectionsMarshal.AsSpan(_pixels).Slice(patch.First, patch.Count);

    /// <summary>A small connected patch of a part.</summary>
    /// <param name="Part">The part's number.</param>
    /// <param name="Around">The number of the part that touches it most.</param>
    /// <param name="First">Where its pixels begin in the list of all.</param>
    /// <param name="Count">The number of its pixels.</param>
    /// <param name="Bounds">What holds them.</param>
    private readonly record struct Patch(int Part, int Around, int First, int Count, Box Bounds)
    {
        /// <summary>A box three times as wide and as high round the same middle, within the image.</summary>
        public Box Wide(int width, int height)
        {
            int across = Bounds.Right - Bounds.Left + 1;
            int down = Bounds.Bottom - Bounds.Top + 1;
            return new Box(
                Math.Max(Bounds.Left - across, 0),
                Math.Max(Bounds.Top - down, 0),
                Math.Min(Bounds.Right + across, width - 1),
                Math.Min(Bounds.Bottom + down, height - 1)
            );
        }
    }

    /// <summary>A box of pixels, its last column and row among them.</summary>
    private readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public Box With(Box other) =>
            new(
                Math.Min(Left, other.Left),
                Math.Min(Top, other.Top),
                Math.Max(Right, other.Right),
                Math.Max(Bottom, other.Bottom)
            );
    }
}

/// <summary>A place as one side shows it.</summary>
/// <param name="Part">The number of the part that comes through, counted from 1.</param>
/// <param name="Around">The number of the part round it.</param>
/// <param name="View">The number of the side.</param>
/// <param name="Place">Its middle, in the model's space.</param>
/// <param name="Area">Its size, in square metres.</param>
internal readonly record struct SeenSpeck(int Part, int Around, int View, Vector3 Place, double Area);
