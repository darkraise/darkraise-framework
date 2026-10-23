using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>What one search did, counted so tests can see the pre-pass and early abandon at work.</summary>
internal sealed class MatchStats
{
    public int Preparations;
    public long PrePassPositions;
    public long Candidates;
    public long Abandoned;
    public long RowsCompared;
}

/// <summary>
/// Scored template matching in pixel space. A position's score is 1 minus the mean per-channel absolute difference
/// over the template's opaque pixels, divided by 255.
/// </summary>
/// <remarks>
/// A half-size pre-pass keeps every position whose 2x2-averaged score reaches <c>minScore - 0.05</c>, and only those
/// are scored exactly: a heuristic, not an exhaustive guarantee. The template is halved from each of its four 1-pixel
/// offsets, so at every position some half-size copy lines up with the haystack's 2x2 blocks. A template is prepared
/// (its opaque pixels counted, its half-size copy made) for every search, because its pixels can change between
/// searches; only a template handed to <see cref="Freeze"/>, which nobody changes afterwards, keeps its preparation.
/// A search checks its arguments before its token, so an invalid one is reported even when the search is cancelled.
/// </remarks>
internal static class TemplateMatcher
{
    internal const double PrePassMargin = 0.05;
    internal const int PrePassMinimumSide = 8;

    sealed class Prepared(int opaque, HalfTemplate[]? halves)
    {
        public int Opaque => opaque;

        public HalfTemplate[]? Halves => halves;
    }

    sealed class HalfTemplate(int offsetX, int offsetY, ImageData image, int opaque)
    {
        public int OffsetX => offsetX;

        public int OffsetY => offsetY;

        public ImageData Image => image;

        public int Opaque => opaque;
    }

    static readonly ConditionalWeakTable<ImageData, Prepared> s_frozen = new();

    /// <summary>The best position at or above <paramref name="minScore"/>, in haystack pixels, or null.</summary>
    internal static ImageMatch? Match(
        ImageData haystack,
        ImageData template,
        double minScore,
        CancellationToken cancellationToken
    ) => Match(haystack, template, minScore, null, cancellationToken);

    internal static ImageMatch? Match(
        ImageData haystack,
        ImageData template,
        double minScore,
        MatchStats? stats,
        CancellationToken cancellationToken
    )
    {
        var prepared = Prepare(haystack, template, minScore, stats);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Fits(haystack, template))
            return null;

