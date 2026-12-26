using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Building;

/// <summary>An earlier part a shape or a modifier names, checked by <see cref="FigureFile"/>.</summary>
/// <param name="Node">Where it is named.</param>
/// <param name="Name">The part's name.</param>
/// <param name="IsLoft">Whether only a loft will do.</param>
[Experimental("DRMODEL001")]
internal sealed record PartRef(FileNode Node, string Name, bool IsLoft = false);

/// <summary>The parts of a figure as what comes later sees them, each made once, when it is first needed.</summary>
[Experimental("DRMODEL001")]
internal sealed class Others(IReadOnlyList<PartSpec> parts)
{
    /// <summary>For what stands alone.</summary>
    public static readonly Others None = new([]);

    private readonly Dictionary<PartSpec, Surface> _outer = [];
    private readonly Dictionary<string, Ground> _grounds = [];
    private long _groundPoints;

    /// <summary>The points of the skins kept to lie on; the next ones past it take the place of all before.</summary>
    private const long MostGroundPoints = 2_000_000;

    /// <summary>A part's outer skin: before its thickness, and before its mirror.</summary>
    public Surface OuterOf(PartSpec part, CancellationToken cancellationToken)
    {
        if (_outer.TryGetValue(part, out Surface? made))
            return made;

        // What it lies on is made first, the earliest part first: a chain of parts that each called for the one below
        // would run out of stack.
        var needed = new HashSet<PartSpec> { part };
        var pending = new Stack<PartSpec>([part]);
        while (pending.TryPop(out PartSpec? next))
            foreach (PartRef other in next.Skin.Needs)
                if (!other.IsLoft && Named(other) is PartSpec below && !_outer.ContainsKey(below) && needed.Add(below))
                    pending.Push(below);
        foreach (PartSpec next in parts.Where(needed.Contains))
        {
            cancellationToken.ThrowIfCancellationRequested();
            _outer.Add(next, next.Skin.MakeOuter(this, cancellationToken));
        }

        return _outer[part];
    }

    /// <summary>The shape of a named part.</summary>
    public Shape ShapeOf(PartRef part) => parts.First(other => other.Names[0] == part.Name).Skin.Shape;

    /// <summary>The skins of the named parts, to lie on.</summary>
    public Ground On(IReadOnlyList<PartRef> named, CancellationToken cancellationToken)
    {
        string key = string.Join('\n', named.Select(part => part.Name));
        if (_grounds.TryGetValue(key, out Ground? ground))
            return ground;
        var skins = new List<Surface>();
        foreach (PartRef one in named)
        {
            PartSpec part = Named(one);
            Surface outer = OuterOf(part, cancellationToken);
            skins.Add(part.Names[0] == one.Name ? outer : outer.Mirror());
        }

        long points = skins.Sum(skin => (long)skin.Places.Length);
        if (_groundPoints + points > MostGroundPoints)
        {
            _grounds.Clear();
            _groundPoints = 0;
        }

        _groundPoints += points;
        ground = new Ground(skins, string.Join(", ", named.Select(part => part.Name)), cancellationToken);
        _grounds.Add(key, ground);
        return ground;
    }

    private PartSpec Named(PartRef one) => parts.First(other => other.Names.Contains(one.Name));
}

/// <summary>Skins something can lie on.</summary>
[Experimental("DRMODEL001")]
internal sealed class Ground
{
    private const int Finest = 12;

    private readonly MeshSurfaceIndex _index;
    private readonly uint[][] _corners;
    private readonly Spot[][] _normals;

    public Ground(List<Surface> skins, string names, CancellationToken cancellationToken)
    {
        Names = names;
        _corners = [.. skins.Select(skin => skin.Corners())];
        _normals = [.. skins.Select(skin => skin.Normals(cancellationToken))];
        _index = MeshSurfaceIndex.Build([.. skins.Select((skin, i) => new SurfaceGeometry(skin.Points(), _corners[i]))]);
    }

    /// <summary>The names of its parts.</summary>
    public string Names { get; }

    /// <summary>The nearest place, with the direction the skin faces there.</summary>
    public (Spot Place, Spot Facing)? Nearest(Spot from) => Read(_index.Closest(from.ToVector()));

