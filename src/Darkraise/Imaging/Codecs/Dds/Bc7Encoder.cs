using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Dds;

// A BC7 block encoder. A block is 16 RGBA pixels, row-major, 64 bytes. It writes mode 6 (one subset, 7.7.7.7 bits and
// a parity bit per endpoint, 4-bit indices) for every block, and above the fast quality also tries, for opaque blocks,
// the two-subset modes 1 (6.6.6 bits, a parity bit per subset, 3-bit indices) and 3 (7.7.7 bits, a parity bit per
// endpoint, 2-bit indices) on the partitions that fit the block best, and for blocks with alpha mode 5 (7.7.7 colour
// and 8-bit alpha, each with 2-bit indices of its own). Every candidate is scored with the interpolation Bptc.DecodeBc7 uses, so
// the error minimised is the error decoded.
internal static class Bc7Encoder
{
    private const int FirstTwoSubsetError = 64;

    public static void Encode(ReadOnlySpan<byte> block, Span<byte> target, DdsQuality quality)
    {
        bool opaque = true;
        for (int i = 3; i < 64; i += 4)
            opaque &= block[i] == 255;

        int iterations = quality switch
        {
            DdsQuality.Fast => 1,
            DdsQuality.Normal => 3,
            _ => 6,
        };
        bool thorough = quality == DdsQuality.Slow;
        int best = EncodeMode6(block, opaque, iterations, thorough, target);
        if (quality == DdsQuality.Fast || best < (thorough ? 8 : FirstTwoSubsetError))
            return;

        Span<byte> trial = stackalloc byte[16];
        if (!opaque)
        {
            // Alpha that does not follow the colour: mode 5 fits it on a line of its own.
            if (EncodeMode5(block, iterations, thorough, trial) < best)
                trial.CopyTo(target);
            return;
        }

        int candidates = thorough ? 8 : 3;
        Span<int> partitions = stackalloc int[candidates];
        RankPartitions(block, partitions);
        foreach (int partition in partitions)
        {
            int error = EncodeTwoSubsets(block, 1, partition, iterations, thorough, trial);
            if (error < best)
            {
                best = error;
                trial.CopyTo(target);
            }
            if (!thorough)
                continue;
            error = EncodeTwoSubsets(block, 3, partition, iterations, thorough, trial);
            if (error < best)
            {
                best = error;
                trial.CopyTo(target);
            }
        }
    }

    // ---------------------------------------------------------------- modes

    private static ReadOnlySpan<byte> AllPositions => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    private static int EncodeMode6(ReadOnlySpan<byte> block, bool opaque, int iterations, bool thorough, Span<byte> target)
    {
        Span<int> low = stackalloc int[4];
        Span<int> high = stackalloc int[4];
        Span<byte> indices = stackalloc byte[16];
        // An opaque block keeps both parity bits set: alpha 255 is odd, and nothing else decodes as fully opaque.
        int error = FitSubset(
            block,
            AllPositions,
            0,
            4,
            8,
            opaque ? ParityBits.Set : ParityBits.PerEndpoint,
            Bptc.Weights4,
            iterations,
            thorough,
            low,
            high,
            indices
        );
        if (indices[0] >= 8)
            Flip(AllPositions, 15, low, high, indices);

        var bits = new BitWriter();
        bits.Write(1 << 6, 7);
        for (int c = 0; c < 4; c++)
        {
            bits.Write(low[c] >> 1, 7);
            bits.Write(high[c] >> 1, 7);
        }
        bits.Write(low[0] & 1, 1);
        bits.Write(high[0] & 1, 1);
        for (int i = 0; i < 16; i++)
            bits.Write(indices[i], i == 0 ? 3 : 4);
        bits.Store(target);
        return error;
    }

