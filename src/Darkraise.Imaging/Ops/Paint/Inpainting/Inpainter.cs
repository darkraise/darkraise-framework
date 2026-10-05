using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Ops.Paint.Inpainting;

/// <summary>Input to <see cref="Inpainter.Run"/>. <c>Rgba</c> is premultiplied, R, G, B, A, 0..1.</summary>
internal sealed record InpaintRequest(
    int Width,
    int Height,
    float[] Rgba,
    byte[] Hole,
    byte[] Available,
    InpaintOptions Options
);

/// <summary>
/// Fills a hole from its surroundings (doc 05 §Inpainting core): multi-scale PatchMatch (Barnes et al.
/// 2009) inside expectation-maximization rounds with weighted voting (Wexler, Shechtman and Irani 2007),
/// then a pull-push blend of the boundary error so brightness carries across the seam.
/// </summary>
internal static class Inpainter
{
    private const int RingPx = 4;
    private const int TargetHoleSide = 32;
    private const int BandRows = 64;

    private sealed class Level
    {
        public required int W;
        public required int H;
        public required float[] Image;
        public required byte[] Hole;
        public required byte[] Known;
        public byte[] Target = [];
        public bool[] Valid = [];
        public int[] ValidList = [];
        public int HoleCount;
        public int TargetCount;
        public int[] Nnf = [];
        public float[] Dist = [];
    }