    /// <summary>The first place met on the straight line through a point, coming from far off.</summary>
    public (Spot Place, Spot Facing)? First(Spot through, Spot direction)
    {
        (Vector3 least, Vector3 most) = (_index.Bounds.Min, _index.Bounds.Max);
        if (_index.TriangleCount == 0)
            return null;
        double begin = double.PositiveInfinity;
        for (int corner = 0; corner < 8; corner++)
        {
            var place = new Spot(
                (corner & 1) == 0 ? least.X : most.X,
                (corner & 2) == 0 ? least.Y : most.Y,
                (corner & 4) == 0 ? least.Z : most.Z
            );
            begin = Math.Min(begin, Spot.Dot(place, direction));
        }

        Spot origin = through + (direction * (begin - 1 - Spot.Dot(through, direction)));
        return Read(_index.Raycast(origin.ToVector(), direction.ToVector()));
    }

    /// <summary>
    /// Lays a sheet along a direction onto the first skin met, nowhere under it: every face is tried at many places, and
    /// its corners come as far forward as the foremost of them needs. What hangs over the edge goes on straight.
    /// </summary>
    /// <returns>The points, or null when the sheet lies over nothing.</returns>
    public Spot[]? Drop(Surface sheet, Spot direction, double above, int smooth, CancellationToken cancellationToken)
    {
        int count = sheet.Places.Length;
        double[] depth = new double[count];
        Array.Fill(depth, double.PositiveInfinity);
        foreach (Face face in sheet.Faces)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Spot place in PlacesOf(sheet, face))
            {
                if (First(place, direction) is not (Spot on, _))
                    continue;
                double there = Spot.Dot(on, direction) - above;
                foreach (int corner in face.Corners())
                    depth[corner] = Math.Min(depth[corner], there);
            }
        }

        if (depth.All(double.IsPositiveInfinity))
            return null;
        List<int>[] beside = Beside(sheet);
        while (depth.Any(double.IsPositiveInfinity))
        {
            cancellationToken.ThrowIfCancellationRequested();
            double[] known = [.. depth];
            bool isDone = true;
            for (int i = 0; i < count; i++)
            {
                double[] near = double.IsPositiveInfinity(known[i])
                    ? [.. beside[i].Select(j => known[j]).Where(double.IsFinite)]
                    : [];
                if (near.Length == 0)
                    continue;
                depth[i] = near.Average();
                isDone = false;
            }

            if (isDone)
                break;
        }

        // A point only ever comes forward, so smoothing leaves nothing under the skin.
        for (int round = 0; round < smooth; round++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double[] before = [.. depth];
            for (int i = 0; i < count; i++)
                if (beside[i].Count > 0)
                    depth[i] = Math.Min(before[i], beside[i].Average(j => before[j]));
        }

        return
        [
            .. sheet.Places.Select(
                (place, i) => double.IsFinite(depth[i]) ? place + (direction * (depth[i] - Spot.Dot(place, direction))) : place
            ),
        ];
    }

    /// <summary>Lays a sheet on the nearest places, then lifts it where a face would still cut through the skin.</summary>
    public Spot[] Wrap(Surface sheet, double above, CancellationToken cancellationToken)
    {
        var places = new Spot[sheet.Places.Length];
        var facing = new Spot[places.Length];
        for (int i = 0; i < places.Length; i++)
        {
            if (i % 256 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            (Spot on, facing[i]) = Nearest(sheet.Places[i]) ?? (sheet.Places[i], default);
            places[i] = on + (facing[i] * above);
        }

        Face[] faces = [.. sheet.Faces];
        double[] needed = new double[faces.Length];
        double[] lift = new double[places.Length];
        Array.Fill(lift, 1);
        var parallel = new ParallelOptions { CancellationToken = cancellationToken };
        for (int round = 0; round < 6; round++)
        {
            Surface laid = sheet.With(places);
            double[] before = lift;
            // Each face writes its own number, so the threads change nothing; one no corner of which was lifted has none.
            Parallel.For(
                0,
                faces.Length,
                parallel,
                f =>
                {
                    needed[f] = 0;
                    if (!faces[f].Corners().Any(corner => before[corner] > 0))
                        return;
                    foreach (Spot place in PlacesOf(laid, faces[f]))
                        if (Nearest(place) is (Spot on, Spot up))
                            needed[f] = Math.Max(needed[f], above - Spot.Dot(place - on, up));
                }
            );
            lift = new double[places.Length];
            for (int f = 0; f < faces.Length; f++)
                foreach (int corner in faces[f].Corners())
                    lift[corner] = Math.Max(lift[corner], needed[f]);

            if (lift.Max() < 0.01)
                break;
            places = [.. places.Select((place, i) => place + (facing[i] * lift[i]))];
        }

        return places;
    }

    private (Spot Place, Spot Facing)? Read(SurfaceHit? found)
    {
        if (found is not SurfaceHit hit)
            return null;
        ReadOnlySpan<uint> at = _corners[hit.Primitive].AsSpan(3 * hit.Triangle, 3);
        Spot[] normals = _normals[hit.Primitive];
        Spot facing =
            (normals[at[0]] * hit.Barycentric.X) + (normals[at[1]] * hit.Barycentric.Y) + (normals[at[2]] * hit.Barycentric.Z);
        return (Spot.Of(hit.Position), facing.Unit());
    }

    /// <summary>Places spread over a face, its corners and sides included, about two dots apart.</summary>
    private static IEnumerable<Spot> PlacesOf(Surface sheet, Face face)
    {
        (Spot a, Spot b, Spot c) = (sheet.Places[face.A], sheet.Places[face.B], sheet.Places[face.C]);
        Spot d = face.D < 0 ? c : sheet.Places[face.D];
        int down = Steps((b - a).Length, (c - d).Length);
        int right = Steps((d - a).Length, (c - b).Length);
        for (int i = 0; i <= down; i++)
        for (int j = 0; j <= right; j++)
        {
            (double u, double v) = ((double)i / down, (double)j / right);
            yield return (((a * (1 - u)) + (b * u)) * (1 - v)) + (((d * (1 - u)) + (c * u)) * v);
        }

        static int Steps(double one, double other) => Math.Clamp((int)Math.Ceiling(Math.Max(one, other) / 2), 1, Finest);
    }

    private static List<int>[] Beside(Surface sheet)
    {
        var beside = new List<int>[sheet.Places.Length];
        for (int i = 0; i < beside.Length; i++)
            beside[i] = [];
        foreach ((int from, int to) in sheet.Faces.SelectMany(face => face.Edges()))
        {
            if (!beside[from].Contains(to))
                beside[from].Add(to);
            if (!beside[to].Contains(from))
                beside[to].Add(from);
        }

        return beside;
    }
}