    // Mode 5: 7.7.7 colour and 8-bit alpha endpoints with no parity bits, and a 2-bit index for each of the two.
    private static int EncodeMode5(ReadOnlySpan<byte> block, int iterations, bool thorough, Span<byte> target)
    {
        Span<int> low = stackalloc int[4];
        Span<int> high = stackalloc int[4];
        Span<int> alphaLow = stackalloc int[4];
        Span<int> alphaHigh = stackalloc int[4];
        Span<byte> indices = stackalloc byte[16];
        Span<byte> alphaIndices = stackalloc byte[16];
        ReadOnlySpan<byte> weights = Bptc.Weights2;
        int error = FitSubset(block, AllPositions, 0, 3, 7, ParityBits.None, weights, iterations, thorough, low, high, indices);
        error += FitSubset(
            block,
            AllPositions,
            3,
            1,
            8,
            ParityBits.None,
            weights,
            iterations,
            thorough,
            alphaLow,
            alphaHigh,
            alphaIndices
        );
        if (indices[0] >= 2)
            Flip(AllPositions, 3, low, high, indices);
        if (alphaIndices[0] >= 2)
            Flip(AllPositions, 3, alphaLow, alphaHigh, alphaIndices);

        var bits = new BitWriter();
        bits.Write(1 << 5, 6);
        // No rotation: alpha stays the channel with its own indices.
        bits.Write(0, 2);
        for (int c = 0; c < 3; c++)
        {
            bits.Write(low[c], 7);
            bits.Write(high[c], 7);
        }
        bits.Write(alphaLow[0], 8);
        bits.Write(alphaHigh[0], 8);
        for (int i = 0; i < 16; i++)
            bits.Write(indices[i], i == 0 ? 1 : 2);
        for (int i = 0; i < 16; i++)
            bits.Write(alphaIndices[i], i == 0 ? 1 : 2);
        bits.Store(target);
        return error;
    }

    private static int EncodeTwoSubsets(
        ReadOnlySpan<byte> block,
        int mode,
        int partition,
        int iterations,
        bool thorough,
        Span<byte> target
    )
    {
        ReadOnlySpan<byte> table = Bptc.TwoSubsets.Slice(partition * 16, 16);
        Span<byte> positions = stackalloc byte[16];
        Span<int> counts = stackalloc int[2];
        Span<int> anchors = stackalloc int[2];
        // Subset 0's pixels fill from the front and subset 1's from the back.
        int back;
        for (int i = 0; i < 16; i++)
        {
            if ((table[i] & 3) == 0)
                positions[counts[0]++] = (byte)i;
            else
                counts[1]++;
        }
        back = counts[0];
        for (int i = 0; i < 16; i++)
        {
            if ((table[i] & 3) == 0)
                continue;
            positions[back++] = (byte)i;
            if ((table[i] & 0x80) != 0)
                anchors[1] = i;
        }

        int width = mode == 1 ? 7 : 8;
        int indexBits = mode == 1 ? 3 : 2;
        ReadOnlySpan<byte> weights = mode == 1 ? Bptc.Weights3 : Bptc.Weights2;
        ParityBits parity = mode == 1 ? ParityBits.Shared : ParityBits.PerEndpoint;
        Span<int> low = stackalloc int[8];
        Span<int> high = stackalloc int[8];
        Span<byte> indices = stackalloc byte[16];
        int total = 0;
        for (int subset = 0; subset < 2; subset++)
        {
            ReadOnlySpan<byte> members = positions.Slice(subset == 0 ? 0 : counts[0], counts[subset]);
            Span<int> subsetLow = low.Slice(subset * 4, 4);
            Span<int> subsetHigh = high.Slice(subset * 4, 4);
            total += FitSubset(
                block,
                members,
                0,
                3,
                width,
                parity,
                weights,
                iterations,
                thorough,
                subsetLow,
                subsetHigh,
                indices
            );
            if (indices[anchors[subset]] >= 1 << (indexBits - 1))
                Flip(members, (1 << indexBits) - 1, subsetLow, subsetHigh, indices);
        }

        var bits = new BitWriter();
        bits.Write(1 << mode, mode + 1);
        bits.Write(partition, 6);
        for (int c = 0; c < 3; c++)
        {
            for (int subset = 0; subset < 2; subset++)
            {
                bits.Write(low[(subset * 4) + c] >> 1, width - 1);
                bits.Write(high[(subset * 4) + c] >> 1, width - 1);
            }
        }
        if (mode == 1)
        {
            bits.Write(low[0] & 1, 1);
            bits.Write(low[4] & 1, 1);
        }
        else
        {
            bits.Write(low[0] & 1, 1);
            bits.Write(high[0] & 1, 1);
            bits.Write(low[4] & 1, 1);
            bits.Write(high[4] & 1, 1);
        }
        for (int i = 0; i < 16; i++)
            bits.Write(indices[i], (table[i] & 0x80) != 0 ? indexBits - 1 : indexBits);
        bits.Store(target);
        return total;
    }

