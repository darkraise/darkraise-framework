using System.Numerics;

namespace Darkraise.Scripting.Runtime;

// Math.
internal sealed partial class Realm
{
    private void AddMath()
    {
        var math = new JsObject(ObjectPrototype);
        GlobalObject.Add("Math", math.AsValue(), PropertyFlags.Hidden);
        math.Add("E", Math.E, PropertyFlags.None);
        math.Add("LN10", Math.Log(10), PropertyFlags.None);
        math.Add("LN2", Math.Log(2), PropertyFlags.None);
        math.Add("LOG10E", 1 / Math.Log(10), PropertyFlags.None);
        math.Add("LOG2E", 1 / Math.Log(2), PropertyFlags.None);
        math.Add("PI", Math.PI, PropertyFlags.None);
        math.Add("SQRT1_2", Math.Sqrt(0.5), PropertyFlags.None);
        math.Add("SQRT2", Math.Sqrt(2), PropertyFlags.None);
        math.Add(SymbolToStringTag, "Math", PropertyFlags.Configurable);

        Unary(math, "abs", Math.Abs);
        Unary(math, "acos", Math.Acos);
        Unary(math, "acosh", Math.Acosh);
        Unary(math, "asin", Math.Asin);
        Unary(math, "asinh", Math.Asinh);
        Unary(math, "atan", Math.Atan);
        Unary(math, "atanh", Math.Atanh);
        Binary(math, "atan2", Math.Atan2);
        Unary(math, "cbrt", Cbrt);
        Unary(math, "ceil", Math.Ceiling);
        Unary(math, "clz32", static x => BitOperations.LeadingZeroCount(Operations.ToUint32(x)));
        Unary(math, "cos", Math.Cos);
        Unary(math, "cosh", Math.Cosh);
        Unary(math, "exp", Math.Exp);
        Unary(math, "expm1", ExpM1);
        Unary(math, "floor", Math.Floor);
        Unary(math, "f16round", static x => (double)(Half)x);
        Unary(math, "fround", static x => (float)x);
        Method(
            math,
            "hypot",
            2,
            static (realm, _, arguments) =>
            {
                Span<double> values = arguments.Length <= 16 ? stackalloc double[arguments.Length] : new double[arguments.Length];
                for (int i = 0; i < arguments.Length; i++)
                    values[i] = Operations.ToNumber(realm, arguments[i]);
                bool nan = false;
                double largest = 0;
                foreach (double v in values)
                {
                    if (double.IsInfinity(v))
                        return double.PositiveInfinity;
                    nan |= double.IsNaN(v);
                    largest = Math.Max(largest, Math.Abs(v));
                }
                if (nan)
                    return double.NaN;
                if (largest == 0)
                    return 0;
                // Scaled by the largest, so the squares neither overflow nor vanish.
                double sum = 0;
                foreach (double v in values)
                {
                    double scaled = v / largest;
                    sum += scaled * scaled;
                }
                return Math.Sqrt(sum) * largest;
            }
        );
        Binary(math, "imul", static (a, b) => unchecked(Operations.ToInt32(a) * Operations.ToInt32(b)));
        Unary(math, "log", Math.Log);
        Unary(math, "log10", Math.Log10);
        Unary(math, "log1p", Log1P);
        Unary(math, "log2", Math.Log2);
        Method(math, "max", 2, static (realm, _, arguments) => Extreme(realm, arguments, largest: true));
        Method(math, "min", 2, static (realm, _, arguments) => Extreme(realm, arguments, largest: false));
        Binary(math, "pow", Operations.Exponent);
        Method(math, "random", 0, static (_, _, _) => Random.Shared.NextDouble());
        Unary(math, "round", Round);
        Unary(math, "sign", static x => double.IsNaN(x) || x == 0 ? x : Math.Sign(x));
        Unary(math, "sin", Math.Sin);
        Unary(math, "sinh", Math.Sinh);
        Unary(math, "sqrt", Math.Sqrt);
        Unary(math, "tan", Math.Tan);
        Unary(math, "tanh", Math.Tanh);
        Unary(math, "trunc", Math.Truncate);
    }