        var candidates = Candidates(haystack, template, prepared, minScore, stats, cancellationToken);
        var maxError = MaxError(prepared.Opaque);
        var limit = ErrorLimit(minScore, maxError);
        var positionsX = haystack.Width - template.Width + 1;
        var best = -1.0;
        var bestX = 0;
        var bestY = 0;
        for (var y = 0; y <= haystack.Height - template.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < positionsX; x++)
            {
                if (candidates is not null && !candidates[y * positionsX + x])
                    continue;
                var error = ErrorAt(haystack, template, x, y, limit, out var rows);
                Count(stats, rows, error);
                if (error < 0)
                    continue;
                var score = Score(error, maxError);
                if (score >= minScore && score > best)
                {
                    best = score;
                    bestX = x;
                    bestY = y;
                    limit = ErrorLimit(best, maxError);
                }
            }
        }
        return best < 0 ? null : new ImageMatch(AutoRect.FromXYWH(bestX, bestY, template.Width, template.Height), best);
    }

    /// <summary>Every position at or above <paramref name="minScore"/>, best first, none overlapping a better one.</summary>
    internal static IReadOnlyList<ImageMatch> MatchAll(
        ImageData haystack,
        ImageData template,
        double minScore,
        CancellationToken cancellationToken
    ) => MatchAll(haystack, template, minScore, null, cancellationToken);

    internal static IReadOnlyList<ImageMatch> MatchAll(
        ImageData haystack,
        ImageData template,
        double minScore,
        MatchStats? stats,
        CancellationToken cancellationToken
    )
    {
        var prepared = Prepare(haystack, template, minScore, stats);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Fits(haystack, template))
            return [];

        var candidates = Candidates(haystack, template, prepared, minScore, stats, cancellationToken);
        var maxError = MaxError(prepared.Opaque);
        var limit = ErrorLimit(minScore, maxError);
        var positionsX = haystack.Width - template.Width + 1;
        var positions = (ulong)positionsX * (ulong)(haystack.Height - template.Height + 1);
        // One 8-byte key per position that reaches minScore, error * positions + index, so ascending keys run best
        // first, then by row and column. A kept error is at most limit, so every key is below (limit + 1) * positions,
        // which overflows only for a haystack of hundreds of megapixels.
        _ = checked(((ulong)limit + 1) * positions);
        var found = new List<ulong>();
        for (var y = 0; y <= haystack.Height - template.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < positionsX; x++)
            {
                if (candidates is not null && !candidates[y * positionsX + x])
                    continue;
                var error = ErrorAt(haystack, template, x, y, limit, out var rows);
                Count(stats, rows, error);
                if (error >= 0 && Score(error, maxError) >= minScore)
                    found.Add((ulong)error * positions + (ulong)(y * positionsX + x));
            }
        }

        found.Sort();
        var kept = new List<ImageMatch>();
        var buckets = new Dictionary<(int, int), List<AutoRect>>();
        foreach (var key in found)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (top, left) = Math.DivRem((int)(key % positions), positionsX);
            var rect = AutoRect.FromXYWH(left, top, template.Width, template.Height);
            var bucketX = left / template.Width;
            var bucketY = top / template.Height;
            if (Overlaps(buckets, rect, bucketX, bucketY))
                continue;
            if (!buckets.TryGetValue((bucketX, bucketY), out var bucket))
                buckets[(bucketX, bucketY)] = bucket = [];
            bucket.Add(rect);
            kept.Add(new ImageMatch(rect, Score((long)(key / positions), maxError)));
        }
        return kept;
    }

    /// <summary>The score of <paramref name="template"/> at (<paramref name="x"/>, <paramref name="y"/>); 1 when it has no opaque pixel.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The template does not lie wholly inside the haystack there.</exception>
    internal static double ScoreAt(ImageData haystack, ImageData template, int x, int y)
    {
        if (x < 0 || y < 0 || x > haystack.Width - template.Width || y > haystack.Height - template.Height)
            throw new ArgumentOutOfRangeException(
                nameof(x),
                $"A {template.Width}x{template.Height} template at ({x}, {y}) leaves the {haystack.Width}x{haystack.Height} haystack."
            );
        var opaque = CountOpaque(template);
        return opaque == 0 ? 1 : Score(ErrorAt(haystack, template, x, y, long.MaxValue, out _), MaxError(opaque));
    }

    /// <summary>
    /// Throws for what no search accepts, before anything is captured: a <paramref name="minScore"/> outside [0, 1] or a
    /// template with no pixel whose alpha is above 0.
    /// </summary>
    internal static void Validate(ImageData template, double minScore)
    {
        ArgumentNullException.ThrowIfNull(template);
        Check(template, minScore, s_frozen.TryGetValue(template, out var frozen) ? frozen.Opaque : CountOpaque(template));
    }

    /// <summary>Prepares <paramref name="template"/> once for every later search; its pixels must not change afterwards.</summary>
    internal static void Freeze(ImageData template) => s_frozen.AddOrUpdate(template, PrepareTemplate(template));

    internal static bool IsFrozen(ImageData template) => s_frozen.TryGetValue(template, out _);

    static void Count(MatchStats? stats, int rows, long error)
    {
        if (stats is null)
            return;
        stats.Candidates++;
        stats.RowsCompared += rows;
        if (error < 0)
            stats.Abandoned++;
    }

    // A kept rect is template-sized, so one that overlaps lies in the 3x3 template-sized buckets around this one.
    static bool Overlaps(Dictionary<(int, int), List<AutoRect>> buckets, AutoRect rect, int bucketX, int bucketY)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (!buckets.TryGetValue((bucketX + dx, bucketY + dy), out var bucket))
                    continue;
                foreach (var other in bucket)
                {
                    if (other.IntersectsWith(rect))
                        return true;
                }
            }
        }
        return false;
    }

    static Prepared Prepare(ImageData haystack, ImageData template, double minScore, MatchStats? stats)
    {
        ArgumentNullException.ThrowIfNull(haystack);
        ArgumentNullException.ThrowIfNull(template);
        if (!s_frozen.TryGetValue(template, out var prepared))
        {
            prepared = PrepareTemplate(template);
            if (stats is not null)
                stats.Preparations++;
        }
        Check(template, minScore, prepared.Opaque);
        return prepared;
    }

    static void Check(ImageData template, double minScore, int opaque)
    {
        if (double.IsNaN(minScore) || minScore < 0 || minScore > 1)
            throw new ArgumentOutOfRangeException(nameof(minScore), minScore, "minScore must be between 0 and 1.");
        if (opaque == 0)
            throw new ArgumentException("The template has no pixel whose alpha is above 0.", nameof(template));
    }

    static Prepared PrepareTemplate(ImageData template)
    {
        var opaque = CountOpaque(template);
        if (template.Width < PrePassMinimumSide || template.Height < PrePassMinimumSide)
            return new Prepared(opaque, null);
        var halves = new HalfTemplate[4];
        for (var i = 0; i < halves.Length; i++)
        {
            var (offsetX, offsetY) = (i & 1, i >> 1);
            var half = Halve(template, offsetX, offsetY, opaqueBlocksOnly: true);
            var halfOpaque = CountOpaque(half);
            if (halfOpaque == 0)
                return new Prepared(opaque, null);
            halves[i] = new HalfTemplate(offsetX, offsetY, half, halfOpaque);
        }
        return new Prepared(opaque, halves);
    }

    static bool Fits(ImageData haystack, ImageData template) =>
        template.Width <= haystack.Width && template.Height <= haystack.Height;

    // The positions the full-size pass scores, or null for every position.
    static bool[]? Candidates(
        ImageData haystack,
        ImageData template,
        Prepared prepared,
        double minScore,
        MatchStats? stats,
        CancellationToken cancellationToken
    )
    {
        if (prepared.Halves is null)
            return null;
        var halfHaystack = Halve(haystack, 0, 0, opaqueBlocksOnly: false);

        var positionsX = haystack.Width - template.Width + 1;
        var positionsY = haystack.Height - template.Height + 1;
        var candidates = new bool[positionsX * positionsY];
        foreach (var half in prepared.Halves)
        {
            var limit = ErrorLimit(Math.Max(0, minScore - PrePassMargin), MaxError(half.Opaque));
            // At (x, y) the half copy's blocks start on haystack pixel (x + OffsetX, y + OffsetY), which is even.
            for (var y = half.OffsetY; y < positionsY; y += 2)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = half.OffsetX; x < positionsX; x += 2)
                {
                    if (stats is not null)
                        stats.PrePassPositions++;
                    if (ErrorAt(halfHaystack, half.Image, (x + half.OffsetX) / 2, (y + half.OffsetY) / 2, limit, out _) >= 0)
                        candidates[y * positionsX + x] = true;
                }
            }
        }
        return candidates;
    }

    // 2x2 averages from (offsetX, offsetY); a leftover last row and column are dropped. A template block is opaque when
    // any of its pixels is and averages only those; a haystack block averages all four.
    static ImageData Halve(ImageData image, int offsetX, int offsetY, bool opaqueBlocksOnly)
    {
        var width = (image.Width - offsetX) / 2;
        var height = (image.Height - offsetY) / 2;
        var source = image.Pixels;
        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                int r = 0,
                    g = 0,
                    b = 0,
                    count = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var p = source[(offsetY + 2 * y + dy) * image.Width + offsetX + 2 * x + dx];
                        if (opaqueBlocksOnly && (p >> 24) == 0)
                            continue;
                        r += (int)((p >> 16) & 0xFF);
                        g += (int)((p >> 8) & 0xFF);
                        b += (int)(p & 0xFF);
                        count++;
                    }
                }
                pixels[y * width + x] =
                    count == 0
                        ? 0u
                        : 0xFF000000u
                            | ((uint)((r + count / 2) / count) << 16)
                            | ((uint)((g + count / 2) / count) << 8)
                            | (uint)((b + count / 2) / count);
            }
        }
        return new ImageData(pixels, width, height);
    }

    // The summed per-channel difference over the template's opaque pixels, or -1 once a row ends above the limit;
    // rows counts the template rows compared.
    static long ErrorAt(ImageData haystack, ImageData template, int x, int y, long limit, out int rows)
    {
        var hay = haystack.Pixels;
        var tpl = template.Pixels;
        long error = 0;
        rows = 0;
        for (var ty = 0; ty < template.Height; ty++)
        {
            var hayRow = (y + ty) * haystack.Width + x;
            var tplRow = ty * template.Width;
            for (var tx = 0; tx < template.Width; tx++)
            {
                var t = tpl[tplRow + tx];
                if ((t >> 24) == 0)
                    continue;
                var h = hay[hayRow + tx];
                error +=
                    Math.Abs((int)((h >> 16) & 0xFF) - (int)((t >> 16) & 0xFF))
                    + Math.Abs((int)((h >> 8) & 0xFF) - (int)((t >> 8) & 0xFF))
                    + Math.Abs((int)(h & 0xFF) - (int)(t & 0xFF));
            }
            rows++;
            if (error > limit)
                return -1;
        }
        return error;
    }

    static int CountOpaque(ImageData image)
    {
        var count = 0;
        foreach (var p in image.Pixels)
        {
            if ((p >> 24) != 0)
                count++;
        }
        return count;
    }

    static long MaxError(int opaque) => 3L * 255 * opaque;

    static double Score(long error, long maxError) => 1 - (double)error / maxError;

    // One above the largest error that can still reach the threshold, so rounding never abandons a position that would.
    static long ErrorLimit(double threshold, long maxError) => (long)Math.Ceiling((1 - threshold) * maxError) + 1;
}