    internal static ushort[] Run(
        InpaintRequest request,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress(0, "Analyzing"));
        var o = request.Options;
        int r = o.PatchSize / 2;
        var parallel = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = o.MaxDegreeOfParallelism ?? Environment.ProcessorCount,
        };

        var finest = new Level
        {
            W = request.Width,
            H = request.Height,
            Image = (float[])request.Rgba.Clone(),
            Hole = request.Hole,
            Known = new byte[request.Width * request.Height],
        };
        for (int i = 0; i < finest.Known.Length; i++)
            finest.Known[i] = (byte)(request.Available[i] == 1 && request.Hole[i] == 0 ? 1 : 0);
        Prepare(finest, r);
        if (finest.HoleCount == 0)
            return ToStraight16(request.Rgba, request.Hole, finest.Image);
        if (finest.ValidList.Length == 0)
            throw new InpaintException(
                InpaintErrorReason.NothingToSample,
                "There is nothing around the selection to fill it from. Shrink the selection or enlarge the sampling area."
            );

        var levels = new List<Level> { finest };
        while (true)
        {
            var cur = levels[^1];
            if (
                HoleSide(cur) <= TargetHoleSide
                || cur.W / 2 < o.PatchSize
                || cur.H / 2 < o.PatchSize
            )
                break;
            var next = Down(cur);
            Prepare(next, r);
            if (next.ValidList.Length < next.HoleCount)
                break;
            levels.Add(next);
        }

        double total = 0;
        for (int l = 0; l < levels.Count; l++)
            total += levels[l].TargetCount * (l == levels.Count - 1 ? 6 : 3);
        double done = 0;

        for (int l = levels.Count - 1; l >= 0; l--)
        {
            ct.ThrowIfCancellationRequested();
            var lv = levels[l];
            bool coarsest = l == levels.Count - 1;
            if (coarsest)
                SeedCoarsest(lv, o, l);
            else
                Upsample(levels[l + 1], lv, o, l);
            if (l == 0 && !coarsest)
            {
                // Seed the finest hole by copying through the upsampled field, not from the coarse
                // voted image: a first search against a blurred target locks in low-contrast sources.
                var seeded = Reconstruct(lv);
                for (int i = 0; i < lv.Hole.Length; i++)
                    if (lv.Hole[i] == 1)
                        Array.Copy(seeded, i * 4, lv.Image, i * 4, 4);
            }
            InitDistances(lv, r, parallel);

            int rounds = coarsest ? 6 : 3,
                iterations = coarsest ? 4 : 2;
            var voted = new float[lv.W * lv.H * 4];
            for (int round = 0; round < rounds; round++)
            {
                for (int it = 0; it < iterations; it++)
                    Search(lv, r, o, l, round * 16 + it, parallel);
                // Coarse levels vote, which settles structure. The finest level copies each pixel's
                // match instead: a voted estimate is blurred, and searching against a blurred target
                // picks the source patches nearest the mean, draining the texture's contrast.
                var update = l == 0 ? Reconstruct(lv) : VoteInto(lv, r, voted, parallel);
                for (int i = 0; i < lv.Hole.Length; i++)
                    if (lv.Hole[i] == 1)
                        Array.Copy(update, i * 4, lv.Image, i * 4, 4);
                // The field was scored against the image before this vote; rescore it against the new one.
                InitDistances(lv, r, parallel);
                done += lv.TargetCount;
                progress?.Report(
                    new OperationProgress(
                        done / total,
                        $"Level {levels.Count - l} of {levels.Count}"
                    )
                );
            }
        }

        ct.ThrowIfCancellationRequested();
        progress?.Report(new OperationProgress(1, "Blending"));
        var final = Reconstruct(finest);
        SeamBlend(finest, request.Rgba, final);
        return ToStraight16(request.Rgba, request.Hole, final);
    }

    // Target = hole dilated by the ring; Valid = centres whose whole patch is known.
    private static void Prepare(Level lv, int r)
    {
        int w = lv.W,
            h = lv.H;
        lv.Target = new byte[w * h];
        lv.HoleCount = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (lv.Hole[y * w + x] == 0)
                continue;
            lv.HoleCount++;
            for (int dy = -RingPx; dy <= RingPx; dy++)
            for (int dx = -RingPx; dx <= RingPx; dx++)
            {
                int xx = x + dx,
                    yy = y + dy;
                if (xx >= 0 && yy >= 0 && xx < w && yy < h)
                    lv.Target[yy * w + xx] = 1;
            }
        }
        int targets = 0;
        foreach (var t in lv.Target)
            targets += t;
        lv.TargetCount = targets;

        var integral = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            int row = 0;
            for (int x = 0; x < w; x++)
            {
                row += lv.Known[y * w + x];
                integral[(y + 1) * (w + 1) + x + 1] = integral[y * (w + 1) + x + 1] + row;
            }
        }
        int need = (2 * r + 1) * (2 * r + 1);
        lv.Valid = new bool[w * h];
        var list = new List<int>();
        for (int y = r; y < h - r; y++)
        for (int x = r; x < w - r; x++)
        {
            int x0 = x - r,
                y0 = y - r,
                x1 = x + r + 1,
                y1 = y + r + 1;
            int sum =
                integral[y1 * (w + 1) + x1]
                - integral[y0 * (w + 1) + x1]
                - integral[y1 * (w + 1) + x0]
                + integral[y0 * (w + 1) + x0];
            if (sum == need)
            {
                lv.Valid[y * w + x] = true;
                list.Add(y * w + x);
            }
        }
        lv.ValidList = [.. list];
    }

    private static int HoleSide(Level lv)
    {
        int minX = int.MaxValue,
            minY = int.MaxValue,
            maxX = -1,
            maxY = -1;
        for (int y = 0; y < lv.H; y++)
        for (int x = 0; x < lv.W; x++)
            if (lv.Hole[y * lv.W + x] == 1)
            {
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }
        return maxX < 0 ? 0 : Math.Max(maxX - minX + 1, maxY - minY + 1);
    }

    private static Level Down(Level f)
    {
        int w = (f.W + 1) / 2,
            h = (f.H + 1) / 2;
        var img = new float[w * h * 4];
        var hole = new byte[w * h];
        var known = new byte[w * h];
        Span<float> acc = stackalloc float[4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int n = 0;
            bool anyHole = false,
                allKnown = true;
            acc.Clear();
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                int fx = 2 * x + dx,
                    fy = 2 * y + dy;
                if (fx >= f.W || fy >= f.H)
                    continue;
                int fi = fy * f.W + fx;
                n++;
                anyHole |= f.Hole[fi] == 1;
                allKnown &= f.Known[fi] == 1;
                for (int c = 0; c < 4; c++)
                    acc[c] += f.Image[fi * 4 + c];
            }
            int ci = y * w + x;
            for (int c = 0; c < 4; c++)
                img[ci * 4 + c] = acc[c] / n;
            hole[ci] = (byte)(anyHole ? 1 : 0);
            known[ci] = (byte)(!anyHole && allKnown ? 1 : 0);
        }
        return new Level
        {
            W = w,
            H = h,
            Image = img,
            Hole = hole,
            Known = known,
        };
    }

    private static void SeedCoarsest(Level lv, InpaintOptions o, int level)
    {
        int n = lv.W * lv.H;
        var values = (float[])lv.Image.Clone();
        var weights = new float[n];
        for (int i = 0; i < n; i++)
            weights[i] = lv.Known[i];
        PullPush.Fill(values, weights, lv.W, lv.H, 4);
        for (int i = 0; i < n; i++)
            if (lv.Hole[i] == 1)
                Array.Copy(values, i * 4, lv.Image, i * 4, 4);

        lv.Nnf = new int[n];
        Array.Fill(lv.Nnf, -1);
        for (int i = 0; i < n; i++)
            if (lv.Target[i] == 1)
                lv.Nnf[i] = RandomValid(lv, o, i % lv.W, i / lv.W, level, 999);
    }

    private static void Upsample(Level c, Level f, InpaintOptions o, int level)
    {
        int n = f.W * f.H;
        for (int i = 0; i < n; i++)
        {
            if (f.Hole[i] == 0)
                continue;
            int x = i % f.W,
                y = i / f.W;
            int ci = Math.Min(y / 2, c.H - 1) * c.W + Math.Min(x / 2, c.W - 1);
            Array.Copy(c.Image, ci * 4, f.Image, i * 4, 4);
        }
        f.Nnf = new int[n];
        Array.Fill(f.Nnf, -1);
        for (int i = 0; i < n; i++)
        {
            if (f.Target[i] == 0)
                continue;
            int x = i % f.W,
                y = i / f.W;
            int ci = Math.Min(y / 2, c.H - 1) * c.W + Math.Min(x / 2, c.W - 1);
            int s = c.Nnf[ci];
            int candidate = -1;
            if (s >= 0)
            {
                int sx = 2 * (s % c.W) + (x & 1),
                    sy = 2 * (s / c.W) + (y & 1);
                if (sx < f.W && sy < f.H && f.Valid[sy * f.W + sx])
                    candidate = sy * f.W + sx;
            }
            f.Nnf[i] = candidate >= 0 ? candidate : RandomValid(f, o, x, y, level, 998);
        }
    }

    private static int RandomValid(Level lv, InpaintOptions o, int x, int y, int level, int salt) =>
        lv.ValidList[
            InpaintHash.Range(
                InpaintHash.Mix(o.Seed, x, y, level, salt, 0),
                0,
                lv.ValidList.Length - 1
            )
        ];

    private static void InitDistances(Level lv, int r, ParallelOptions parallel)
    {
        if (lv.Dist.Length != lv.W * lv.H)
            lv.Dist = new float[lv.W * lv.H];
        Parallel.For(
            0,
            lv.H,
            parallel,
            y =>
            {
                for (int x = 0; x < lv.W; x++)
                {
                    int i = y * lv.W + x;
                    if (lv.Target[i] == 1)
                        lv.Dist[i] = Distance(lv, r, x, y, lv.Nnf[i], float.MaxValue);
                }
            }
        );
    }

    private static float Distance(Level lv, int r, int tx, int ty, int source, float cap)
    {
        int sx = source % lv.W,
            sy = source / lv.W;
        float sum = 0;
        for (int dy = -r; dy <= r; dy++)
        {
            int y = ty + dy;
            if (y < 0 || y >= lv.H)
                continue;
            for (int dx = -r; dx <= r; dx++)
            {
                int x = tx + dx;
                if (x < 0 || x >= lv.W)
                    continue;
                int ti = y * lv.W + x;
                if (lv.Hole[ti] == 0 && lv.Known[ti] == 0)
                    continue; // outside the source: nothing to compare against
                int si = ((sy + dy) * lv.W + sx + dx) * 4;
                ti *= 4;
                for (int c = 0; c < 4; c++)
                {
                    float d = lv.Image[ti + c] - lv.Image[si + c];
                    sum += d * d;
                }
            }
            if (sum >= cap)
                return sum;
        }
        return sum;
    }

    // Bands of fixed height, never derived from the thread count: within a band propagation is
    // sequential; across a band edge it reads the field as it was when this iteration began.
    private static void Search(
        Level lv,
        int r,
        InpaintOptions o,
        int level,
        int iteration,
        ParallelOptions parallel
    )
    {
        var before = (int[])lv.Nnf.Clone();
        bool forward = (iteration & 1) == 0;
        int bands = (lv.H + BandRows - 1) / BandRows;
        Parallel.For(
            0,
            bands,
            parallel,
            b =>
            {
                int y0 = b * BandRows,
                    y1 = Math.Min(lv.H, y0 + BandRows);
                for (int k = 0; k < y1 - y0; k++)
                {
                    parallel.CancellationToken.ThrowIfCancellationRequested();
                    int y = forward ? y0 + k : y1 - 1 - k;
                    for (int j = 0; j < lv.W; j++)
                    {
                        int x = forward ? j : lv.W - 1 - j;
                        if (lv.Target[y * lv.W + x] == 0)
                            continue;
                        int step = forward ? -1 : 1;
                        Propagate(lv, r, x, y, x + step, y, step, 0, y0, y1, before);
                        Propagate(lv, r, x, y, x, y + step, 0, step, y0, y1, before);
                        RandomSearch(lv, r, o, x, y, level, iteration);
                    }
                }
            }
        );
    }

    private static void Propagate(
        Level lv,
        int r,
        int x,
        int y,
        int nx,
        int ny,
        int stepX,
        int stepY,
        int bandTop,
        int bandBottom,
        int[] before
    )
    {
        if (nx < 0 || ny < 0 || nx >= lv.W || ny >= lv.H)
            return;
        int ni = ny * lv.W + nx;
        int ns = ny >= bandTop && ny < bandBottom ? lv.Nnf[ni] : before[ni];
        if (ns < 0)
            return;
        int sx = ns % lv.W - stepX,
            sy = ns / lv.W - stepY;
        if (sx < 0 || sy < 0 || sx >= lv.W || sy >= lv.H || !lv.Valid[sy * lv.W + sx])
            return;
        Consider(lv, r, x, y, sy * lv.W + sx);
    }

    private static void RandomSearch(
        Level lv,
        int r,
        InpaintOptions o,
        int x,
        int y,
        int level,
        int iteration
    )
    {
        int i = y * lv.W + x;
        int k = 0;
        for (int radius = Math.Max(lv.W, lv.H); radius >= 1; radius /= 2, k++)
        {
            int best = lv.Nnf[i];
            ulong h = InpaintHash.Mix(o.Seed, x, y, level, iteration, k);
            int sx = best % lv.W + InpaintHash.Range(h, -radius, radius);
            int sy = best / lv.W + InpaintHash.Range(h * 0x9E3779B97F4A7C15UL, -radius, radius);
            if (sx < 0 || sy < 0 || sx >= lv.W || sy >= lv.H || !lv.Valid[sy * lv.W + sx])
                continue;
            Consider(lv, r, x, y, sy * lv.W + sx);
        }
    }

    private static void Consider(Level lv, int r, int x, int y, int candidate)
    {
        int i = y * lv.W + x;
        if (candidate == lv.Nnf[i])
            return;
        float d = Distance(lv, r, x, y, candidate, lv.Dist[i]);
        if (d < lv.Dist[i])
        {
            lv.Dist[i] = d;
            lv.Nnf[i] = candidate;
        }
    }

    private static float[] VoteInto(Level lv, int r, float[] output, ParallelOptions parallel)
    {
        Vote(lv, r, output, parallel);
        return output;
    }

    // Every target pixel becomes the weighted average of what the patches covering it propose.
    private static void Vote(Level lv, int r, float[] output, ParallelOptions parallel)
    {
        var dists = new List<float>(lv.TargetCount);
        for (int i = 0; i < lv.Target.Length; i++)
            if (lv.Target[i] == 1)
                dists.Add(lv.Dist[i]);
        dists.Sort();
        float sigma2 = MathF.Max(
            dists.Count == 0 ? 1e-6f : dists[(int)(dists.Count * 0.75)],
            1e-6f
        );

        Parallel.For(
            0,
            lv.H,
            parallel,
            y =>
            {
                Span<double> acc = stackalloc double[4];
                for (int x = 0; x < lv.W; x++)
                {
                    int p = y * lv.W + x;
                    if (lv.Target[p] == 0)
                        continue;
                    acc.Clear();
                    double wsum = 0;
                    for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int qx = x + dx,
                            qy = y + dy;
                        if (qx < 0 || qy < 0 || qx >= lv.W || qy >= lv.H)
                            continue;
                        int q = qy * lv.W + qx;
                        if (lv.Target[q] == 0 || lv.Nnf[q] < 0)
                            continue;
                        int src = (lv.Nnf[q] / lv.W - dy) * lv.W + (lv.Nnf[q] % lv.W - dx);
                        double w = Math.Exp(-lv.Dist[q] / (2 * sigma2));
                        wsum += w;
                        for (int c = 0; c < 4; c++)
                            acc[c] += w * lv.Image[src * 4 + c];
                    }
                    for (int c = 0; c < 4; c++)
                        output[p * 4 + c] = wsum > 0 ? (float)(acc[c] / wsum) : lv.Image[p * 4 + c];
                }
            }
        );
    }

    // The output copies each target pixel's own match rather than voting. Voting averages every patch
    // covering a pixel, which drives the rounds to converge but blurs a texture with no structure (the
    // noise scene came back at half its standard deviation); a copy keeps the texture's grain.
    private static float[] Reconstruct(Level lv)
    {
        var output = (float[])lv.Image.Clone();
        for (int p = 0; p < lv.Target.Length; p++)
            if (lv.Target[p] == 1 && lv.Nnf[p] >= 0)
                Array.Copy(lv.Image, lv.Nnf[p] * 4, output, p * 4, 4);
        return output;
    }

    // The ring's error (original minus synthesized) is interpolated into the hole and added back.
    private static void SeamBlend(Level lv, float[] original, float[] final)
    {
        int n = lv.W * lv.H;
        var err = new float[n * 4];
        var weights = new float[n];
        for (int i = 0; i < n; i++)
            if (lv.Target[i] == 1 && lv.Hole[i] == 0 && lv.Known[i] == 1)
            {
                weights[i] = 1f;
                for (int c = 0; c < 4; c++)
                    err[i * 4 + c] = original[i * 4 + c] - final[i * 4 + c];
            }
        RingSmoothing.LowPass(err, weights, lv.W, lv.H, 4, RingPx);
        PullPush.Fill(err, weights, lv.W, lv.H, 4);
        for (int i = 0; i < n; i++)
            if (lv.Hole[i] == 1)
            {
                float a = Math.Clamp(final[i * 4 + 3] + err[i * 4 + 3], 0f, 1f);
                final[i * 4 + 3] = a;
                for (int c = 0; c < 3; c++)
                    final[i * 4 + c] = Math.Clamp(final[i * 4 + c] + err[i * 4 + c], 0f, a);
            }
    }

    private static ushort[] ToStraight16(float[] original, byte[] hole, float[] synthesized)
    {
        var px = new ushort[original.Length];
        for (int i = 0; i < hole.Length; i++)
        {
            var src = hole[i] == 1 ? synthesized : original;
            float a = src[i * 4 + 3];
            px[i * 4 + 3] = To16(a);
            for (int c = 0; c < 3; c++)
                px[i * 4 + c] = a > 1e-6f ? To16(src[i * 4 + c] / a) : (ushort)0;
        }
        return px;
    }

    private static ushort To16(float v) =>
        (ushort)Math.Round(Math.Clamp(v, 0f, 1f) * 65535.0, MidpointRounding.AwayFromZero);
}