    private void Unary(JsObject math, string name, Func<double, double> f) =>
        Method(math, name, 1, (realm, _, arguments) => f(Operations.ToNumber(realm, Argument(arguments, 0))));

    private void Binary(JsObject math, string name, Func<double, double, double> f) =>
        Method(
            math,
            name,
            2,
            (realm, _, arguments) =>
            {
                double a = Operations.ToNumber(realm, Argument(arguments, 0));
                return f(a, Operations.ToNumber(realm, Argument(arguments, 1)));
            }
        );

    // Every argument is converted, then the result is NaN if one is; +0 is larger than -0.
    private static JsValue Extreme(Realm realm, ReadOnlySpan<JsValue> arguments, bool largest)
    {
        double result = largest ? double.NegativeInfinity : double.PositiveInfinity;
        bool nan = false;
        foreach (JsValue argument in arguments)
        {
            double v = Operations.ToNumber(realm, argument);
            if (double.IsNaN(v))
                nan = true;
            else if (
                largest
                    ? v > result || (v == 0 && result == 0 && !double.IsNegative(v))
                    : v < result || (v == 0 && result == 0 && double.IsNegative(v))
            )
                result = v;
        }
        return nan ? double.NaN : result;
    }

    private static double Round(double x)
    {
        if (!double.IsFinite(x) || Math.Truncate(x) == x)
            return x;
        if (x is > 0 and < 0.5)
            return 0;
        if (x is >= -0.5 and < 0)
            return -0.0;
        return Math.Floor(x + 0.5);
    }

    // fdlibm's, as V8's: the C libraries differ in the last digit, on exact cubes too.
    private static double Cbrt(double x)
    {
        const uint B1 = 715094163;
        const uint B2 = 696219795;
        const double P0 = 1.87595182427177009643;
        const double P1 = -1.88497979543377169875;
        const double P2 = 1.621429720105354466140;
        const double P3 = -0.758397934778766047437;
        const double P4 = 0.145996192886612446982;
        if (!double.IsFinite(x) || x == 0)
            return x;
        ulong bits = BitConverter.DoubleToUInt64Bits(x);
        ulong sign = bits & (1UL << 63);
        uint high = (uint)(bits >> 32) & 0x7FFFFFFF;
        // To five bits: a third of the exponent; a subnormal is scaled by 2^54 first.
        if (high < 0x00100000)
        {
            uint scaled = (uint)(BitConverter.DoubleToUInt64Bits(Math.Abs(x) * 18014398509481984.0) >> 32);
            high = scaled / 3 + B2;
        }
        else
            high = high / 3 + B1;
        double t = BitConverter.UInt64BitsToDouble(sign | ((ulong)high << 32));
        // To 23 bits, rounded so t's square is exact.
        double r = t * t * (t / x);
        t *= P0 + r * (P1 + r * P2) + r * r * r * (P3 + r * P4);
        t = BitConverter.UInt64BitsToDouble((BitConverter.DoubleToUInt64Bits(t) + 0x80000000) & 0xFFFFFFFFC0000000);
        // One step of Newton's, to 53 bits.
        double s = t * t;
        r = x / s;
        r = (r - t) / (t + t + r);
        return t + t * r;
    }

    // Kahan's forms, exact near zero where exp(x) - 1 and log(1 + x) lose the digits.
    private static double ExpM1(double x)
    {
        double u = Math.Exp(x);
        if (u == 1)
            return x;
        double um1 = u - 1;
        if (um1 == -1 || double.IsInfinity(u))
            return um1;
        return um1 * x / Math.Log(u);
    }

    private static double Log1P(double x)
    {
        double u = 1 + x;
        if (u == 1)
            return x;
        if (double.IsInfinity(u) || u <= 0)
            return Math.Log(u);
        return Math.Log(u) * x / (u - 1);
    }
}
