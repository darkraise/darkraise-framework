namespace Darkraise.Audio.Opus.Celt;

/// <summary>Makes samples of a spectrum and back, by a cosine transform whose blocks overlap by 120 samples.</summary>
internal static class CeltTransform
{
    internal const int Overlap = 120;

    private static ReadOnlySpan<byte> Factors480 => [5, 96, 3, 32, 4, 8, 2, 4, 4, 1];

    private static ReadOnlySpan<byte> Factors240 => [5, 48, 3, 16, 4, 4, 4, 1];

    private static ReadOnlySpan<byte> Factors120 => [5, 24, 3, 8, 2, 4, 4, 1];

    private static ReadOnlySpan<byte> Factors60 => [5, 12, 3, 4, 4, 1];

    /// <summary>Transforms one block; its first 120 samples are joined with those that are there.</summary>
    /// <param name="spectrum">The numbers, each so many places behind the one before.</param>
    /// <param name="stride">How many places.</param>
    /// <param name="shift">0 for 960 samples, 1 for half of them and so on.</param>
    /// <param name="target">Gets the samples, and 120 more for the next block.</param>
    internal static void Run(ReadOnlySpan<float> spectrum, int stride, int shift, Span<float> target)
    {
        int length = 1920 >> shift,
            half = length >> 1,
            quarter = length >> 2,
            at = 0;
        for (int i = 0; i < shift; i++)
            at += 1920 >> (i + 1);
        ReadOnlySpan<float> turns = CeltTables.Turns.Slice(at, half);
        ReadOnlySpan<short> order = shift switch
        {
            0 => CeltTables.Order480,
            1 => CeltTables.Order240,
            2 => CeltTables.Order120,
            _ => CeltTables.Order60,
        };
        Span<float> values = target.Slice(Overlap / 2, half);
        for (int i = 0, first = 0, last = stride * (half - 1); i < quarter; i++, first += 2 * stride, last -= 2 * stride)
        {
            int place = 2 * order[i];
            values[place + 1] = spectrum[last] * turns[i] + spectrum[first] * turns[quarter + i];
            values[place] = spectrum[first] * turns[i] - spectrum[last] * turns[quarter + i];
        }

        TransformComplex(values, shift);
        for (int i = 0, first = 0, last = half - 2; i < (quarter + 1) >> 1; i++, first += 2, last -= 2)
        {
            float real = values[first + 1],
                imaginary = values[first],
                cosine = turns[i],
                sine = turns[quarter + i],
                one = real * cosine + imaginary * sine,
                other = real * sine - imaginary * cosine;
            real = values[last + 1];
            imaginary = values[last];
            values[first] = one;
            values[last + 1] = other;
            cosine = turns[quarter - i - 1];
            sine = turns[half - i - 1];
            values[last] = real * cosine + imaginary * sine;
            values[first + 1] = real * sine - imaginary * cosine;
        }

        ReadOnlySpan<float> window = CeltTables.Window;
        Span<float> joined = target[..Overlap];
        for (int i = 0, k = Overlap - 1; i < Overlap / 2; i++, k--)
        {
            float next = joined[k],
                before = joined[i];
            joined[i] = window[k] * before - window[i] * next;
            joined[k] = window[i] * before + window[k] * next;
        }
    }

