using System.Numerics;

namespace Darkraise.Audio.Flac;

/// <summary>
/// Finds how a channel of a frame takes the fewest bits, and writes it so: one number, the samples as they are, or what is left of them
/// after a guess from those before.
/// </summary>
internal sealed class FlacChannelEncoder
{
    private const int MostFixed = 4,
        MostPrecision = 15,
        MostShift = 15,
        MostPartitionOrder = 6,
        LongParameter = 14,
        MostParameter = 30,
        ConstantKind = 0,
        PlainKind = 1,
        FixedKind = 8,
        LinearKind = 32,
        HeadBits = 8;

    /// <summary>The most samples that a guess is made from. Files of the common rates may not have more.</summary>
    internal const int MostOrder = 12;

    private readonly int[] _samples;
    private readonly int[] _fixed;
    private readonly int[] _linear;
    private readonly double[] _window;
    private readonly double[] _shaped;
    private readonly int[] _coefficients = new int[MostOrder];
    private readonly byte[] _parameters = new byte[1 << MostPartitionOrder];
    private readonly byte[] _triedParameters = new byte[1 << MostPartitionOrder];
    private readonly long[] _sums = new long[1 << MostPartitionOrder];
    private int[] _left = [];
    private int _count;
    private int _bits;
    private int _wasted;
    private int _kind;
    private int _order;
    private int _precision;
    private int _shift;
    private int _partitionOrder;
    private int _windowLength;

    internal FlacChannelEncoder(int mostSamples)
    {
        _samples = new int[mostSamples];
        _fixed = new int[mostSamples];
        _linear = new int[mostSamples];
        _window = new double[mostSamples];
        _shaped = new double[mostSamples];
    }

    /// <summary>Where the samples are put before <see cref="Plan"/>.</summary>
    internal Span<int> Samples => _samples;

    /// <summary>Finds the way to write the samples.</summary>
    /// <param name="count">How many there are.</param>
    /// <param name="bits">How many bits each has.</param>
    /// <returns>How many bits it takes, or a few less than this.</returns>
    internal long Plan(int count, int bits)
    {
        (_count, _bits, _wasted, _order) = (count, bits, 0, 0);
        Span<int> samples = _samples.AsSpan(0, count);
        int all = 0;
        foreach (int sample in samples)
            all |= sample;
        if (samples.IndexOfAnyExcept(samples[0]) < 0)
        {
            _kind = ConstantKind;
            return HeadBits + bits;
        }

        // Where samples of fewer bits were made longer, the zeros at their ends are left out.
        _wasted = BitOperations.TrailingZeroCount(all);
        if (_wasted > 0)
        {
            foreach (ref int sample in samples)
                sample >>= _wasted;
            _bits -= _wasted;
        }

        _kind = PlainKind;
        long best = HeadBits + _wasted + (long)count * _bits;
        TryFixed(ref best);
        TryLinear(ref best);
        return best;
    }

    /// <summary>Writes the samples as it was found best.</summary>
    internal void Write(FlacBitWriter writer)
    {
        int kind =
            _kind
            + (
                _kind == LinearKind ? _order - 1
                : _kind == FixedKind ? _order
                : 0
            );
        writer.Write((uint)kind << 1 | (_wasted > 0 ? 1u : 0), HeadBits);
        if (_wasted > 0)
            writer.WriteZeros((uint)_wasted - 1);
        int plain = _kind switch
        {
            ConstantKind => 1,
            PlainKind => _count,
            _ => _order,
        };
        for (int i = 0; i < plain; i++)
            writer.Write((uint)_samples[i], _bits);
        if (_kind == LinearKind)
        {
            writer.Write((uint)_precision - 1, 4);
            writer.Write((uint)_shift, 5);
            for (int i = 0; i < _order; i++)
                writer.Write((uint)_coefficients[i], _precision);
        }

        if (_kind is FixedKind or LinearKind)
            WriteLeft(writer);
    }

    private void WriteLeft(FlacBitWriter writer)
    {
        int partitions = 1 << _partitionOrder,
            length = _count >> _partitionOrder;
        bool isLong = _parameters.AsSpan(0, partitions).ContainsAnyExceptInRange<byte>(0, LongParameter);
        writer.Write(isLong ? 1u : 0, 2);
        writer.Write((uint)_partitionOrder, 4);
        int at = _order;
        for (int p = 0; p < partitions; p++)
        {
            int parameter = _parameters[p];
            writer.Write((uint)parameter, isLong ? 5 : 4);
            for (int end = (p + 1) * length; at < end; at++)
            {
                uint folded = Fold(_left[at]);
                writer.WriteZeros(folded >> parameter);
                writer.Write(folded, parameter);
            }
        }
    }

