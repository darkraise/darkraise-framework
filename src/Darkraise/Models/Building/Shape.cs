using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>What a part is made of, read and checked; <see cref="Make"/> turns it into points and faces.</summary>
[Experimental("DRMODEL001")]
internal abstract class Shape
{
    /// <summary>The farthest dot a measure may name.</summary>
    protected const double Far = ReferenceSet.FarthestDot;

    /// <summary>The most columns or steps, so that a mistyped number is told at its place.</summary>
    protected const int MostSteps = 4096;

    /// <summary>The points it makes, before a modifier adds to them.</summary>
    public abstract long Points { get; }

    /// <summary>Whether it has no open edge.</summary>
    public abstract bool IsClosed { get; }

    /// <summary>Whether it is hardly more than the points that were typed.</summary>
    public virtual bool IsRaw => false;

    /// <summary>The points of a row, or 0 when it is not made of rows.</summary>
    public virtual int RowPoints => 0;

    /// <summary>The earlier parts it needs.</summary>
    public virtual IReadOnlyList<PartRef> Needs => [];

    public abstract Surface Make(Others others, CancellationToken cancellationToken);

    /// <summary>Refuses what only its pieces can tell to be too much; called once, after <see cref="Points"/> was held.</summary>
    public virtual void Hold(BuildLimits limits, CancellationToken cancellationToken) { }

    /// <summary>The lines of a table whose keys are numbers; more than <see cref="MostSteps"/> are refused before one is read.</summary>
    public static IEnumerable<(string Key, FileNode Value)> ReadTable(FileNode table) =>
        table.Members().Take(MostSteps + 1).Count() <= MostSteps
            ? table.Members()
            : throw table.Refuse($"the table has more than {MostSteps} lines");

    /// <summary>A point: <c>[x, y, r]</c>.</summary>
    public static Spot ReadSpot(FileNode node)
    {
        FileNode[] numbers = node.Items(3, 3);
        return new Spot(numbers[0].Number(-Far, Far), numbers[1].Number(-Far, Far), numbers[2].Number(-Far, Far));
    }

    /// <summary>A direction: <c>[x, y, r]</c> of any length but none.</summary>
    public static Spot ReadDirection(FileNode node)
    {
        Spot direction = ReadSpot(node).Unit();
        return direction == default ? throw node.Refuse("a direction needs a length") : direction;
    }

    /// <summary>Places softly through every given point: <paramref name="count"/> of them, or all round when <paramref name="isRing"/>.</summary>
    public static Spot[] Through(IReadOnlyList<Spot> given, int count, bool isRing)
    {
        double[] at = [.. Enumerable.Range(0, given.Count).Select(i => (double)i)];
        double period = isRing ? given.Count : 0;
        var x = new SoftCurve(at, [.. given.Select(spot => spot.X)], period);
        var y = new SoftCurve(at, [.. given.Select(spot => spot.Y)], period);
        var r = new SoftCurve(at, [.. given.Select(spot => spot.R)], period);
        var places = new Spot[count];
        double step = isRing ? period / count : (given.Count - 1.0) / (count - 1);
        for (int i = 0; i < count; i++)
        {
            double place = isRing || i + 1 < count ? i * step : given.Count - 1;
            places[i] = new Spot(x.At(place), y.At(place), r.At(place));
        }

        return places;
    }
}

/// <summary>A kind of shape: its page and how it is read.</summary>
[Experimental("DRMODEL001")]
internal sealed record ShapeKind(FormatPage Page, Func<FileNode, Shape> Read);