    // Swaps a subset's endpoints and mirrors its indices, which decodes the same and clears the anchor's top bit.
    private static void Flip(ReadOnlySpan<byte> members, int top, Span<int> low, Span<int> high, Span<byte> indices)
    {
        for (int c = 0; c < 4; c++)
            (low[c], high[c]) = (high[c], low[c]);
        foreach (byte position in members)
            indices[position] = (byte)(top - indices[position]);
    }

    // ---------------------------------------------------------------- partitions

    // The partitions whose two subsets lie closest to a line each: the squared distance of every colour to its
    // subset's principal axis, summed. Fills `best` with the lowest, best first.
    private static void RankPartitions(ReadOnlySpan<byte> block, Span<int> best)
    {
        // Per pixel: r, g, b and the six products of the scatter matrix.
        Span<float> terms = stackalloc float[16 * 9];
        Span<float> all = stackalloc float[9];
        for (int i = 0; i < 16; i++)
        {
            float r = block[i * 4];
            float g = block[(i * 4) + 1];
            float b = block[(i * 4) + 2];
            Span<float> t = terms.Slice(i * 9, 9);
            t[0] = r;
            t[1] = g;
            t[2] = b;
            t[3] = r * r;
            t[4] = r * g;
            t[5] = r * b;
            t[6] = g * g;
            t[7] = g * b;
            t[8] = b * b;
            for (int k = 0; k < 9; k++)
                all[k] += t[k];
        }

        Span<float> scores = stackalloc float[best.Length];
        scores.Fill(float.MaxValue);
        best.Clear();
        Span<float> one = stackalloc float[9];
        Span<float> zero = stackalloc float[9];
        for (int partition = 0; partition < 64; partition++)
        {
            ReadOnlySpan<byte> table = Bptc.TwoSubsets.Slice(partition * 16, 16);
            one.Clear();
            int count = 0;
            for (int i = 0; i < 16; i++)
            {
                if ((table[i] & 3) == 0)
                    continue;
                count++;
                ReadOnlySpan<float> t = terms.Slice(i * 9, 9);
                for (int k = 0; k < 9; k++)
                    one[k] += t[k];
            }
            for (int k = 0; k < 9; k++)
                zero[k] = all[k] - one[k];
            float score = Residual(one, count) + Residual(zero, 16 - count);

            int slot = best.Length;
            while (slot > 0 && score < scores[slot - 1])
                slot--;
            if (slot == best.Length)
                continue;
            for (int k = best.Length - 1; k > slot; k--)
            {
                scores[k] = scores[k - 1];
                best[k] = best[k - 1];
            }
            scores[slot] = score;
            best[slot] = partition;
        }
    }