    /// <summary>Makes the spectrum of one block.</summary>
    /// <param name="samples">The samples of the block, and 120 of the next.</param>
    /// <param name="shift">0 for 960 samples, 1 for half of them and so on.</param>
    /// <param name="spectrum">Gets the numbers, each so many places behind the one before.</param>
    /// <param name="stride">How many places.</param>
    internal static void RunForward(ReadOnlySpan<float> samples, int shift, Span<float> spectrum, int stride)
    {
        int length = 1920 >> shift,
            half = length >> 1,
            quarter = length >> 2,
            at = 0;
        for (int i = 0; i < shift; i++)
            at += 1920 >> (i + 1);
        ReadOnlySpan<float> turns = CeltTables.Turns.Slice(at, half),
            window = CeltTables.Window;
        ReadOnlySpan<short> order = shift switch
        {
            0 => CeltTables.Order480,
            1 => CeltTables.Order240,
            2 => CeltTables.Order120,
            _ => CeltTables.Order60,
        };
        Span<float> values = stackalloc float[half];
        float scale = shift switch
        {
            0 => 0.002083333f,
            1 => 0.004166667f,
            2 => 0.008333333f,
            _ => 0.016666667f,
        };
        const int Joined = (Overlap + 3) >> 2;
        for (int i = 0; i < quarter; i++)
        {
            int first = Overlap / 2 + 2 * i,
                last = half - 1 + Overlap / 2 - 2 * i;
            float real,
                imaginary;
            if (i < Joined)
            {
                float rise = window[Overlap / 2 + 2 * i],
                    fall = window[Overlap / 2 - 1 - 2 * i];
                real = fall * samples[first + half] + rise * samples[last];
                imaginary = rise * samples[first] - fall * samples[last - half];
            }
            else if (i < quarter - Joined)
            {
                (real, imaginary) = (samples[last], samples[first]);
            }
            else
            {
                int k = 2 * (i - (quarter - Joined));
                float rise = window[k],
                    fall = window[Overlap - 1 - k];
                real = -(rise * samples[first - half]) + fall * samples[last];
                imaginary = fall * samples[first] + rise * samples[last + half];
            }

            int place = 2 * order[i];
            values[place] = scale * (real * turns[i] - imaginary * turns[quarter + i]);
            values[place + 1] = scale * (imaginary * turns[i] + real * turns[quarter + i]);
        }

        TransformComplex(values, shift);
        for (int i = 0; i < quarter; i++)
        {
            float real = values[2 * i],
                imaginary = values[2 * i + 1];
            spectrum[2 * i * stride] = imaginary * turns[quarter + i] - real * turns[i];
            spectrum[(half - 1 - 2 * i) * stride] = real * turns[quarter + i] + imaginary * turns[i];
        }
    }

    private static void TransformComplex(Span<float> values, int shift)
    {
        ReadOnlySpan<byte> factors = shift switch
        {
            0 => Factors480,
            1 => Factors240,
            2 => Factors120,
            _ => Factors60,
        };
        Span<int> strides = stackalloc int[factors.Length / 2];
        int stride = 1;
        for (int i = 0; i < strides.Length; i++)
        {
            strides[i] = stride;
            stride *= factors[2 * i];
        }

        int own = 1;
        for (int i = strides.Length - 1; i >= 0; i--)
        {
            int next = i > 0 ? factors[2 * i - 1] : 1;
            stride = strides[i];
            switch (factors[2 * i])
            {
                case 2:
                    CombineTwo(values);
                    break;
                case 4 when own == 1:
                    CombineFour(values);
                    break;
                case 4:
                    CombineFour(values, stride << shift, own, stride, next);
                    break;
                case 3:
                    CombineThree(values, stride << shift, own, stride, next);
                    break;
                default:
                    CombineFive(values, stride << shift, own);
                    break;
            }

            own = next;
        }
    }

    // Two transforms of four each.
    private static void CombineTwo(Span<float> values)
    {
        const float Half = 0.7071067812f;
        for (; values.Length >= 16; values = values[16..])
        {
            Span<float> first = values[..8],
                second = values.Slice(8, 8);
            Join(first, second, 0, second[0], second[1]);
            Join(first, second, 2, (second[2] + second[3]) * Half, (second[3] - second[2]) * Half);
            Join(first, second, 4, second[5], -second[4]);
            Join(first, second, 6, (second[7] - second[6]) * Half, -(second[7] + second[6]) * Half);
        }

        static void Join(Span<float> first, Span<float> second, int at, float real, float imaginary)
        {
            second[at] = first[at] - real;
            second[at + 1] = first[at + 1] - imaginary;
            first[at] += real;
            first[at + 1] += imaginary;
        }
    }

