using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Audio.Aac;

/// <summary>Splits sound into 32 frequencies, and makes sound of 64: the filters of ISO/IEC 14496-3, 4.6.18.4.</summary>
internal static class SbrFilters
{
    /// <summary>How many frequencies the sound is split into, and how many samples a step has.</summary>
    internal const int Bands = 32;

    /// <summary>How many it is made of.</summary>
    internal const int AllBands = 64;

    /// <summary>How many samples of the past the splitting needs.</summary>
    internal const int Past = 288;

    /// <summary>How many numbers the making keeps.</summary>
    internal const int Memory = 1280;

    private static readonly float[] s_window = Window();

    // By frequency, then by sample.
    private static readonly float[] s_splitCos = Wave(
        Bands,
        AllBands,
        (k, n) => 2 * Math.Cos(Math.PI / 32 * (k + 0.5) * (n - 0.25))
    );
    private static readonly float[] s_splitSin = Wave(
        Bands,
        AllBands,
        (k, n) => 2 * Math.Sin(Math.PI / 32 * (k + 0.5) * (n - 0.25))
    );

    // By sample, then by frequency.
    private static readonly float[] s_joinCos = Wave(
        AllBands,
        AllBands,
        (n, k) => Math.Cos(Math.PI / 64 * (k + 0.5) * (n + 0.5)) / 64
    );
    private static readonly float[] s_joinSin = Wave(
        AllBands,
        AllBands,
        (n, k) => Math.Sin(Math.PI / 64 * (k + 0.5) * (n + 0.5)) / 64
    );

    /// <summary>Splits 32 samples.</summary>
    /// <param name="sound">The 288 samples before, and the 32.</param>
    /// <param name="real">The frequencies.</param>
    /// <param name="imaginary">The same, a quarter of a wave later.</param>
    internal static void Split(ReadOnlySpan<float> sound, Span<float> real, Span<float> imaginary)
    {
        sound = sound[..(Past + Bands)];
        Span<float> folded = stackalloc float[AllBands];
        folded.Clear();
        for (int i = 0; i < sound.Length; i++)
            folded[i & 63] += sound[^(i + 1)] * s_window[2 * i];
        for (int k = 0; k < Bands; k++)
        {
            real[k] = Dot(folded, s_splitCos.AsSpan(k * AllBands, AllBands));
            imaginary[k] = Dot(folded, s_splitSin.AsSpan(k * AllBands, AllBands));
        }
    }

    /// <summary>Makes 64 samples.</summary>
    /// <param name="real">The frequencies.</param>
    /// <param name="imaginary">The same, a quarter of a wave later.</param>
    /// <param name="memory">What is kept of the samples before.</param>
    /// <param name="sound">The samples.</param>
    internal static void Join(ReadOnlySpan<float> real, ReadOnlySpan<float> imaginary, float[] memory, Span<float> sound)
    {
        Array.Copy(memory, 0, memory, 128, Memory - 128);
        for (int n = 0; n < AllBands; n++)
        {
            float even = Dot(real, s_joinCos.AsSpan(n * AllBands, AllBands)),
                odd = Dot(imaginary, s_joinSin.AsSpan(n * AllBands, AllBands));
            memory[n] = odd - even;
            memory[127 - n] = odd + even;
        }

        for (int j = 0; j < AllBands; j++)
        {
            float sum = 0;
            for (int i = 0; i < 5; i++)
                sum += memory[256 * i + j] * s_window[128 * i + j] + memory[256 * i + 192 + j] * s_window[128 * i + 64 + j];
            sound[j] = sum;
        }
    }

    // Always in four sums twice, so that every machine rounds alike.
    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        ReadOnlySpan<Vector4> left = MemoryMarshal.Cast<float, Vector4>(a[..AllBands]),
            right = MemoryMarshal.Cast<float, Vector4>(b[..AllBands]);
        Vector4 one = Vector4.Zero,
            two = Vector4.Zero;
        for (int i = 0; i + 1 < left.Length && i + 1 < right.Length; i += 2)
        {
            one += left[i] * right[i];
            two += left[i + 1] * right[i + 1];
        }

        return Vector4.Dot(one + two, Vector4.One);
    }

    private static float[] Window()
    {
        ReadOnlySpan<float> half = SbrTables.Window;
        float[] window = new float[640];
        for (int i = 0; i <= 320; i++)
            window[i] = half[i];
        for (int i = 321; i < 640; i++)
            window[i] = i is 384 or 512 ? -half[640 - i] : half[640 - i];
        return window;
    }

    private static float[] Wave(int rows, int columns, Func<int, int, double> value)
    {
        float[] wave = new float[rows * columns];
        for (int i = 0; i < wave.Length; i++)
            wave[i] = (float)value(i / columns, i % columns);
        return wave;
    }
}
