namespace Darkraise.Win32UI.Layout.Graph;

using System.Numerics;
using Darkraise.Win32UI.Controls;

/// <summary>Orders binary32 rays without rounded coordinate subtraction or angle conversion.</summary>
internal static class ExactCyclicRotation
{
    internal static int[] Order(
        GraphPoint centre,
        IReadOnlyList<(int EdgeId, GraphPoint Endpoint)> rays) =>
        rays.OrderBy(ray => ray, new RayComparer(centre)).Select(ray => ray.EdgeId).ToArray();

    private sealed class RayComparer(GraphPoint centre) : IComparer<(int EdgeId, GraphPoint Endpoint)>
    {
        private readonly ExactFloat _cx = ExactFloat.FromSingle(centre.X);
        private readonly ExactFloat _cy = ExactFloat.FromSingle(centre.Y);

        public int Compare(
            (int EdgeId, GraphPoint Endpoint) first,
            (int EdgeId, GraphPoint Endpoint) second)
        {
            ExactFloat ax = ExactFloat.FromSingle(first.Endpoint.X) - _cx;
            ExactFloat ay = ExactFloat.FromSingle(first.Endpoint.Y) - _cy;
            ExactFloat bx = ExactFloat.FromSingle(second.Endpoint.X) - _cx;
            ExactFloat by = ExactFloat.FromSingle(second.Endpoint.Y) - _cy;
            int halfA = Half(ax, ay);
            int halfB = Half(bx, by);
            int compare = halfA.CompareTo(halfB);
            if (compare != 0)
                return compare;
            int cross = ((ax * by) - (ay * bx)).Sign;
            return cross != 0 ? -cross : first.EdgeId.CompareTo(second.EdgeId);
        }

        private static int Half(ExactFloat x, ExactFloat y) =>
            y.Sign < 0 || (y.Sign == 0 && x.Sign >= 0) ? 0 : 1;
    }

    private readonly record struct ExactFloat(BigInteger Mantissa, int Exponent)
    {
        internal int Sign => Mantissa.Sign;

        internal static ExactFloat FromSingle(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int sign = (bits & int.MinValue) == 0 ? 1 : -1;
            int encodedExponent = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            if (encodedExponent == 0)
                return new(sign * new BigInteger(fraction), -149);
            return new(sign * new BigInteger((1 << 23) | fraction), encodedExponent - 127 - 23);
        }

        public static ExactFloat operator -(ExactFloat left, ExactFloat right)
        {
            int exponent = Math.Min(left.Exponent, right.Exponent);
            BigInteger a = left.Mantissa << (left.Exponent - exponent);
            BigInteger b = right.Mantissa << (right.Exponent - exponent);
            return new(a - b, exponent);
        }

        public static ExactFloat operator *(ExactFloat left, ExactFloat right) =>
            new(left.Mantissa * right.Mantissa, left.Exponent + right.Exponent);
    }
}
