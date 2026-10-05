using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>A spot-heal stroke: the path in document pixels, and the brush that drew it.</summary>
public sealed record SpotHealRequest(
    LayerId Target,
    IReadOnlyList<PointD> Path,
    double Radius,
    float Hardness,
    bool SampleAllLayers,
    InpaintOptions? Options = null
);

/// <summary>
/// Spot heal (FR-TOOL-08, doc 05 §Stroke tools): the stroke only collects the region. On commit, the
/// pixels the brush tip covers at least half, widened by one feather radius, are filled by the shared
/// <see cref="Inpainter"/> from a band of three brush radii around them. An active selection limits both
/// the area healed and the pixels sampled.
/// </summary>
public static class SpotHeal
{
    private const int BandRadii = 3;

    private static readonly InpaintText Text = new(
        Name: "Spot Healing",
        InDevelop: "Spot Healing works in the editor, not in Develop.",
        EmptyReason: InpaintErrorReason.OutsideSelection,
        Empty: "The spot is outside the selection, so there is nothing to heal.",
        TooLarge: "The stroke is too large to heal. Heal a smaller area, or use Content-Aware Fill.",
        NothingToSample: "There is nothing around the spot to heal it from.",
        Changed: "The picture changed while healing. Heal that spot again.",
        Gesture: "The picture was being edited while healing. Heal that spot again."
    );

    /// <summary>
    /// How far from the stroke's path a pixel is healed: where the brush tip's coverage falls to one half,
    /// plus one feather radius. A hard brush heals exactly its radius; a softer one reaches further,
    /// so the soft edge of a blemish is taken with it.
    /// </summary>
    public static double HealRadius(double radius, float hardness)
    {
        if (!(radius > 0) || double.IsInfinity(radius))
            throw new ArgumentOutOfRangeException(
                nameof(radius),
                radius,
                "Radius must be positive."
            );
        if (hardness is < 0f or > 1f || float.IsNaN(hardness))
            throw new ArgumentOutOfRangeException(
                nameof(hardness),
                hardness,
                "Hardness is 0 to 1."
            );
        float r = (float)radius;
        // Coverage falls monotonically with distance, so bisection finds where it crosses one half.
        float inside = 0f,
            outside = r + 0.5f;
        for (int i = 0; i < 40; i++)
        {
            float mid = (inside + outside) / 2f;
            if (DabTip.Analytic(mid, r, hardness) >= 0.5f)
                inside = mid;
            else
                outside = mid;
        }
        return inside + radius * (1.0 - hardness);
    }

    public static Task<CommandResult> RunAsync(
        Document document,
        SpotHealRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    ) => RunAsync(document, request, progress, afterCompute: null, ct);

    /// <summary>
    /// How far around the spot patches may come from: three brush radii (doc 05), and never less than
    /// two patches, so even a tiny spot has whole patches to sample.
    /// </summary>
    internal static int SampleBand(double radius, InpaintOptions options) =>
        Math.Max(2 * options.PatchSize, (int)Math.Ceiling(BandRadii * radius));

