using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Models.Comparing;

/// <summary>What can be read off the reference pictures: sizes, widths row by row, colours, and whether the views agree.</summary>
[Experimental("DRMODEL001")]
public sealed class PictureMeasures
{
    // Pictures of one figure still differ a little; only what is past these shares of the figure is worth a word.
    private const double HeightTolerance = 0.015;
    private const double WidthTolerance = 0.03;
    private const double GoodShare = 95;

    private PictureMeasures() { }

    /// <summary>The measures of each view, in the order of the set.</summary>
    public required IReadOnlyList<PictureViewMeasures> Views { get; init; }

    /// <summary>The pairs of views taken from opposite sides.</summary>
    public required IReadOnlyList<OppositeViews> Opposites { get; init; }

    /// <summary>
    /// The best outline mean a model can reach on these pictures, in percent: outlines seen from two opposite sides are
    /// mirror images, so no model fits both pictures better than they fit each other.
    /// </summary>
    public required double Ceiling { get; init; }

    /// <summary>One sentence for each thing in which the views do not agree; empty when they do.</summary>
    public required IReadOnlyList<string> Disagreements { get; init; }

    /// <summary>Measures the pictures of <paramref name="references"/>.</summary>
    /// <param name="references">The pictures.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The measures.</returns>
    public static PictureMeasures Of(ReferenceSet references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(references);
        PictureViewMeasures[] views = [.. references.Views.Select(view => Measure(view, cancellationToken))];
        IReadOnlyList<OppositeViews> opposites = FindOpposites(references, cancellationToken);
        return new PictureMeasures
        {
            Views = views,
            Opposites = opposites,
            Ceiling = CeilingOf(references, opposites),
            Disagreements = [.. Disagree(references, views, opposites, cancellationToken)],
        };
    }

    /// <summary>The pairs of opposite views with the share of their outlines.</summary>
    internal static IReadOnlyList<OppositeViews> FindOpposites(ReferenceSet references, CancellationToken cancellationToken)
    {
        var pairs = new List<OppositeViews>();
        for (int i = 0; i < references.Views.Count; i++)
        {
            ReferenceView view = references.Views[i];
            for (int j = i + 1; j < references.Views.Count; j++)
            {
                ReferenceView other = references.Views[j];
                if (!AreOpposite(view.Turn, other.Turn))
                    continue;
                int sum = (int)Math.Round(view.Centre + other.Centre);
                Overlap overlap = Mirrored(references, view, other, sum, cancellationToken);
                pairs.Add(new OppositeViews(view.Name, other.Name, 100 * overlap.Share, overlap.Ceiling));
                break;
            }
        }

        return pairs;
    }

    /// <summary>
    /// The mean over all views when every pair of opposite views reaches its ceiling and any other view 100 %. A view that
    /// is opposite to several counts in one pair only, the one that agrees least.
    /// </summary>
    internal static double CeilingOf(ReferenceSet references, IReadOnlyList<OppositeViews> opposites)
    {
        var paired = new HashSet<string>();
        double lost = 0;
        foreach (OppositeViews pair in opposites.OrderBy(pair => pair.Ceiling))
        {
            if (paired.Contains(pair.View) || paired.Contains(pair.Other))
                continue;
            paired.Add(pair.View);
            paired.Add(pair.Other);
            lost += 2 * (100 - pair.Ceiling);
        }

        return 100 - (lost / references.Views.Count);
    }

