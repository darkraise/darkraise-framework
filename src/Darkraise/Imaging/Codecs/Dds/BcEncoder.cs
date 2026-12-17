using System.Buffers.Binary;
using System.Numerics;

namespace Darkraise.Imaging.Codecs.Dds;

// BC1, BC3, BC4 and BC5 block encoders. A block is 16 RGBA pixels, row-major, 64 bytes. Every candidate is scored
// against the palette BcBlocks decodes (bit-replicated 5:6:5 endpoints, truncating interpolants), so the error the
// encoder minimises is the error the decoder shows.
internal static class BcEncoder
{
    private const uint AllPixels = 0xFFFF;

    // BC1. With cutoff >= 0, pixels whose alpha is below it become transparent (the three-colour mode); a block
    // without any stays in the four-colour mode.
    public static void EncodeBc1(ReadOnlySpan<byte> block, Span<byte> target, int refinements, int cutoff)
    {
        uint used = AllPixels;
        if (cutoff >= 0)
        {
            for (int i = 0; i < 16; i++)
            {
                if (block[(i * 4) + 3] < cutoff)
                    used &= ~(1u << i);
            }
        }
        EncodeColour(block, target, refinements, used, punch: used != AllPixels);
    }

    public static void EncodeBc3(ReadOnlySpan<byte> block, Span<byte> target, int refinements, bool thorough)
    {
        EncodeInterpolated(block, 3, target, thorough);
        EncodeColour(block, target[8..], refinements, AllPixels, punch: false);
    }

    public static void EncodeBc4(ReadOnlySpan<byte> block, Span<byte> target, bool thorough) =>
        EncodeInterpolated(block, 0, target, thorough);

    public static void EncodeBc5(ReadOnlySpan<byte> block, Span<byte> target, bool thorough)
    {
        EncodeInterpolated(block, 0, target, thorough);
        EncodeInterpolated(block, 1, target[8..], thorough);
    }

    // ---------------------------------------------------------------- colour

    private static void EncodeColour(ReadOnlySpan<byte> block, Span<byte> target, int refinements, uint used, bool punch)
    {
        int count = BitOperations.PopCount(used);
        if (count == 0)
        {
            // Every pixel transparent: equal endpoints select the three-colour mode, index 3 is transparent.
            target[..4].Clear();
            target.Slice(4, 4).Fill(0xFF);
            return;
        }

        Vector3 mean = Vector3.Zero;
        Vector3 low = new(255f);
        Vector3 high = Vector3.Zero;
        for (int i = 0; i < 16; i++)
        {
            if (((used >> i) & 1) == 0)
                continue;
            Vector3 p = Pixel(block, i);
            mean += p;
            low = Vector3.Min(low, p);
            high = Vector3.Max(high, p);
        }
        mean /= count;

        // The principal axis of the colours, by power iteration on their covariance from the bounding-box diagonal.
        float xx = 0,
            xy = 0,
            xz = 0,
            yy = 0,
            yz = 0,
            zz = 0;
        for (int i = 0; i < 16; i++)
        {
            if (((used >> i) & 1) == 0)
                continue;
            Vector3 d = Pixel(block, i) - mean;
            xx += d.X * d.X;
            xy += d.X * d.Y;
            xz += d.X * d.Z;
            yy += d.Y * d.Y;
            yz += d.Y * d.Z;
            zz += d.Z * d.Z;
        }
        Vector3 axis = high - low;
        for (int step = 0; step < 6; step++)
        {
            var next = new Vector3(
                (xx * axis.X) + (xy * axis.Y) + (xz * axis.Z),
                (xy * axis.X) + (yy * axis.Y) + (yz * axis.Z),
                (xz * axis.X) + (yz * axis.Y) + (zz * axis.Z)
            );
            float length = next.Length();
            if (!(length > 1e-6f))
                break;
            axis = next / length;
        }
        float axisLength = axis.Length();
        Vector3 e0 = mean;
        Vector3 e1 = mean;
        if (axisLength > 1e-6f)
        {
            axis /= axisLength;
            float least = float.MaxValue;
            float most = float.MinValue;
            for (int i = 0; i < 16; i++)
            {
                if (((used >> i) & 1) == 0)
                    continue;
                float t = Vector3.Dot(Pixel(block, i) - mean, axis);
                least = MathF.Min(least, t);
                most = MathF.Max(most, t);
            }
            e0 = mean + (axis * most);
            e1 = mean + (axis * least);
        }

        int c0 = Pack(e0);
        int c1 = Pack(e1);
        int bestError = Evaluate(block, used, punch, ref c0, ref c1, out uint bestIndices);
        if (c0 == c1 && !punch && bestError > 0)
        {
            // One representable colour is not enough: straddle the mean so the interpolants can land nearer to it.
            int up = PackCeiling(mean);
            int down = PackFloor(mean);
            int error = Evaluate(block, used, punch, ref up, ref down, out uint indices);
            if (error < bestError)
            {
                bestError = error;
                bestIndices = indices;
                c0 = up;
                c1 = down;
            }
        }

        for (int pass = 0; pass < refinements && bestError > 0; pass++)
        {
            if (!Solve(block, used, punch, bestIndices, c0 == c1, out Vector3 r0, out Vector3 r1))
                break;
            int n0 = Pack(r0);
            int n1 = Pack(r1);
            int error = Evaluate(block, used, punch, ref n0, ref n1, out uint indices);
            if (error >= bestError)
                break;
            bestError = error;
            bestIndices = indices;
            c0 = n0;
            c1 = n1;
        }

        BinaryPrimitives.WriteUInt16LittleEndian(target, (ushort)c0);
        BinaryPrimitives.WriteUInt16LittleEndian(target[2..], (ushort)c1);
        BinaryPrimitives.WriteUInt32LittleEndian(target[4..], bestIndices);
    }