    private static void CombineFour(Span<float> values)
    {
        for (; values.Length >= 8; values = values[8..])
        {
            Span<float> own = values[..8];
            float real = own[0] - own[4],
                imaginary = own[1] - own[5],
                sumReal = own[2] + own[6],
                sumImaginary = own[3] + own[7],
                differenceReal = own[2] - own[6],
                differenceImaginary = own[3] - own[7];
            own[0] += own[4];
            own[1] += own[5];
            own[4] = own[0] - sumReal;
            own[5] = own[1] - sumImaginary;
            own[0] += sumReal;
            own[1] += sumImaginary;
            own[2] = real + differenceImaginary;
            own[3] = imaginary - differenceReal;
            own[6] = real - differenceImaginary;
            own[7] = imaginary + differenceReal;
        }
    }

    private static void CombineFour(Span<float> values, int stride, int length, int count, int distance)
    {
        ReadOnlySpan<float> roots = CeltTables.Roots;
        for (int n = 0; n < count; n++)
        {
            Span<float> own = values.Slice(2 * n * distance, 8 * length),
                zeroth = own[..(2 * length)],
                first = own.Slice(2 * length, 2 * length),
                second = own.Slice(4 * length, 2 * length),
                third = own.Slice(6 * length, 2 * length);
            for (int k = 0, root = 0; k < 2 * length; k += 2, root += 2 * stride)
            {
                float rootReal = roots[root],
                    rootImaginary = roots[root + 1],
                    firstReal = first[k] * rootReal - first[k + 1] * rootImaginary,
                    firstImaginary = first[k] * rootImaginary + first[k + 1] * rootReal;
                rootReal = roots[2 * root];
                rootImaginary = roots[2 * root + 1];
                float secondReal = second[k] * rootReal - second[k + 1] * rootImaginary,
                    secondImaginary = second[k] * rootImaginary + second[k + 1] * rootReal;
                rootReal = roots[3 * root];
                rootImaginary = roots[3 * root + 1];
                float thirdReal = third[k] * rootReal - third[k + 1] * rootImaginary,
                    thirdImaginary = third[k] * rootImaginary + third[k + 1] * rootReal,
                    real = zeroth[k] - secondReal,
                    imaginary = zeroth[k + 1] - secondImaginary,
                    sumReal = firstReal + thirdReal,
                    sumImaginary = firstImaginary + thirdImaginary,
                    differenceReal = firstReal - thirdReal,
                    differenceImaginary = firstImaginary - thirdImaginary;
                secondReal = zeroth[k] + secondReal;
                secondImaginary = zeroth[k + 1] + secondImaginary;
                second[k] = secondReal - sumReal;
                second[k + 1] = secondImaginary - sumImaginary;
                zeroth[k] = secondReal + sumReal;
                zeroth[k + 1] = secondImaginary + sumImaginary;
                first[k] = real + differenceImaginary;
                first[k + 1] = imaginary - differenceReal;
                third[k] = real - differenceImaginary;
                third[k + 1] = imaginary + differenceReal;
            }
        }
    }

    private static void CombineThree(Span<float> values, int stride, int length, int count, int distance)
    {
        ReadOnlySpan<float> roots = CeltTables.Roots;
        float turn = roots[2 * stride * length + 1];
        for (int n = 0; n < count; n++)
        {
            Span<float> own = values.Slice(2 * n * distance, 6 * length),
                zeroth = own[..(2 * length)],
                first = own.Slice(2 * length, 2 * length),
                second = own.Slice(4 * length, 2 * length);
            for (int k = 0, root = 0; k < 2 * length; k += 2, root += 2 * stride)
            {
                float rootReal = roots[root],
                    rootImaginary = roots[root + 1],
                    firstReal = first[k] * rootReal - first[k + 1] * rootImaginary,
                    firstImaginary = first[k] * rootImaginary + first[k + 1] * rootReal;
                rootReal = roots[2 * root];
                rootImaginary = roots[2 * root + 1];
                float secondReal = second[k] * rootReal - second[k + 1] * rootImaginary,
                    secondImaginary = second[k] * rootImaginary + second[k + 1] * rootReal,
                    sumReal = firstReal + secondReal,
                    sumImaginary = firstImaginary + secondImaginary,
                    differenceReal = (firstReal - secondReal) * turn,
                    differenceImaginary = (firstImaginary - secondImaginary) * turn,
                    real = zeroth[k] - sumReal * .5f,
                    imaginary = zeroth[k + 1] - sumImaginary * .5f;
                zeroth[k] += sumReal;
                zeroth[k + 1] += sumImaginary;
                second[k] = real + differenceImaginary;
                second[k + 1] = imaginary - differenceReal;
                first[k] = real - differenceImaginary;
                first[k + 1] = imaginary + differenceReal;
            }
        }
    }