    /// <summary>
    /// The columns of the figure's middle that fit best: a front or back view is mirrored on itself, any other view gives
    /// the middle of its box, and a view opposite to an earlier one follows from that one.
    /// </summary>
    internal static double[] ProposeCentres(
        IReadOnlyList<(PictureMask Figure, double Turn)> views,
        CancellationToken cancellationToken
    )
    {
        var centres = new double[views.Count];
        for (int i = 0; i < views.Count; i++)
        {
            (PictureMask figure, double turn) = views[i];
            (int left, _, int right, _) = figure.Bounds()!.Value;
            int earlier = -1;
            for (int j = 0; j < i && earlier < 0; j++)
                if (AreOpposite(turn, views[j].Turn))
                    earlier = j;
            if (earlier >= 0)
            {
                (int otherLeft, _, int otherRight, _) = views[earlier].Figure.Bounds()!.Value;
                double middle = (left + right + 1 + otherLeft + otherRight + 1) / 2.0;
                centres[i] =
                    BestSum(
                        views[earlier].Figure,
                        figure,
                        (int)Math.Round(middle),
                        ReachOf(figure, views[earlier].Figure),
                        cancellationToken
                    ) - centres[earlier];
            }
            else if (AreOpposite(turn, 0) || AreOpposite(turn, 180))
            {
                centres[i] = BestSum(figure, figure, left + right + 1, WidthOf(figure) / 2, cancellationToken) / 2.0;
            }
            else
            {
                centres[i] = (left + right + 1) / 2.0;
            }
        }

        return centres;
    }

    /// <summary>
    /// The figure of one view laid on the other's mirrored one, without what either does not compare. Beyond a picture only
    /// the place of the other one matters: elsewhere there is no figure.
    /// </summary>
    private static Overlap Mirrored(
        ReferenceSet references,
        ReferenceView view,
        ReferenceView other,
        int centreSum,
        CancellationToken cancellationToken
    ) =>
        Mirrored(
            view.Figure,
            other.Figure,
            centreSum,
            new NotCompared(references, view, centreSum - other.Width, 0, other.Width, other.Height, cancellationToken),
            new NotCompared(references, other, centreSum - view.Width, 0, view.Width, view.Height, cancellationToken),
            cancellationToken
        );