/// <summary>The keys of what lies on other parts.</summary>
[Experimental("DRMODEL001")]
internal static class LyingKeys
{
    public static readonly FormatKey On = new(
        "on",
        "a part's name, or [name, …]",
        "The parts it lies on, which have to stand earlier in the file. Their outer skins count. A part with \"guide\": true serves for this alone."
    );
    public static readonly FormatKey From = new(
        "from",
        "\"front\", \"back\", \"left\", \"right\", \"above\" or \"below\"",
        "Where you look from: every point goes straight away from you, onto the first skin it meets, so the measure in that direction does not count. When missing, every point goes to the place nearest to it."
    );

    private static readonly (string Word, Spot Direction)[] Sides =
    [
        ("front", new Spot(0, 1, 0)),
        ("back", new Spot(0, -1, 0)),
        ("left", new Spot(-1, 0, 0)),
        ("right", new Spot(1, 0, 0)),
        ("above", new Spot(0, 0, 1)),
        ("below", new Spot(0, 0, -1)),
    ];

    public static List<PartRef> ReadOn(FileNode node)
    {
        FileNode[] names = node.IsArray ? node.Items(100, 1) : [node];
        var on = new List<PartRef>();
        foreach (FileNode name in names)
        {
            var part = new PartRef(name, name.String());
            if (on.Exists(other => other.Name == part.Name))
                throw name.Refuse("this part is named twice");
            on.Add(part);
        }

        return on;
    }

    /// <summary>The direction looked in, or null when the key is missing.</summary>
    public static (string Word, Spot Direction)? ReadFrom(FileNode owner)
    {
        if (From.Find(owner) is not FileNode node)
            return null;
        string word = node.String();
        int at = Array.FindIndex(Sides, side => side.Word == word);
        return at >= 0
            ? Sides[at]
            : throw node.Refuse(
                $"this is not known; the nearest is '{FileNode.Nearest(word, [.. Sides.Select(side => side.Word)])}'"
            );
    }
}