    // The scatter of a set of colours that its principal axis leaves unexplained: trace minus the largest eigenvalue.
    private static float Residual(ReadOnlySpan<float> sums, int count)
    {
        if (count == 0)
            return 0f;
        float inverse = 1f / count;
        float xx = sums[3] - (sums[0] * sums[0] * inverse);
        float xy = sums[4] - (sums[0] * sums[1] * inverse);
        float xz = sums[5] - (sums[0] * sums[2] * inverse);
        float yy = sums[6] - (sums[1] * sums[1] * inverse);
        float yz = sums[7] - (sums[1] * sums[2] * inverse);
        float zz = sums[8] - (sums[2] * sums[2] * inverse);
        float trace = xx + yy + zz;
        if (!(trace > 1e-3f))
            return 0f;
        float vx = xx + xy + xz + 1e-3f;
        float vy = xy + yy + yz + 2e-3f;
        float vz = xz + yz + zz + 3e-3f;
        float eigen = 0f;
        for (int step = 0; step < 4; step++)
        {
            float nx = (xx * vx) + (xy * vy) + (xz * vz);
            float ny = (xy * vx) + (yy * vy) + (yz * vz);
            float nz = (xz * vx) + (yz * vy) + (zz * vz);
            float length = MathF.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
            if (!(length > 1e-9f))
                break;
            float lengthBefore = MathF.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
            eigen = length / MathF.Max(lengthBefore, 1e-9f);
            vx = nx / length;
            vy = ny / length;
            vz = nz / length;
        }
        return MathF.Max(0f, trace - eigen);
    }

    // ---------------------------------------------------------------- one subset

    private enum ParityBits
    {
        // Each endpoint has its own parity bit.
        PerEndpoint,

        // Both endpoints of the subset share one parity bit.
        Shared,

        // Both parity bits are 1.
        Set,

        // The mode has no parity bit: every stored bit is the endpoint's own.
        None,
    }