    // The sign goes to the last bit.
    private static uint Fold(int value) => (uint)(value << 1 ^ value >> 31);

    // Guesses that go on in a straight line, a parabola and so on.
    private void TryFixed(ref long best)
    {
        int count = _count;
        if (count <= MostFixed)
            return;
        Span<long> sums = stackalloc long[MostFixed + 1];
        ReadOnlySpan<int> samples = _samples.AsSpan(0, count);
        for (int i = MostFixed; i < count; i++)
        {
            long zero = samples[i],
                one = zero - samples[i - 1],
                before = (long)samples[i - 1] - samples[i - 2],
                two = one - before,
                beforeThat = (long)samples[i - 2] - samples[i - 3],
                twoBefore = before - beforeThat,
                three = two - twoBefore,
                four = three - (twoBefore - (beforeThat - ((long)samples[i - 3] - samples[i - 4])));
            sums[0] += Math.Abs(zero);
            sums[1] += Math.Abs(one);
            sums[2] += Math.Abs(two);
            sums[3] += Math.Abs(three);
            sums[4] += Math.Abs(four);
        }

        int order = 0;
        for (int i = 1; i <= MostFixed; i++)
        {
            if (sums[i] < sums[order])
                order = i;
        }

        for (int i = order; i < count; i++)
        {
            long guess = order switch
            {
                0 => 0,
                1 => samples[i - 1],
                2 => 2L * samples[i - 1] - samples[i - 2],
                3 => 3L * ((long)samples[i - 1] - samples[i - 2]) + samples[i - 3],
                _ => 4L * ((long)samples[i - 1] + samples[i - 3]) - 6L * samples[i - 2] - samples[i - 4],
            };
            // Samples have at most 25 bits, so that this has at most 29.
            _fixed[i] = (int)(samples[i] - guess);
        }

        long bits = HeadBits + _wasted + (long)order * _bits + PlanLeft(_fixed, order, out int partitionOrder);
        if (bits < best)
        {
            (best, _kind, _order, _partitionOrder, _left) = (bits, FixedKind, order, partitionOrder, _fixed);
            _triedParameters.CopyTo(_parameters, 0);
        }
    }

    // A guess whose weights are made for the samples.
    private void TryLinear(ref long best)
    {
        int count = _count,
            most = Math.Min(MostOrder, count - 1);
        if (most < 1 || count < 2 * MostOrder)
            return;
        Shape();
        Span<double> products = stackalloc double[MostOrder + 1];
        for (int lag = 0; lag <= most; lag++)
            products[lag] = Product(_shaped.AsSpan(lag, count - lag), _shaped);
        if (products[0] <= 0)
            return;

        // Levinson and Durbin's way gives the weights of each order from those of the one before.
        const int Row = MostOrder;
        Span<double> weights = stackalloc double[Row * (MostOrder + 1)];
        Span<double> errors = stackalloc double[MostOrder + 1];
        weights.Clear();
        errors[0] = products[0];
        int last = 0;
        for (int order = 1; order <= most; order++)
        {
            ReadOnlySpan<double> older = weights.Slice(Row * (order - 1), Row);
            Span<double> newer = weights.Slice(Row * order, Row);
            double reflected = products[order];
            for (int i = 0; i < order - 1; i++)
                reflected -= older[i] * products[order - 1 - i];
            reflected /= errors[order - 1];
            for (int i = 0; i < order - 1; i++)
                newer[i] = older[i] - reflected * older[order - 2 - i];
            newer[order - 1] = reflected;
            errors[order] = errors[order - 1] * (1 - reflected * reflected);
            last = order;
            if (!(errors[order] > products[0] * 1e-12))
                break;
        }

        int precision = Math.Min(MostPrecision, count <= 1152 ? 10 : 13 + Math.Max(0, _bits - 17));
        int chosen = 1;
        double leastBits = double.MaxValue;
        for (int order = 1; order <= last; order++)
        {
            // What is left is taken to be spread as in Laplace's curve, whose bits follow from its power.
            double perSample = 0.5 * Math.Log2(Math.Max(errors[order], 1e-9) * 0.5 * Math.Log(2) * Math.Log(2) / count * 2);
            double bits = Math.Max(perSample, 0) * (count - order) + order * (precision + _bits);
            if (bits < leastBits)
                (leastBits, chosen) = (bits, order);
        }

        TryWeights(weights.Slice(Row * chosen, chosen), precision, ref best);
    }

