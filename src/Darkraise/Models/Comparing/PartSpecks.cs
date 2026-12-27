using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>
/// The small places where one part of a model comes through another at rest, as a lock of hair does whose tip has gone through
/// a collar. The model is looked at from sixteen sides. A place is told when it is small beside the figure, when only other
/// parts lie round it, when at least half of its part is hidden just there, and when the part goes on right under the skin
/// round it: neither a button that lies on a coat nor a neck seen between two locks is one. Nor is a long spike, most of
/// whose edge stands free.
/// </summary>
/// <remarks>
/// A part is a node with a mesh; <see cref="ModelPieces.TakeApart"/> gives a model of one mesh its parts. What a
/// material cuts holes out of is not judged; <see cref="NotJudged"/> names such parts.
/// </remarks>
[Experimental("DRMODEL001")]
public sealed class PartSpecks
{
    /// <summary>The largest height the sides are drawn at, in pixels.</summary>
    public const int MostHeight = 1024;

    /// <summary>A place is smaller than this share of the figure's height squared.</summary>
    internal const double MostShare = 1e-4;

    /// <summary>And at least this share of it: four pixels of a side drawn at <see cref="MostHeight"/>.</summary>
    internal const double LeastShare = 4e-6;

    /// <summary>The least height of a side: a place has at most five pixels there.</summary>
    internal const int LeastHeight = 256;

    private static readonly double[] s_turns = [.. Enumerable.Range(0, 16).Select(side => side * 22.5)];

    private PartSpecks(IReadOnlyList<PartSpeck> all, IReadOnlyList<string> notJudged) => (All, NotJudged) = (all, notJudged);

    /// <summary>Every place once, the largest first.</summary>
    public IReadOnlyList<PartSpeck> All { get; }

    /// <summary>
    /// The parts whose material cuts holes out of them: neither what of them comes through another part is told, nor what
    /// comes through them.
    /// </summary>
    public IReadOnlyList<string> NotJudged { get; }

    /// <summary>Looks for such places in <paramref name="model"/>.</summary>
    /// <param name="model">The model, its up +Y and its front +Z.</param>
    /// <param name="height">The height each side is drawn at, from 256 to <see cref="MostHeight"/> pixels; what is smaller than a pixel is not seen.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The places.</returns>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw.</exception>
    public static PartSpecks Find(Model model, int height = MostHeight, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, LeastHeight);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MostHeight);

        Model numbered = GreyModel.Numbered(model, out IReadOnlyList<int> parts, cancellationToken);
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(numbered, cancellationToken);
        if (prepared.Bounds.Size.Length() is not (> 0 and < float.PositiveInfinity))
            return new PartSpecks([], []);

        var views = new SideViews(prepared.Bounds, s_turns, height);
        var search = new SpeckSearch(model, parts, views, height);
        var seen = new List<SeenSpeck>();
        for (int v = 0; v < s_turns.Length; v++)
        {
            using PixelBuffer image = PixelBuffer.Allocate(views.Widths[v], height, PixelFormat.Bgra8);
            renderer.Render(prepared, views.Camera(v), image, new RenderOptions { Mode = RenderMode.Unlit }, cancellationToken);
            search.Look(v, image, seen, cancellationToken);
        }

        string[] notJudged =
        [
            .. parts
                .Where(node =>
                    model.Meshes[model.Nodes[node].Mesh!.Value].Primitives.Any(primitive => GreyModel.HasHoles(model, primitive))
                )
                .Select(node => GreyModel.NameOf(model, node)),
        ];
        return new PartSpecks(Once(model, parts, seen, (float)(2 * Math.Sqrt(MostShare) * views.Tall)), notJudged);
    }

    /// <summary>
    /// The places without those already seen from another side, where they were larger. Two places of a part that are
    /// <paramref name="near"/> to each other are one, unless the same side shows both.
    /// </summary>
    private static List<PartSpeck> Once(Model model, IReadOnlyList<int> parts, List<SeenSpeck> seen, float near)
    {
        var kept = new List<PartSpeck>();
        var byCell = new Dictionary<(int Part, int X, int Y, int Z), List<SeenSpeck>>();
        foreach (SeenSpeck speck in seen.OrderByDescending(speck => speck.Area))
        {
            Vector3 cell = speck.Place / near;
            (int x, int y, int z) = ((int)MathF.Floor(cell.X), (int)MathF.Floor(cell.Y), (int)MathF.Floor(cell.Z));
            if (IsKnown(speck, x, y, z))
                continue;
            if (!byCell.TryGetValue((speck.Part, x, y, z), out List<SeenSpeck>? its))
                byCell[(speck.Part, x, y, z)] = its = [];
            its.Add(speck);
            kept.Add(
                new PartSpeck(
                    GreyModel.NameOf(model, parts[speck.Part - 1]),
                    GreyModel.NameOf(model, parts[speck.Around - 1]),
                    s_turns[speck.View],
                    speck.Place,
                    speck.Area
                )
            );
        }

        return kept;

        bool IsKnown(SeenSpeck speck, int x, int y, int z)
        {
            for (int i = 0; i < 27; i++)
            {
                (int, int, int, int) key = (speck.Part, x + (i % 3) - 1, y + (i / 3 % 3) - 1, z + (i / 9) - 1);
                if (!byCell.TryGetValue(key, out List<SeenSpeck>? its))
                    continue;
                foreach (SeenSpeck known in its)
                {
                    if (known.View != speck.View && Vector3.Distance(known.Place, speck.Place) < near)
                        return true;
                }
            }

            return false;
        }
    }
}

/// <summary>A small place where one part shows through another.</summary>
/// <param name="Part">The part that comes through: the node's name, else the mesh's.</param>
/// <param name="Around">The part round it; of several the one that touches it most.</param>
/// <param name="Turn">The side it is seen from at its largest, as in <see cref="ReferenceView.Turn"/>.</param>
/// <param name="Place">Its middle, in the model's space; <see cref="ReferenceSet.PlaceOf"/> gives it in dots.</param>
/// <param name="Area">Its size as seen from there, in square metres.</param>
[Experimental("DRMODEL001")]
public sealed record PartSpeck(string Part, string Around, double Turn, Vector3 Place, double Area);