    // Fits two endpoints and an index per pixel to the pixels at `positions`. `width` is the stored bits of a channel
    // with its parity bit, the lowest; `low` and `high` receive those raw values, and `indices` is written at the
    // pixels' positions. Returns the squared error over `comps` channels.
    private static int FitSubset(
        ReadOnlySpan<byte> block,
        ReadOnlySpan<byte> positions,
        int first,
        int comps,
        int width,
        ParityBits parity,
        ReadOnlySpan<byte> weights,
        int iterations,
        bool thorough,
        Span<int> low,
        Span<int> high,
        Span<byte> indices
    )
    {
        int count = positions.Length;
        Span<float> mean = stackalloc float[4];
        foreach (byte position in positions)
        {
            for (int c = 0; c < comps; c++)
                mean[c] += block[(position * 4) + first + c];
        }
        for (int c = 0; c < comps; c++)
            mean[c] /= count;

        // The principal axis by power iteration on the covariance, started from the per-channel range.
        Span<float> covariance = stackalloc float[16];
        Span<float> axis = stackalloc float[4];
        Span<float> least = stackalloc float[4];
        Span<float> most = stackalloc float[4];
        least.Fill(255f);
        Span<float> delta = stackalloc float[4];
        foreach (byte position in positions)
        {
            for (int c = 0; c < comps; c++)
            {
                float v = block[(position * 4) + first + c];
                delta[c] = v - mean[c];
                least[c] = MathF.Min(least[c], v);
                most[c] = MathF.Max(most[c], v);
            }
            for (int a = 0; a < comps; a++)
            {
                for (int b = 0; b < comps; b++)
                    covariance[(a * 4) + b] += delta[a] * delta[b];
            }
        }
        for (int c = 0; c < comps; c++)
            axis[c] = most[c] - least[c];
        Span<float> next = stackalloc float[4];
        for (int step = 0; step < 6; step++)
        {
            float length = 0f;
            for (int a = 0; a < comps; a++)
            {
                float sum = 0f;
                for (int b = 0; b < comps; b++)
                    sum += covariance[(a * 4) + b] * axis[b];
                next[a] = sum;
                length += sum * sum;
            }
            if (!(length > 1e-12f))
                break;
            length = MathF.Sqrt(length);
            for (int c = 0; c < comps; c++)
                axis[c] = next[c] / length;
        }
        float axisLength = 0f;
        for (int c = 0; c < comps; c++)
            axisLength += axis[c] * axis[c];
        axisLength = MathF.Sqrt(axisLength);

        Span<float> floatLow = stackalloc float[4];
        Span<float> floatHigh = stackalloc float[4];
        mean.CopyTo(floatLow);
        mean.CopyTo(floatHigh);
        if (axisLength > 1e-6f)
        {
            float nearest = float.MaxValue;
            float farthest = float.MinValue;
            foreach (byte position in positions)
            {
                float t = 0f;
                for (int c = 0; c < comps; c++)
                    t += (block[(position * 4) + first + c] - mean[c]) * axis[c];
                t /= axisLength;
                nearest = MathF.Min(nearest, t);
                farthest = MathF.Max(farthest, t);
            }
            for (int c = 0; c < comps; c++)
            {
                floatLow[c] = mean[c] + (axis[c] / axisLength * nearest);
                floatHigh[c] = mean[c] + (axis[c] / axisLength * farthest);
            }
        }

        int best = int.MaxValue;
        Span<int> trialLow = stackalloc int[4];
        Span<int> trialHigh = stackalloc int[4];
        Span<byte> trialIndices = stackalloc byte[16];
        Span<byte> bestIndices = stackalloc byte[16];
        low.Clear();
        high.Clear();
        for (int pass = 0; pass <= iterations; pass++)
        {
            int passBest = int.MaxValue;
            // Parity choices: bit 0 is the low endpoint's, bit 1 the high endpoint's.
            for (int choice = 0; choice < 4; choice++)
            {
                int parityLow = choice & 1;
                int parityHigh = choice >> 1;
                if (parity == ParityBits.Set && choice != 3)
                    continue;
                if (parity == ParityBits.None)
                {
                    if (choice != 0)
                        continue;
                    parityLow = -1;
                    parityHigh = -1;
                }
                if (parity == ParityBits.Shared && parityLow != parityHigh)
                    continue;
                if (parity == ParityBits.PerEndpoint && !thorough)
                {
                    // Not thorough: each endpoint takes the parity that quantises it best, one candidate only.
                    if (choice != (NearestParity(floatLow, comps, width) | (NearestParity(floatHigh, comps, width) << 1)))
                        continue;
                }
                for (int c = 0; c < comps; c++)
                {
                    trialLow[c] = Quantize(floatLow[c], width, parityLow);
                    trialHigh[c] = Quantize(floatHigh[c], width, parityHigh);
                }
                int error = Evaluate(block, positions, first, comps, width, trialLow, trialHigh, weights, trialIndices);
                if (error < passBest)
                    passBest = error;
                if (error < best)
                {
                    best = error;
                    trialLow.CopyTo(low);
                    trialHigh.CopyTo(high);
                    foreach (byte position in positions)
                    {
                        indices[position] = trialIndices[position];
                        bestIndices[position] = trialIndices[position];
                    }
                }
            }
            if (best == 0 || passBest > best || pass == iterations)
                break;
            if (!Solve(block, positions, first, comps, weights, bestIndices, floatLow, floatHigh))
                break;
        }
        if (comps == 3)
        {
            low[3] = 0;
            high[3] = 0;
        }
        return best;
    }

    private static int NearestParity(ReadOnlySpan<float> endpoint, int comps, int width)
    {
        float zero = 0f;
        float one = 0f;
        for (int c = 0; c < comps; c++)
        {
            float d0 = Expand(Quantize(endpoint[c], width, 0), width) - endpoint[c];
            float d1 = Expand(Quantize(endpoint[c], width, 1), width) - endpoint[c];
            zero += d0 * d0;
            one += d1 * d1;
        }
        return one < zero ? 1 : 0;
    }