    private void TryWeights(ReadOnlySpan<double> weights, int precision, ref long best)
    {
        int order = weights.Length,
            count = _count;
        double greatest = 0;
        foreach (double weight in weights)
            greatest = Math.Max(greatest, Math.Abs(weight));
        if (!(greatest > 0) || !double.IsFinite(greatest))
            return;
        int shift = Math.Clamp(precision - 2 - Math.ILogB(greatest), 0, MostShift),
            limit = (1 << (precision - 1)) - 1;
        Span<int> coefficients = stackalloc int[MostOrder];
        double error = 0;
        for (int i = 0; i < order; i++)
        {
            // What rounding takes from one goes to the next.
            error += Math.ScaleB(weights[i], shift);
            coefficients[i] = (int)Math.Clamp(Math.Round(error), -limit - 1, limit);
            error -= coefficients[i];
        }

        ReadOnlySpan<int> samples = _samples.AsSpan(0, count);
        for (int i = order; i < count; i++)
        {
            long sum = 0;
            for (int j = 0; j < order; j++)
                sum += (long)coefficients[j] * samples[i - 1 - j];
            long left = samples[i] - (sum >> shift);
            if (left is <= int.MinValue or > int.MaxValue)
                return;
            _linear[i] = (int)left;
        }

        long bits = HeadBits + _wasted + order * (_bits + precision) + 9 + PlanLeft(_linear, order, out int partitionOrder);
        if (bits >= best)
            return;
        (best, _kind, _order, _partitionOrder, _left) = (bits, LinearKind, order, partitionOrder, _linear);
        (_precision, _shift) = (precision, shift);
        coefficients[..order].CopyTo(_coefficients);
        _triedParameters.CopyTo(_parameters, 0);
    }

    // Tukey's window: flat, with the ends going down as a cosine does over a quarter of the length each.
    private void Shape()
    {
        int count = _count;
        if (_windowLength != count)
        {
            _windowLength = count;
            int slope = count / 4;
            for (int i = 0; i < count; i++)
            {
                int near = Math.Min(i, count - 1 - i);
                _window[i] = near >= slope ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * (near + 0.5) / slope);
            }
        }

        for (int i = 0; i < count; i++)
            _shaped[i] = _samples[i] * _window[i];
    }

    private static double Product(ReadOnlySpan<double> one, ReadOnlySpan<double> other)
    {
        double sum0 = 0,
            sum1 = 0,
            sum2 = 0,
            sum3 = 0;
        other = other[..one.Length];
        int i = 0;
        for (; i <= one.Length - 4; i += 4)
        {
            sum0 += one[i] * other[i];
            sum1 += one[i + 1] * other[i + 1];
            sum2 += one[i + 2] * other[i + 2];
            sum3 += one[i + 3] * other[i + 3];
        }

        for (; i < one.Length; i++)
            sum0 += one[i] * other[i];
        return sum0 + sum1 + (sum2 + sum3);
    }

    // Finds into how many parts to cut what is left, each with its own parameter, and about how many bits it takes, rather more
    // than fewer.
    private long PlanLeft(int[] left, int order, out int partitionOrder)
    {
        int count = _count,
            most = 0;
        while (most < MostPartitionOrder && (count >> most & 1) == 0 && count >> (most + 1) > MostOrder)
            most++;
        int partitions = 1 << most,
            length = count >> most,
            at = order;
        for (int p = 0; p < partitions; p++)
        {
            long sum = 0;
            for (int end = (p + 1) * length; at < end; at++)
                sum += Fold(left[at]);
            _sums[p] = sum;
        }

        long best = long.MaxValue;
        partitionOrder = 0;
        Span<byte> parameters = stackalloc byte[1 << MostPartitionOrder];
        for (int tried = most; ; tried--)
        {
            long bits = 6;
            bool isLong = false;
            for (int p = 0; p < 1 << tried; p++)
            {
                int samples = (count >> tried) - (p == 0 ? order : 0);
                (int parameter, long own) = Cheapest(_sums[p], samples);
                parameters[p] = (byte)parameter;
                isLong |= parameter > LongParameter;
                bits += own;
            }

            bits += (long)(isLong ? 5 : 4) << tried;
            if (bits < best)
            {
                (best, partitionOrder) = (bits, tried);
                parameters.CopyTo(_triedParameters);
            }

            if (tried == 0)
                return best;
            for (int p = 0; p < 1 << (tried - 1); p++)
                _sums[p] = _sums[2 * p] + _sums[2 * p + 1];
        }
    }

    // The parameter for numbers of a sum, and at most how many bits they take with it.
    private static (int Parameter, long Bits) Cheapest(long sum, int samples)
    {
        int guess = sum <= samples ? 0 : BitOperations.Log2((ulong)(sum / samples));
        (int Parameter, long Bits) best = (0, long.MaxValue);
        for (int parameter = Math.Max(0, guess - 1); parameter <= Math.Min(guess + 1, MostParameter); parameter++)
        {
            long bits = samples * (1L + parameter) + (sum >> parameter);
            if (bits < best.Bits)
                best = (parameter, bits);
        }

        return best;
    }
}