    // Scores a pair of 5:6:5 endpoints, ordering them for the mode: c0 > c1 for four colours, c0 <= c1 for three.
    private static int Evaluate(ReadOnlySpan<byte> block, uint used, bool punch, ref int c0, ref int c1, out uint indices)
    {
        if (punch ? c0 > c1 : c0 < c1)
            (c0, c1) = (c1, c0);
        Span<int> palette = stackalloc int[12];
        Widen(c0, palette);
        Widen(c1, palette[3..]);
        int entries;
        if (punch)
        {
            for (int c = 0; c < 3; c++)
                palette[6 + c] = (palette[c] + palette[3 + c]) / 2;
            entries = 3;
        }
        else if (c0 == c1)
        {
            entries = 1;
        }
        else
        {
            for (int c = 0; c < 3; c++)
            {
                palette[6 + c] = ((2 * palette[c]) + palette[3 + c]) / 3;
                palette[9 + c] = (palette[c] + (2 * palette[3 + c])) / 3;
            }
            entries = 4;
        }

        int total = 0;
        indices = 0;
        for (int i = 0; i < 16; i++)
        {
            if (((used >> i) & 1) == 0)
            {
                indices |= 3u << (2 * i);
                continue;
            }
            int r = block[i * 4];
            int g = block[(i * 4) + 1];
            int b = block[(i * 4) + 2];
            int best = 0;
            int bestDistance = int.MaxValue;
            for (int k = 0; k < entries; k++)
            {
                int dr = r - palette[k * 3];
                int dg = g - palette[(k * 3) + 1];
                int db = b - palette[(k * 3) + 2];
                int distance = (dr * dr) + (dg * dg) + (db * db);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = k;
                }
            }
            total += bestDistance;
            indices |= (uint)best << (2 * i);
        }
        return total;
    }

    // The least-squares endpoints for the indices in hand.
    private static bool Solve(
        ReadOnlySpan<byte> block,
        uint used,
        bool punch,
        uint indices,
        bool single,
        out Vector3 e0,
        out Vector3 e1
    )
    {
        e0 = default;
        e1 = default;
        if (single)
            return false;
        float a = 0,
            b = 0,
            c = 0;
        Vector3 x = Vector3.Zero;
        Vector3 y = Vector3.Zero;
        for (int i = 0; i < 16; i++)
        {
            if (((used >> i) & 1) == 0)
                continue;
            int index = (int)(indices >> (2 * i)) & 3;
            float w = index switch
            {
                0 => 1f,
                1 => 0f,
                2 => punch ? 0.5f : 2f / 3f,
                _ => 1f / 3f,
            };
            Vector3 p = Pixel(block, i);
            a += w * w;
            b += w * (1f - w);
            c += (1f - w) * (1f - w);
            x += p * w;
            y += p * (1f - w);
        }
        float det = (a * c) - (b * b);
        if (MathF.Abs(det) < 1e-4f)
            return false;
        e0 = ((x * c) - (y * b)) / det;
        e1 = ((y * a) - (x * b)) / det;
        return true;
    }

    private static Vector3 Pixel(ReadOnlySpan<byte> block, int i) => new(block[i * 4], block[(i * 4) + 1], block[(i * 4) + 2]);

    private static int Pack(Vector3 colour)
    {
        int r = (int)MathF.Round(Math.Clamp(colour.X, 0f, 255f) * (31f / 255f));
        int g = (int)MathF.Round(Math.Clamp(colour.Y, 0f, 255f) * (63f / 255f));
        int b = (int)MathF.Round(Math.Clamp(colour.Z, 0f, 255f) * (31f / 255f));
        return (r << 11) | (g << 5) | b;
    }

    private static int PackFloor(Vector3 colour)
    {
        int r = (int)(Math.Clamp(colour.X, 0f, 255f) * (31f / 255f));
        int g = (int)(Math.Clamp(colour.Y, 0f, 255f) * (63f / 255f));
        int b = (int)(Math.Clamp(colour.Z, 0f, 255f) * (31f / 255f));
        return (r << 11) | (g << 5) | b;
    }

    private static int PackCeiling(Vector3 colour)
    {
        int r = Math.Min(31, (int)MathF.Ceiling(Math.Clamp(colour.X, 0f, 255f) * (31f / 255f)));
        int g = Math.Min(63, (int)MathF.Ceiling(Math.Clamp(colour.Y, 0f, 255f) * (63f / 255f)));
        int b = Math.Min(31, (int)MathF.Ceiling(Math.Clamp(colour.Z, 0f, 255f) * (31f / 255f)));
        return (r << 11) | (g << 5) | b;
    }

    private static void Widen(int colour, Span<int> rgb)
    {
        int r = (colour >> 11) & 0x1F;
        int g = (colour >> 5) & 0x3F;
        int b = colour & 0x1F;
        rgb[0] = (r << 3) | (r >> 2);
        rgb[1] = (g << 2) | (g >> 4);
        rgb[2] = (b << 3) | (b >> 2);
    }

    // ---------------------------------------------------------------- interpolated channel

    // One BC4-style block (two 8-bit endpoints, sixteen 3-bit indices) from byte `channel` of each pixel.
    private static void EncodeInterpolated(ReadOnlySpan<byte> block, int channel, Span<byte> target, bool thorough)
    {
        Span<byte> values = stackalloc byte[16];
        int least = 255;
        int most = 0;
        // The range of the values that are neither 0 nor 255, for the mode whose palette holds both of those.
        int innerLeast = 255;
        int innerMost = 0;
        for (int i = 0; i < 16; i++)
        {
            int v = block[(i * 4) + channel];
            values[i] = (byte)v;
            least = Math.Min(least, v);
            most = Math.Max(most, v);
            if (v is > 0 and < 255)
            {
                innerLeast = Math.Min(innerLeast, v);
                innerMost = Math.Max(innerMost, v);
            }
        }
        if (least == most)
        {
            target[0] = (byte)most;
            target[1] = (byte)most;
            target.Slice(2, 6).Clear();
            return;
        }

        int a0 = most;
        int a1 = least;
        int bestError = Score(values, a0, a1, out ulong bestIndices);
        for (int pass = 0; pass < 2 && bestError > 0; pass++)
        {
            if (!SolveEight(values, bestIndices, out int n0, out int n1))
                break;
            int error = Score(values, n0, n1, out ulong indices);
            if (error >= bestError)
                break;
            (bestError, bestIndices, a0, a1) = (error, indices, n0, n1);
        }
        if (thorough && bestError > 0)
        {
            int c0 = a0;
            int c1 = a1;
            for (int d0 = -2; d0 <= 2; d0++)
            {
                for (int d1 = -2; d1 <= 2; d1++)
                {
                    int n0 = c0 + d0;
                    int n1 = c1 + d1;
                    if (n0 > 255 || n1 < 0 || n0 <= n1)
                        continue;
                    int error = Score(values, n0, n1, out ulong indices);
                    if (error < bestError)
                        (bestError, bestIndices, a0, a1) = (error, indices, n0, n1);
                }
            }
        }

        if (bestError > 0 && (least == 0 || most == 255))
        {
            // Six values and the two extremes: a0 <= a1 selects it.
            int n0 = innerLeast <= innerMost ? innerLeast : (least == 0 ? 0 : 255);
            int n1 = innerLeast <= innerMost ? innerMost : n0;
            int error = Score(values, n0, n1, out ulong indices);
            if (error < bestError)
                (bestError, bestIndices, a0, a1) = (error, indices, n0, n1);
        }

        target[0] = (byte)a0;
        target[1] = (byte)a1;
        for (int i = 0; i < 6; i++)
            target[2 + i] = (byte)(bestIndices >> (8 * i));
    }

    private static int Score(ReadOnlySpan<byte> values, int a0, int a1, out ulong indices)
    {
        Span<int> palette = stackalloc int[8];
        palette[0] = a0;
        palette[1] = a1;
        if (a0 > a1)
        {
            for (int i = 1; i < 7; i++)
                palette[i + 1] = (((7 - i) * a0) + (i * a1)) / 7;
        }
        else
        {
            for (int i = 1; i < 5; i++)
                palette[i + 1] = (((5 - i) * a0) + (i * a1)) / 5;
            palette[6] = 0;
            palette[7] = 255;
        }
        int total = 0;
        indices = 0;
        for (int i = 0; i < 16; i++)
        {
            int v = values[i];
            int best = 0;
            int bestDistance = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                int d = v - palette[k];
                d *= d;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = k;
                }
            }
            total += bestDistance;
            indices |= (ulong)best << (3 * i);
        }
        return total;
    }

    // Least-squares endpoints of the eight-value mode for the indices in hand; false when they do not order a0 > a1.
    private static bool SolveEight(ReadOnlySpan<byte> values, ulong indices, out int a0, out int a1)
    {
        a0 = 0;
        a1 = 0;
        float a = 0,
            b = 0,
            c = 0,
            x = 0,
            y = 0;
        for (int i = 0; i < 16; i++)
        {
            int index = (int)(indices >> (3 * i)) & 7;
            float w = index switch
            {
                0 => 1f,
                1 => 0f,
                _ => (8 - index) / 7f,
            };
            a += w * w;
            b += w * (1f - w);
            c += (1f - w) * (1f - w);
            x += values[i] * w;
            y += values[i] * (1f - w);
        }
        float det = (a * c) - (b * b);
        if (MathF.Abs(det) < 1e-4f)
            return false;
        a0 = (int)MathF.Round(Math.Clamp(((x * c) - (y * b)) / det, 0f, 255f));
        a1 = (int)MathF.Round(Math.Clamp(((y * a) - (x * b)) / det, 0f, 255f));
        return a0 > a1;
    }
}