    private static void CombineFive(Span<float> values, int stride, int length)
    {
        ReadOnlySpan<float> roots = CeltTables.Roots;
        float oneReal = roots[2 * stride * length],
            oneImaginary = roots[2 * stride * length + 1],
            twoReal = roots[4 * stride * length],
            twoImaginary = roots[4 * stride * length + 1];
        Span<float> zeroth = values[..(2 * length)],
            first = values.Slice(2 * length, 2 * length),
            second = values.Slice(4 * length, 2 * length),
            third = values.Slice(6 * length, 2 * length),
            fourth = values.Slice(8 * length, 2 * length);
        for (int k = 0, root = 0; k < 2 * length; k += 2, root += 2 * stride)
        {
            (float aReal, float aImaginary) = Turn(first, k, roots, root);
            (float bReal, float bImaginary) = Turn(second, k, roots, 2 * root);
            (float cReal, float cImaginary) = Turn(third, k, roots, 3 * root);
            (float dReal, float dImaginary) = Turn(fourth, k, roots, 4 * root);
            float real = zeroth[k],
                imaginary = zeroth[k + 1],
                outerReal = aReal + dReal,
                outerImaginary = aImaginary + dImaginary,
                outerRealDifference = aReal - dReal,
                outerImaginaryDifference = aImaginary - dImaginary,
                innerReal = bReal + cReal,
                innerImaginary = bImaginary + cImaginary,
                innerRealDifference = bReal - cReal,
                innerImaginaryDifference = bImaginary - cImaginary;
            zeroth[k] = real + (outerReal + innerReal);
            zeroth[k + 1] = imaginary + (outerImaginary + innerImaginary);
            float baseReal = real + (outerReal * oneReal + innerReal * twoReal),
                baseImaginary = imaginary + (outerImaginary * oneReal + innerImaginary * twoReal),
                turnedReal = outerImaginaryDifference * oneImaginary + innerImaginaryDifference * twoImaginary,
                turnedImaginary = -(outerRealDifference * oneImaginary + innerRealDifference * twoImaginary);
            first[k] = baseReal - turnedReal;
            first[k + 1] = baseImaginary - turnedImaginary;
            fourth[k] = baseReal + turnedReal;
            fourth[k + 1] = baseImaginary + turnedImaginary;
            baseReal = real + (outerReal * twoReal + innerReal * oneReal);
            baseImaginary = imaginary + (outerImaginary * twoReal + innerImaginary * oneReal);
            turnedReal = innerImaginaryDifference * oneImaginary - outerImaginaryDifference * twoImaginary;
            turnedImaginary = outerRealDifference * twoImaginary - innerRealDifference * oneImaginary;
            second[k] = baseReal + turnedReal;
            second[k + 1] = baseImaginary + turnedImaginary;
            third[k] = baseReal - turnedReal;
            third[k + 1] = baseImaginary - turnedImaginary;
        }

        static (float Real, float Imaginary) Turn(Span<float> own, int at, ReadOnlySpan<float> roots, int root)
        {
            float rootReal = roots[root],
                rootImaginary = roots[root + 1];
            return (own[at] * rootReal - own[at + 1] * rootImaginary, own[at] * rootImaginary + own[at + 1] * rootReal);
        }
    }
}
