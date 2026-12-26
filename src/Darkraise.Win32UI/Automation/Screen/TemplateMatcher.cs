using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>What one search did, counted so tests can see the pre-pass and early abandon at work.</summary>
internal sealed class MatchStats
{
    public int Preparations;

    /// <summary>The side of the pixel blocks compared first; 1 when every position is scored.</summary>
    public int BlockSide;

    /// <summary>The positions compared by the averages of those blocks.</summary>
    public long PrePassPositions;

    /// <summary>The positions compared by the averages of smaller blocks, by the level of <see cref="PixelBlocks"/>.</summary>
    public readonly long[] FinerPositions = new long[PixelBlocks.LargestLevel];

    /// <summary>The positions compared pixel by pixel, those abandoned on the way included.</summary>
    public long Candidates;
    public long Abandoned;
    public long RowsCompared;

    /// <summary>The pieces in which the positions left were sorted by their bounds.</summary>
    public int SortedPieces;

    /// <summary>Called whenever one of the counts of positions or pieces has grown.</summary>
    public Action? Counted;
}

/// <summary>
/// Scored template matching in pixel space. A position's score is 1 minus the mean per-channel absolute difference
/// over the template's opaque pixels, divided by 255.
/// </summary>
/// <remarks>
/// <para>The result is that of scoring every position. One is left out only where averages of pixel blocks prove that it
/// scores too low (<see cref="TemplateLayer"/>): blocks of 16x16, 8x8 or 4x4 pixels, the largest of which every copy
/// below still holds a few, then blocks of half that side, and so on down to 2x2. The haystack is averaged on one grid,
/// so the template is averaged from every offset it can have from that grid, and each position takes the copy that lines
/// up.</para>
/// <para>A template is prepared (its opaque pixels counted, its averages taken) for every search, because its pixels can
/// change between searches; only a template handed to <see cref="Freeze"/>, which nobody changes afterwards, keeps its
/// preparation. The averages of blocks smaller than the first ones are taken when a search needs them. A search checks its
/// arguments before its token, so an invalid one is reported even when the search is cancelled.</para>
/// </remarks>
internal static class TemplateMatcher
{
    // Fewer blocks than this say too little about a position to be worth comparing.
    const int FewestBlocks = 8;

    /// <summary>The keys sorted without a look at the token: a few milliseconds of work.</summary>
    internal const int SortedAtOnce = 1 << 16;

    // The layers by level, then by offsetY * block side + offsetX; level 0 is the template itself, the last level is
    // compared first.
    sealed class Prepared(int opaque, Lazy<TemplateLayer[]>[] layers)
    {
        public int Opaque => opaque;

        public Lazy<TemplateLayer[]>[] Layers => layers;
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
        if (Begin(haystack, template, minScore, stats, cancellationToken) is not { } search)
            return null;

        var best = search.End;
        var row = new List<ulong>();
        var later = new List<ulong>();
        for (var y = 0; y < search.PositionsY; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // From here on a position wins only with a smaller error than the best one, and a perfect match has none.
            var limit = (long)(best / search.Positions) - 1;
            if (limit < 0)
                break;
            row.Clear();
            search.AddRow(y, limit, row, cancellationToken);
            foreach (var key in row)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Most positions with a bound of 0 are copies, so they are scored at once: a perfect one ends the search.
                if (search.BoundsAreErrors || key < search.Positions)
                    Offer(key, bySmallerBlocks: true);
                else
                    later.Add(key);
            }
        }

        // The rest by their bounds: the score of the lowest rules most of them out. Where many are left, smaller blocks
        // bound them again, still row by row, because positions side by side read the same memory.
        for (var level = search.LargestLevel; later.Count > 0; level--)
        {
            var lowest = later.Min();
            Offer(lowest, bySmallerBlocks: false);
            later.RemoveAll(key => key == lowest || key > best);
            if (level <= 1 || !search.IsWorthAveraging(later.Count))
                break;
            search.Refine(later, level - 1, (long)((best - 1) / search.Positions), cancellationToken);
        }
        foreach (var key in search.Ascending(later, cancellationToken))
        {
            if (key > best)
                break;
            cancellationToken.ThrowIfCancellationRequested();
            Offer(key, bySmallerBlocks: false);
        }
        return best == search.End ? null : search.MatchOf(best);

        void Offer(ulong key, bool bySmallerBlocks)
        {
            if (key >= best)
                return;
            var position = key % search.Positions;
            // The largest error with which this position still comes before the best one.
            var error = search.ErrorAt(key, (long)((best - 1 - position) / search.Positions), bySmallerBlocks);
            if (error >= 0)
                best = search.Key(error, (int)position);
        }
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
        if (Begin(haystack, template, minScore, stats, cancellationToken) is not { } search)
            return [];