    /// <summary>
    /// The figure of one view laid on the other's mirrored one. <paramref name="centreSum"/> is the sum of the two middles.
    /// </summary>
    private static Overlap Mirrored(
        PictureMask figure,
        PictureMask other,
        int centreSum,
        NotCompared? leftOut,
        NotCompared? otherLeftOut,
        CancellationToken cancellationToken,
        int rowStep = 1
    )
    {
        long shared = 0;
        long joined = 0;
        long own = 0;
        long others = 0;
        int rows = Math.Max(figure.Height, other.Height);
        int from = Math.Min(0, centreSum - other.Width);
        int to = Math.Max(figure.Width, centreSum);
        for (int y = 0; y < rows; y += rowStep)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = from; x < to; x++)
            {
                int mirrored = centreSum - 1 - x;
                bool a = figure[x, y];
                bool b = other[mirrored, y];
                if (!(a || b))
                    continue;
                bool isLeftOut = leftOut is not null && leftOut[x, y];
                bool isLeftOutThere = otherLeftOut is not null && otherLeftOut[mirrored, y];
                if (isLeftOut || isLeftOutThere)
                {
                    own += a && !isLeftOut ? 1 : 0;
                    others += b && !isLeftOutThere ? 1 : 0;
                    continue;
                }

                joined++;
                if (a && b)
                    shared++;
            }
        }

        return new Overlap(shared, joined, own, others);
    }

    /// <summary>What two outlines share.</summary>
    /// <param name="Shared">The pixels of both, where neither view leaves anything out.</param>
    /// <param name="Joined">The pixels of either there.</param>
    /// <param name="Own">The first figure's pixels that only the other view leaves out.</param>
    /// <param name="Others">The other figure's pixels that only the first view leaves out.</param>
    private readonly record struct Overlap(long Shared, long Joined, long Own, long Others)
    {
        /// <summary>The shared area divided by the joined one, from 0 to 1.</summary>
        public double Share => Joined == 0 ? 0 : (double)Shared / Joined;

        /// <summary>
        /// The best mean of the two views, in percent. A model like one of the pictures, and like the other where the first
        /// does not look, has 100 % there; in the other view it loses the pixels not shared, out of all that view counts.
        /// </summary>
        public double Ceiling
        {
            get
            {
                long counted = Joined + Math.Max(Own, Others);
                return counted == 0 ? 50 : 100 - (50.0 * (Joined - Shared) / counted);
            }
        }
    }

    /// <summary>The sum of two middles, up to <paramref name="reach"/> from <paramref name="start"/>, with which the mirrored figures share the most.</summary>
    private static int BestSum(PictureMask figure, PictureMask other, int start, int reach, CancellationToken cancellationToken)
    {
        // A few hundred rows tell the middle as well as all of them do.
        int rowStep = Math.Max(1, figure.Height / 300);
        int best = start;
        double most = -1;
        for (int step = 0; step <= 2 * reach; step++)
        {
            // From the start outwards, so that of equal shares the nearest wins.
            int sum = start + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
            double share = Mirrored(figure, other, sum, null, null, cancellationToken, rowStep).Share;
            if (share > most)
                (most, best) = (share, sum);
        }

        return best;
    }

    /// <summary>How far the sum of two opposite views' middles is searched: far enough to lay either edge on the other's.</summary>
    private static int ReachOf(PictureMask figure, PictureMask other)
    {
        int width = WidthOf(figure);
        return Math.Clamp(width / 8, 4, 60) + (Math.Abs(width - WidthOf(other)) / 2);
    }

    private static int WidthOf(PictureMask figure)
    {
        (int left, _, int right, _) = figure.Bounds()!.Value;
        return right + 1 - left;
    }

    private static bool AreOpposite(double turn, double other)
    {
        double apart = Math.Abs(turn - other) % 360;
        return Math.Abs(apart - 180) < 1;
    }

    private static IEnumerable<string> Disagree(
        ReferenceSet references,
        PictureViewMeasures[] views,
        IReadOnlyList<OppositeViews> opposites,
        CancellationToken cancellationToken
    )
    {
        PictureViewMeasures first = views[0];
        double height = Math.Max(2, first.Height * HeightTolerance);
        foreach (PictureViewMeasures view in views.Skip(1))
        {
            int taller = view.Height - first.Height;
            if (Math.Abs(taller) > height)
                yield return Invariant(
                    $"{view.Name} is {Math.Abs(taller)} dots {(taller > 0 ? "taller" : "shorter")} than {first.Name} ({view.Height} against {first.Height})"
                );
            if (Math.Abs(view.Bottom - first.Bottom) > height)
                yield return Invariant($"{view.Name} ends at row {view.Bottom}, {first.Name} at row {first.Bottom}");
        }

        foreach (OppositeViews pair in opposites)
        {
            PictureViewMeasures view = views.First(v => v.Name == pair.View);
            PictureViewMeasures other = views.First(v => v.Name == pair.Other);
            int wider = other.Width - view.Width;
            if (Math.Abs(wider) > Math.Max(2, view.Width * WidthTolerance))
                yield return Invariant(
                    $"{other.Name} is {Math.Abs(wider)} dots {(wider > 0 ? "wider" : "narrower")} than {view.Name} ({other.Width} against {view.Width})"
                );
            if (pair.Share >= GoodShare)
                continue;
            yield return Invariant(
                $"{pair.View} and {pair.Other}, one mirrored, share only {pair.Share:0.0} %: no model passes {pair.Ceiling:0.0} % as the mean of the two"
            );

            ReferenceView a = references.Views.First(v => v.Name == pair.View);
            ReferenceView b = references.Views.First(v => v.Name == pair.Other);
            int sum = (int)Math.Round(a.Centre + b.Centre);
            int best = BestSum(a.Figure, b.Figure, sum, ReachOf(a.Figure, b.Figure), cancellationToken);
            double could = 100 * Mirrored(references, a, b, best, cancellationToken).Share;
            if (could > pair.Share + 0.5)
                yield return Invariant(
                    $"with the centre of {pair.Other} at {b.Centre + best - sum:0.#} instead of {b.Centre:0.#} they would share {could:0.0} %"
                );
        }
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static PictureViewMeasures Measure(ReferenceView view, CancellationToken cancellationToken)
    {
        PictureMask figure = view.Figure;
        (int left, int top, int right, int bottom) = figure.Bounds()!.Value;
        (PictureDirection direction, bool turned) = DirectionOf(view.Turn);
        var rows = new PictureRow[bottom + 1 - top];
        for (int y = top; y <= bottom; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows[y - top] = new PictureRow(y, Spans(figure.GetRow(y), view.Centre, turned));
        }

        return new PictureViewMeasures
        {
            Name = view.Name,
            Direction = direction,
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom,
            Rows = rows,
            Colours = PictureColours.Of(view, cancellationToken),
        };
    }

    /// <summary>
    /// Which way a view's columns run on the figure, and whether they run against it: seen from the back or from its right
    /// side, the figure's own left or its back lies to the left in the picture.
    /// </summary>
    internal static (PictureDirection Direction, bool Turned) DirectionOf(double turn)
    {
        double quarter = ((turn % 360) + 360) % 360 / 90;
        int side = (int)Math.Round(quarter) % 4;
        if (Math.Abs(quarter - Math.Round(quarter)) >= 0.02)
            return (PictureDirection.Across, false);
        return (side % 2 == 0 ? PictureDirection.OwnLeft : PictureDirection.Back, side >= 2);
    }

    private static PictureSpan[] Spans(ReadOnlySpan<byte> row, double centre, bool turned)
    {
        var spans = new List<PictureSpan>();
        for (int x = 0; x < row.Length; x++)
        {
            if (row[x] == 0)
                continue;
            int from = x;
            while (x < row.Length && row[x] != 0)
                x++;
            spans.Add(turned ? new PictureSpan(centre - x, centre - from) : new PictureSpan(from - centre, x - centre));
        }

        if (turned)
            spans.Reverse();
        return [.. spans];
    }
}