    // The raw `width`-bit value with the given parity bit (or, with parity below 0, any value) whose decoded value is
    // nearest to `value`.
    private static int Quantize(float value, int width, int parity)
    {
        int top = (1 << width) - 1;
        float scaled = Math.Clamp(value, 0f, 255f) * top / 255f;
        if (parity < 0)
            return Math.Clamp((int)MathF.Round(scaled), 0, top);
        int raw = ((int)MathF.Round((scaled - parity) * 0.5f) * 2) + parity;
        raw = Math.Clamp(raw, parity, top - 1 + parity);
        if (width == 8)
            return raw;
        int best = raw;
        float bestDistance = MathF.Abs(Expand(raw, width) - value);
        for (int step = -2; step <= 2; step += 4)
        {
            int other = raw + step;
            if (other < 0 || other > top)
                continue;
            float distance = MathF.Abs(Expand(other, width) - value);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = other;
            }
        }
        return best;
    }

    // A raw endpoint channel as the decoder widens it to 8 bits.
    private static int Expand(int raw, int width) => width == 8 ? raw : (raw << (8 - width)) | (raw >> ((2 * width) - 8));

    private static int Evaluate(
        ReadOnlySpan<byte> block,
        ReadOnlySpan<byte> positions,
        int first,
        int comps,
        int width,
        ReadOnlySpan<int> low,
        ReadOnlySpan<int> high,
        ReadOnlySpan<byte> weights,
        Span<byte> indices
    )
    {
        int levels = weights.Length;
        Span<int> palette = stackalloc int[16 * 4];
        for (int c = 0; c < comps; c++)
        {
            int a = Expand(low[c], width);
            int b = Expand(high[c], width);
            for (int k = 0; k < levels; k++)
                palette[(k * 4) + c] = ((a * (64 - weights[k])) + (b * weights[k]) + 32) >> 6;
        }
        int total = 0;
        foreach (byte position in positions)
        {
            ReadOnlySpan<byte> pixel = block.Slice(position * 4, 4);
            int bestIndex = 0;
            int bestDistance = int.MaxValue;
            for (int k = 0; k < levels; k++)
            {
                int distance = 0;
                for (int c = 0; c < comps; c++)
                {
                    int d = pixel[first + c] - palette[(k * 4) + c];
                    distance += d * d;
                }
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = k;
                }
            }
            total += bestDistance;
            indices[position] = (byte)bestIndex;
        }
        return total;
    }

    // The least-squares endpoints for the indices in hand; false when the indices do not determine two endpoints.
    private static bool Solve(
        ReadOnlySpan<byte> block,
        ReadOnlySpan<byte> positions,
        int first,
        int comps,
        ReadOnlySpan<byte> weights,
        ReadOnlySpan<byte> indices,
        Span<float> low,
        Span<float> high
    )
    {
        float a = 0f,
            b = 0f,
            d = 0f;
        Span<float> x = stackalloc float[4];
        Span<float> y = stackalloc float[4];
        foreach (byte position in positions)
        {
            float w = weights[indices[position]] / 64f;
            float u = 1f - w;
            a += u * u;
            b += u * w;
            d += w * w;
            for (int c = 0; c < comps; c++)
            {
                float v = block[(position * 4) + first + c];
                x[c] += v * u;
                y[c] += v * w;
            }
        }
        float det = (a * d) - (b * b);
        if (MathF.Abs(det) < 1e-4f)
            return false;
        for (int c = 0; c < comps; c++)
        {
            low[c] = Math.Clamp(((x[c] * d) - (y[c] * b)) / det, 0f, 255f);
            high[c] = Math.Clamp(((y[c] * a) - (x[c] * b)) / det, 0f, 255f);
        }
        return true;
    }

    // Packs fields from the least significant bit of the block up, the order Bptc reads them in.
    private ref struct BitWriter
    {
        private ulong _low;
        private ulong _high;
        private int _position;

        public void Write(int value, int count)
        {
            ulong bits = (ulong)(uint)value & ((1UL << count) - 1);
            if (_position < 64)
            {
                _low |= bits << _position;
                if (_position + count > 64)
                    _high |= bits >> (64 - _position);
            }
            else
            {
                _high |= bits << (_position - 64);
            }
            _position += count;
        }

        public readonly void Store(Span<byte> target)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(target, _low);
            BinaryPrimitives.WriteUInt64LittleEndian(target[8..], _high);
        }
    }
}