        var bounds = new List<ulong>();
        for (var y = 0; y < search.PositionsY; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            search.AddRow(y, search.LargestError, bounds, cancellationToken);
        }
        if (bounds.Count == 0)
            return [];

        var kept = new List<ImageMatch>();
        var overlapped = new bool[search.Positions];
        var scored = new PriorityQueue<ulong, ulong>();
        foreach (var bound in search.Ascending(bounds, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // No position still to be scored comes before its bound, so what is scored below this one is settled.
            KeepBelow(bound);
            var position = (int)(bound % search.Positions);
            if (overlapped[position])
                continue;
            var error = search.ErrorAt(bound, search.LargestError, bySmallerBlocks: true);
            if (error < 0)
                continue;
            var key = search.Key(error, position);
            scored.Enqueue(key, key);
        }
        KeepBelow(ulong.MaxValue);
        return kept;

        void KeepBelow(ulong bound)
        {
            while (scored.TryPeek(out var key, out _) && key < bound)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scored.Dequeue();
                if (overlapped[key % search.Positions])
                    continue;
                kept.Add(search.MatchOf(key));
                search.MarkOverlapped(key, overlapped);
            }
        }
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
        long error = 0;
        var opaque = 0;
        for (var i = 0; i < template.Pixels.Length; i++)
        {
            if ((template.Pixels[i] >> 24) == 0)
                continue;
            var (ty, tx) = Math.DivRem(i, template.Width);
            error += TemplateLayer.PixelDifference(haystack.Pixels[(y + ty) * haystack.Width + x + tx], template.Pixels[i]);
            opaque++;
        }
        return opaque == 0 ? 1 : Score(error, MaxError(opaque));
    }

    /// <summary>
    /// Throws for what no search accepts, before anything is captured: a <paramref name="minScore"/> outside [0, 1] or a
    /// template with no pixel whose alpha is above 0.
    /// </summary>
    internal static void Validate(ImageData template, double minScore)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (double.IsNaN(minScore) || minScore < 0 || minScore > 1)
            throw new ArgumentOutOfRangeException(nameof(minScore), minScore, "minScore must be between 0 and 1.");
        if ((s_frozen.TryGetValue(template, out var frozen) ? frozen.Opaque : CountOpaque(template)) == 0)
            throw new ArgumentException("The template has no pixel whose alpha is above 0.", nameof(template));
    }

    /// <summary>
    /// Prepares <paramref name="template"/> once for every later search; its pixels must not change afterwards. Without
    /// <paramref name="vectors"/> those searches compare pixel by pixel, as they do on a machine that has no SSE2.
    /// </summary>
    internal static void Freeze(ImageData template, bool vectors = true) =>
        s_frozen.AddOrUpdate(template, Prepare(template, vectors));

    internal static bool IsFrozen(ImageData template) => s_frozen.TryGetValue(template, out _);

    // The search both entry points run, or null for a template larger than the haystack.
    static Search? Begin(
        ImageData haystack,
        ImageData template,
        double minScore,
        MatchStats? stats,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(haystack);
        Validate(template, minScore);
        cancellationToken.ThrowIfCancellationRequested();
        if (template.Width > haystack.Width || template.Height > haystack.Height)
            return null;
        if (!s_frozen.TryGetValue(template, out var prepared))
        {
            prepared = Prepare(template, vectors: true);
            if (stats is not null)
                stats.Preparations++;
        }
        return new Search(haystack, template, prepared, minScore, stats);
    }

    static Prepared Prepare(ImageData template, bool vectors)
    {
        var opaque = CountOpaque(template);
        if (opaque == 0)
            return new Prepared(0, []);
        var sums = PixelBlocks.Sums(template);
        var pixels = new Lazy<TemplateLayer[]>(Copies(sums, template.Width, 0, vectors));
        var largest = 0;
        while (largest < PixelBlocks.LargestLevel && PixelBlocks.HasWhole(sums, template.Width, largest + 1, FewestBlocks))
            PixelBlocks.SumUp(sums, template.Width, ++largest);
        // 2x2 blocks only help larger ones: alone they cost more than they save.
        if (largest < 2)
            return new Prepared(opaque, [pixels]);
        var smaller = Enumerable
            .Range(1, largest - 1)
            .Select(level => new Lazy<TemplateLayer[]>(() => CopiesOf(template, level, vectors)));
        return new Prepared(opaque, [pixels, .. smaller, new(Copies(sums, template.Width, largest, vectors))]);
    }

    static TemplateLayer[] CopiesOf(ImageData template, int level, bool vectors)
    {
        var sums = PixelBlocks.Sums(template);
        for (var i = 1; i <= level; i++)
            PixelBlocks.SumUp(sums, template.Width, i);
        return Copies(sums, template.Width, level, vectors);
    }

    // The template averaged from every offset.
    static TemplateLayer[] Copies(ulong[] sums, int width, int level, bool vectors)
    {
        var block = 1 << level;
        var copies = new TemplateLayer[block * block];
        for (var i = 0; i < copies.Length; i++)
            copies[i] = new TemplateLayer(sums, width, level, i % block, i / block, vectors);
        return copies;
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

    // The largest error that reaches minScore, by the score's own arithmetic. The first guess is never too small.
    static long LargestError(double minScore, long maxError)
    {
        var error = Math.Min(maxError, (long)Math.Ceiling((1 - minScore) * maxError) + 1);
        while (Score(error, maxError) < minScore)
            error--;
        return error;
    }

    /// <summary>One haystack searched for one prepared template.</summary>
    /// <remarks>
    /// Positions are numbered row by row. A key is an error, or a bound no error is below, times the number of positions,
    /// plus the position: ascending keys run best first, then by row and column.
    /// </remarks>
    sealed class Search
    {
        readonly ImageData _haystack;
        readonly ImageData _template;
        readonly Lazy<TemplateLayer[]>[] _layers;
        readonly long _maxError;
        readonly MatchStats? _stats;

        // The haystack's averages by level, each taken when it is first needed, because that reads the whole haystack.
        readonly uint[]?[] _averages;
        long _comparedPixels;

        public Search(ImageData haystack, ImageData template, Prepared prepared, double minScore, MatchStats? stats)
        {
            _haystack = haystack;
            _template = template;
            _layers = prepared.Layers;
            _maxError = MaxError(prepared.Opaque);
            _stats = stats;
            _averages = new uint[]?[_layers.Length];
            PositionsX = haystack.Width - template.Width + 1;
            PositionsY = haystack.Height - template.Height + 1;
            Positions = (ulong)PositionsX * (ulong)PositionsY;
            LargestError = TemplateMatcher.LargestError(minScore, _maxError);
            // Overflows only for a haystack of hundreds of megapixels.
            End = checked(((ulong)LargestError + 1) * Positions);
            if (stats is not null)
                stats.BlockSide = 1 << LargestLevel;
        }

        public int PositionsX { get; }

        public int PositionsY { get; }

        public ulong Positions { get; }

        /// <summary>The error of a position that just reaches the minimum score.</summary>
        public long LargestError { get; }

        /// <summary>Above the key of every position that reaches the minimum score.</summary>
        public ulong End { get; }

        /// <summary>The level of the blocks <see cref="AddRow"/> compares.</summary>
        public int LargestLevel => _layers.Length - 1;

        /// <summary>The template has no averages, so <see cref="AddRow"/> compares its pixels.</summary>
        public bool BoundsAreErrors => LargestLevel == 0;

        public ulong Key(long error, int position) => (ulong)error * Positions + (ulong)position;

        public ImageMatch MatchOf(ulong key)
        {
            var (top, left) = Math.DivRem((int)(key % Positions), PositionsX);
            var rect = AutoRect.FromXYWH(left, top, _template.Width, _template.Height);
            return new ImageMatch(rect, Score((long)(key / Positions), _maxError));
        }

        /// <summary>
        /// Adds the bound's key for each position of row <paramref name="y"/>, except where the largest blocks prove an
        /// error above <paramref name="limit"/>.
        /// </summary>
        public void AddRow(int y, long limit, List<ulong> keys, CancellationToken cancellationToken)
        {
            var level = LargestLevel;
            var block = 1 << level;
            var averages = Averages(level);
            var stride = _haystack.Width >> level;
            // From this offset on the template's blocks lie on the haystack's.
            var offsetY = -y & (block - 1);
            var blockRow = ((y + offsetY) >> level) * stride;
            for (var offsetX = 0; offsetX < block; offsetX++)
            {
                var layer = _layers[level].Value[offsetY * block + offsetX];
                var allowance = layer.Allowance(limit);
                for (var x = -offsetX & (block - 1); x < PositionsX; x += block)
                {
                    // A row of averages takes a moment, but one of comparisons with a large template can take a second.
                    if (level == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    var at = blockRow + ((x + offsetX) >> level);
                    var difference = layer.Difference(averages, at, stride, allowance, out var rows);
                    if (level == 0)
                        CountCandidate(difference, rows);
                    if (difference >= 0)
                        keys.Add(Key(layer.Bound(difference), y * PositionsX + x));
                }
            }
            if (level > 0 && _stats is not null)
            {
                _stats.PrePassPositions += PositionsX;
                _stats.Counted?.Invoke();
            }
        }

        /// <summary>To score so many positions reads more pixels than to average the haystack.</summary>
        public bool IsWorthAveraging(int positions) => (long)positions * _template.Pixels.Length > _haystack.Pixels.Length;

        /// <summary>
        /// Replaces each key by that of its position's bound from the blocks of <paramref name="level"/>, and removes it
        /// where they prove an error above <paramref name="limit"/>.
        /// </summary>
        public void Refine(List<ulong> keys, int level, long limit, CancellationToken cancellationToken)
        {
            var kept = 0;
            foreach (var key in CollectionsMarshal.AsSpan(keys))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var position = (int)(key % Positions);
                var bound = BoundAt(level, position, limit, out _);
                if (bound >= 0)
                    keys[kept++] = Key(bound, position);
            }
            keys.RemoveRange(kept, keys.Count - kept);
        }

        /// <summary>
        /// The keys from the lowest up. They are sorted in pieces, which are merged as far as the caller goes on.
        /// </summary>
        public IEnumerable<ulong> Ascending(List<ulong> keys, CancellationToken cancellationToken)
        {
            var pieces = new PriorityQueue<int, ulong>();
            for (var start = 0; start < keys.Count; start += SortedAtOnce)
            {
                cancellationToken.ThrowIfCancellationRequested();
                keys.Sort(start, Math.Min(SortedAtOnce, keys.Count - start), null);
                pieces.Enqueue(start, keys[start]);
                if (_stats is not null)
                {
                    _stats.SortedPieces++;
                    _stats.Counted?.Invoke();
                }
            }
            while (pieces.TryPeek(out var next, out var key))
            {
                yield return key;
                next++;
                if (next % SortedAtOnce == 0 || next == keys.Count)
                    pieces.Dequeue();
                else
                    pieces.DequeueEnqueue(next, keys[next]);
            }
        }

        /// <summary>
        /// The error at the position of a key from <see cref="AddRow"/>, or -1 when it is above <paramref name="limit"/>,
        /// which <paramref name="bySmallerBlocks"/> may prove before the pixels are compared.
        /// </summary>
        public long ErrorAt(ulong key, long limit, bool bySmallerBlocks)
        {
            if (BoundsAreErrors)
                return (long)(key / Positions);
            var position = (int)(key % Positions);
            // They wait until as many pixels were compared as averaging the haystack reads.
            if (bySmallerBlocks && _comparedPixels > _haystack.Pixels.Length)
            {
                for (var level = LargestLevel - 1; level > 0; level--)
                {
                    if (BoundAt(level, position, limit, out _) < 0)
                        return -1;
                }
            }
            var error = BoundAt(0, position, limit, out var rows);
            _comparedPixels += (long)rows * _template.Width;
            CountCandidate(error, rows);
            return error;
        }

        /// <summary>Marks every position whose rect overlaps the one at the position of <paramref name="key"/>.</summary>
        public void MarkOverlapped(ulong key, bool[] overlapped)
        {
            var (top, left) = Math.DivRem((int)(key % Positions), PositionsX);
            var from = Math.Max(0, left - _template.Width + 1);
            var to = Math.Min(PositionsX, left + _template.Width);
            for (var y = Math.Max(0, top - _template.Height + 1); y < Math.Min(PositionsY, top + _template.Height); y++)
                overlapped.AsSpan(y * PositionsX + from, to - from).Fill(true);
        }

        uint[] Averages(int level) => level == 0 ? _haystack.Pixels : _averages[level] ??= PixelBlocks.Averages(_haystack, level);

        // The least error the blocks of a level prove, which at level 0 is the error, or -1 when it is above the limit.
        long BoundAt(int level, int position, long limit, out int rows)
        {
            var (y, x) = Math.DivRem(position, PositionsX);
            var block = 1 << level;
            var (offsetX, offsetY) = (-x & (block - 1), -y & (block - 1));
            var layer = _layers[level].Value[offsetY * block + offsetX];
            var stride = _haystack.Width >> level;
            var at = ((y + offsetY) >> level) * stride + ((x + offsetX) >> level);
            var difference = layer.Difference(Averages(level), at, stride, layer.Allowance(limit), out rows);
            if (level > 0 && _stats is not null)
            {
                _stats.FinerPositions[level]++;
                _stats.Counted?.Invoke();
            }
            return difference < 0 ? -1 : layer.Bound(difference);
        }

        void CountCandidate(long error, int rows)
        {
            if (_stats is null)
                return;
            _stats.Candidates++;
            _stats.RowsCompared += rows;
            if (error < 0)
                _stats.Abandoned++;
            _stats.Counted?.Invoke();
        }
    }
}