/// <summary>What is measured on one view.</summary>
[Experimental("DRMODEL001")]
public sealed record PictureViewMeasures
{
    /// <summary>The view's name.</summary>
    public required string Name { get; init; }

    /// <summary>Which way the numbers of <see cref="Rows"/> grow on the figure.</summary>
    public required PictureDirection Direction { get; init; }

    /// <summary>The figure's first column.</summary>
    public required int Left { get; init; }

    /// <summary>The figure's first row.</summary>
    public required int Top { get; init; }

    /// <summary>The figure's last column.</summary>
    public required int Right { get; init; }

    /// <summary>The figure's last row.</summary>
    public required int Bottom { get; init; }

    /// <summary>The figure's width in dots.</summary>
    public int Width => Right + 1 - Left;

    /// <summary>The figure's height in dots.</summary>
    public int Height => Bottom + 1 - Top;

    /// <summary>Where the figure lies in every row from <see cref="Top"/> to <see cref="Bottom"/>.</summary>
    public required IReadOnlyList<PictureRow> Rows { get; init; }

    /// <summary>The figure's main colours, the most frequent first.</summary>
    public required IReadOnlyList<PictureColour> Colours { get; init; }
}

/// <summary>Which way a measure across a picture grows on the figure.</summary>
[Experimental("DRMODEL001")]
public enum PictureDirection
{
    /// <summary>Towards the figure's own left: the x of a parts file.</summary>
    OwnLeft,

    /// <summary>Towards the figure's back: the y of a parts file.</summary>
    Back,

    /// <summary>To the right in the picture, which is no axis of the figure.</summary>
    Across,
}

/// <summary>Where the figure lies in one row of a picture.</summary>
/// <param name="Row">The row.</param>
/// <param name="Spans">The stretches it covers, in order.</param>
[Experimental("DRMODEL001")]
public sealed record PictureRow(int Row, IReadOnlyList<PictureSpan> Spans);

/// <summary>A stretch of a row, in dots from the figure's middle.</summary>
/// <param name="From">Where it begins.</param>
/// <param name="To">Where it ends, larger than <paramref name="From"/>.</param>
[Experimental("DRMODEL001")]
public readonly record struct PictureSpan(double From, double To);

/// <summary>Two views from opposite sides.</summary>
/// <param name="View">The one that comes first.</param>
/// <param name="Other">The one from the opposite side.</param>
/// <param name="Share">The shared area of the two outlines, one mirrored, divided by their joined area, in percent.</param>
/// <param name="Ceiling">The best mean of the two views any model can reach, in percent.</param>
[Experimental("DRMODEL001")]
public sealed record OppositeViews(string View, string Other, double Share, double Ceiling);