    internal static Task<CommandResult> RunAsync(
        Document document,
        SpotHealRequest request,
        IProgress<OperationProgress>? progress,
        Func<Task>? afterCompute,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Path);
        if (request.Path.Count == 0)
            throw new ArgumentException(
                "A spot-heal stroke needs at least one point.",
                nameof(request)
            );
        double heal = HealRadius(request.Radius, request.Hardness);
        var options = request.Options ?? new InpaintOptions();
        options = options with { SampleBandPx = SampleBand(request.Radius, options) };
        return InpaintOperation.RunAsync(
            document,
            new InpaintJob(
                request.Target,
                request.SampleAllLayers,
                1f,
                options,
                new StrokeRegion([.. request.Path], heal),
                Text
            ),
            progress,
            afterCompute,
            ct
        );
    }

    /// <summary>Every pixel whose centre lies within the heal radius of the path, inside the selection.</summary>
    internal sealed class StrokeRegion : IInpaintRegion
    {
        private readonly PointD[] _path;
        private readonly double _radius;
        private readonly RectI _reach;
        private RectI _area;
        private byte[]? _inside;

        public StrokeRegion(PointD[] path, double radius)
        {
            _path = path;
            _radius = radius;
            _reach = Reach(path, radius);
        }

        public bool MasksWrite => true;

        public RectI? HoleBounds(DocumentRevision revision)
        {
            var bounds = RectI.Intersect(
                _reach,
                new RectI(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height)
            );
            if (revision.Selection.Active.IsActive)
                bounds = RectI.Intersect(bounds, revision.Selection.Active.Bounds);
            // Only this much is ever rasterized: the reach of a large brush dragged off the canvas can be
            // far bigger than anything the operation's size cap lets through.
            _area = bounds;
            _inside = null;
            return bounds.IsEmpty ? null : bounds;
        }

        public bool IsHole(int x, int y, byte selection) => selection > 0 && InStroke(x, y);

        public bool CanSample(int x, int y, byte selection) => selection > 0;

        private bool InStroke(int x, int y)
        {
            if (!_area.Contains(new PointI(x, y)))
                return false;
            _inside ??= Rasterize(_area);
            return _inside[(y - _area.Y) * _area.Width + (x - _area.X)] == 1;
        }

        // Clamped to a range ints can hold, so a point thrown far off the canvas cannot overflow it.
        private static RectI Reach(PointD[] path, double radius)
        {
            const double Limit = 1 << 28;
            static int Clamp(double v) => (int)Math.Clamp(v, -Limit, Limit);
            int left = Clamp(Math.Floor(path.Min(p => p.X) - radius)),
                top = Clamp(Math.Floor(path.Min(p => p.Y) - radius)),
                right = Clamp(Math.Ceiling(path.Max(p => p.X) + radius) + 1),
                bottom = Clamp(Math.Ceiling(path.Max(p => p.Y) + radius) + 1);
            return new RectI(left, top, right - left, bottom - top);
        }

        // Built once, on first use, which is on the compute thread rather than the caller's. A capsule is
        // convex, so it meets a row of pixel centres in one interval; a row of the stroke is the union of
        // one interval per segment, which costs rows times segments however large the brush.
        private byte[] Rasterize(RectI area)
        {
            var inside = new byte[area.Width * area.Height];
            int segments = Math.Max(1, _path.Length - 1);
            var spans = new List<(double Lo, double Hi)>(segments);
            for (int y = area.Y; y < area.Bottom; y++)
            {
                double yc = y + 0.5;
                spans.Clear();
                for (int s = 0; s < segments; s++)
                    if (Span(_path[s], _path[Math.Min(s + 1, _path.Length - 1)], yc) is { } span)
                        spans.Add(span);
                if (spans.Count == 0)
                    continue;
                spans.Sort((p, q) => p.Lo.CompareTo(q.Lo));
                var row = inside.AsSpan((y - area.Y) * area.Width, area.Width);
                double lo = spans[0].Lo,
                    hi = spans[0].Hi;
                foreach (var (l, h) in spans)
                {
                    if (l > hi)
                    {
                        Fill(row, area.X, lo, hi);
                        lo = l;
                    }
                    hi = Math.Max(hi, h);
                }
                Fill(row, area.X, lo, hi);
            }
            return inside;
        }

        // Pixels whose centre x + 0.5 lies in [lo, hi].
        private static void Fill(Span<byte> row, int x0, double lo, double hi)
        {
            int from = (int)Math.Max(0, Math.Ceiling(Math.Max(lo - 0.5 - x0, -1))),
                to = (int)Math.Min(row.Length - 1, Math.Floor(Math.Min(hi - 0.5 - x0, row.Length)));
            if (from <= to)
                row[from..(to + 1)].Fill(1);
        }

        // Where the horizontal line at y meets the capsule of this segment: the discs at both ends and the
        // band between them, whose union is one interval because the capsule is convex.
        private (double Lo, double Hi)? Span(PointD a, PointD b, double y)
        {
            double lo = double.PositiveInfinity,
                hi = double.NegativeInfinity;
            void Add(double l, double h)
            {
                if (l > h)
                    return;
                lo = Math.Min(lo, l);
                hi = Math.Max(hi, h);
            }
            void Disc(PointD c)
            {
                double dy = y - c.Y,
                    k = _radius * _radius - dy * dy;
                if (k >= 0)
                    Add(c.X - Math.Sqrt(k), c.X + Math.Sqrt(k));
            }
            Disc(a);
            Disc(b);
            double dx = b.X - a.X,
                dyS = b.Y - a.Y,
                len2 = dx * dx + dyS * dyS;
            if (len2 > 0)
            {
                // Along the segment, t(x) = (x − a.X)·dx/len² + (y − a.Y)·dy/len² must lie in [0, 1];
                // across it, the signed distance (−(x − a.X)·dy + (y − a.Y)·dx)/len must lie in [−r, r].
                double len = Math.Sqrt(len2);
                double from = double.NegativeInfinity,
                    to = double.PositiveInfinity;
                bool any =
                    Within(dx / len2, ((y - a.Y) * dyS - a.X * dx) / len2, 0, 1, ref from, ref to)
                    && Within(
                        -dyS / len,
                        (a.X * dyS + (y - a.Y) * dx) / len,
                        -_radius,
                        _radius,
                        ref from,
                        ref to
                    );
                if (any)
                    Add(from, to);
            }
            return lo <= hi ? (lo, hi) : null;
        }

        // Narrows [from, to] to the x for which c·x + e lies in [min, max].
        private static bool Within(
            double c,
            double e,
            double min,
            double max,
            ref double from,
            ref double to
        )
        {
            if (Math.Abs(c) < 1e-12)
                return e >= min && e <= max;
            double p = (min - e) / c,
                q = (max - e) / c;
            from = Math.Max(from, Math.Min(p, q));
            to = Math.Min(to, Math.Max(p, q));
            return from <= to;
        }
    }
}
