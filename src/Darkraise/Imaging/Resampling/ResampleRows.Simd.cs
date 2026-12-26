using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Resampling;

// The vector forms: each does as much of the row as fills whole vectors and returns how many samples that was.
internal static partial class ResampleRows
{
    private static int FromBytesV256(ReadOnlySpan<byte> samples, Span<float> values)
    {
        ref byte from = ref MemoryMarshal.GetReference(samples[..values.Length]);
        ref float into = ref MemoryMarshal.GetReference(values);
        int i = 0;
        for (; i + 8 <= values.Length; i += 8)
        {
            Vector256<uint> wide = Vector256.WidenLower(
                Vector128
                    .WidenLower(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref from, i))).AsByte())
                    .ToVector256Unsafe()
            );
            (Vector256.ConvertToSingle(wide.AsInt32()) / 255f).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int FromWordsV256(ReadOnlySpan<ushort> samples, Span<float> values)
    {
        ref ushort from = ref MemoryMarshal.GetReference(samples[..values.Length]);
        ref float into = ref MemoryMarshal.GetReference(values);
        int i = 0;
        for (; i + 8 <= values.Length; i += 8)
        {
            Vector256<uint> wide = Vector256.WidenLower(Vector128.LoadUnsafe(ref from, (nuint)i).ToVector256Unsafe());
            (Vector256.ConvertToSingle(wide.AsInt32()) / 65535f).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int PremultiplyV256(Span<float> values, int alpha)
    {
        ref float at = ref MemoryMarshal.GetReference(values);
        Vector256<int> spread = alpha == 0 ? Vector256.Create(0, 0, 0, 0, 4, 4, 4, 4) : Vector256.Create(3, 3, 3, 3, 7, 7, 7, 7);
        Vector256<float> kept = (
            alpha == 0 ? Vector256.Create(-1, 0, 0, 0, -1, 0, 0, 0) : Vector256.Create(0, 0, 0, -1, 0, 0, 0, -1)
        ).AsSingle();
        int i = 0;
        for (; i + 8 <= values.Length; i += 8)
        {
            Vector256<float> pixels = Vector256.LoadUnsafe(ref at, (nuint)i);
            Vector256<float> alphas = Vector256.Shuffle(pixels, spread);
            Vector256.ConditionalSelect(kept, pixels, pixels * alphas).StoreUnsafe(ref at, (nuint)i);
        }

        return i;
    }

    private static int UnpremultiplyV256(Span<float> values, int alpha)
    {
        ref float at = ref MemoryMarshal.GetReference(values);
        Vector256<int> spread = alpha == 0 ? Vector256.Create(0, 0, 0, 0, 4, 4, 4, 4) : Vector256.Create(3, 3, 3, 3, 7, 7, 7, 7);
        Vector256<float> kept = (
            alpha == 0 ? Vector256.Create(-1, 0, 0, 0, -1, 0, 0, 0) : Vector256.Create(0, 0, 0, -1, 0, 0, 0, -1)
        ).AsSingle();
        int i = 0;
        for (; i + 8 <= values.Length; i += 8)
        {
            Vector256<float> pixels = Vector256.LoadUnsafe(ref at, (nuint)i);
            Vector256<float> alphas = Vector256.Shuffle(pixels, spread);
            Vector256<float> colours = Vector256.AndNot(pixels / alphas, Vector256.Equals(alphas, Vector256<float>.Zero));
            Vector256.ConditionalSelect(kept, pixels, colours).StoreUnsafe(ref at, (nuint)i);
        }

        return i;
    }

    private static int ToBytesV256(ReadOnlySpan<float> values, Span<byte> samples)
    {
        ref float from = ref MemoryMarshal.GetReference(values);
        ref byte into = ref MemoryMarshal.GetReference(samples[..values.Length]);
        int i = 0;
        for (; i + 16 <= values.Length; i += 16)
        {
            Vector256<ushort> words = Vector256.Narrow(
                LevelsV256(Vector256.LoadUnsafe(ref from, (nuint)i), 255f),
                LevelsV256(Vector256.LoadUnsafe(ref from, (nuint)i + 8), 255f)
            );
            Vector128.Narrow(words.GetLower(), words.GetUpper()).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int ToWordsV256(ReadOnlySpan<float> values, Span<ushort> samples)
    {
        ref float from = ref MemoryMarshal.GetReference(values);
        ref ushort into = ref MemoryMarshal.GetReference(samples[..values.Length]);
        int i = 0;
        for (; i + 16 <= values.Length; i += 16)
        {
            Vector256
                .Narrow(
                    LevelsV256(Vector256.LoadUnsafe(ref from, (nuint)i), 65535f),
                    LevelsV256(Vector256.LoadUnsafe(ref from, (nuint)i + 8), 65535f)
                )
                .StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    // Both comparisons are false for a NaN, which so becomes 0.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> LevelsV256(Vector256<float> values, float max)
    {
        Vector256<float> one = Vector256<float>.One;
        values = values & Vector256.GreaterThan(values, Vector256<float>.Zero);
        values = Vector256.ConditionalSelect(Vector256.LessThan(values, one), values, one);
        return Vector256.ConvertToInt32Native(Vector256.Round(values * max)).AsUInt32();
    }

    private static int FromBytesV128(ReadOnlySpan<byte> samples, Span<float> values)
    {
        ref byte from = ref MemoryMarshal.GetReference(samples[..values.Length]);
        ref float into = ref MemoryMarshal.GetReference(values);
        int i = 0;
        for (; i + 4 <= values.Length; i += 4)
        {
            Vector128<uint> wide = Vector128.WidenLower(
                Vector128.WidenLower(
                    Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref from, i))).AsByte()
                )
            );
            (Vector128.ConvertToSingle(wide.AsInt32()) / 255f).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int FromWordsV128(ReadOnlySpan<ushort> samples, Span<float> values)
    {
        ref ushort from = ref MemoryMarshal.GetReference(samples[..values.Length]);
        ref float into = ref MemoryMarshal.GetReference(values);
        int i = 0;
        for (; i + 4 <= values.Length; i += 4)
        {
            Vector128<uint> wide = Vector128.WidenLower(
                Vector128
                    .CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref from, i))))
                    .AsUInt16()
            );
            (Vector128.ConvertToSingle(wide.AsInt32()) / 65535f).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int PremultiplyV128(Span<float> values, int alpha)
    {
        ref float at = ref MemoryMarshal.GetReference(values);
        Vector128<int> spread = alpha == 0 ? Vector128.Create(0) : Vector128.Create(3);
        Vector128<float> kept = (alpha == 0 ? Vector128.Create(-1, 0, 0, 0) : Vector128.Create(0, 0, 0, -1)).AsSingle();
        int i = 0;
        for (; i + 4 <= values.Length; i += 4)
        {
            Vector128<float> pixels = Vector128.LoadUnsafe(ref at, (nuint)i);
            Vector128<float> alphas = Vector128.Shuffle(pixels, spread);
            Vector128.ConditionalSelect(kept, pixels, pixels * alphas).StoreUnsafe(ref at, (nuint)i);
        }

        return i;
    }

    private static int UnpremultiplyV128(Span<float> values, int alpha)
    {
        ref float at = ref MemoryMarshal.GetReference(values);
        Vector128<int> spread = alpha == 0 ? Vector128.Create(0) : Vector128.Create(3);
        Vector128<float> kept = (alpha == 0 ? Vector128.Create(-1, 0, 0, 0) : Vector128.Create(0, 0, 0, -1)).AsSingle();
        int i = 0;
        for (; i + 4 <= values.Length; i += 4)
        {
            Vector128<float> pixels = Vector128.LoadUnsafe(ref at, (nuint)i);
            Vector128<float> alphas = Vector128.Shuffle(pixels, spread);
            Vector128<float> colours = Vector128.AndNot(pixels / alphas, Vector128.Equals(alphas, Vector128<float>.Zero));
            Vector128.ConditionalSelect(kept, pixels, colours).StoreUnsafe(ref at, (nuint)i);
        }

        return i;
    }

    private static int ToBytesV128(ReadOnlySpan<float> values, Span<byte> samples)
    {
        ref float from = ref MemoryMarshal.GetReference(values);
        ref byte into = ref MemoryMarshal.GetReference(samples[..values.Length]);
        int i = 0;
        for (; i + 16 <= values.Length; i += 16)
        {
            Vector128<ushort> low = Vector128.Narrow(
                LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i), 255f),
                LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i + 4), 255f)
            );
            Vector128<ushort> high = Vector128.Narrow(
                LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i + 8), 255f),
                LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i + 12), 255f)
            );
            Vector128.Narrow(low, high).StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    private static int ToWordsV128(ReadOnlySpan<float> values, Span<ushort> samples)
    {
        ref float from = ref MemoryMarshal.GetReference(values);
        ref ushort into = ref MemoryMarshal.GetReference(samples[..values.Length]);
        int i = 0;
        for (; i + 8 <= values.Length; i += 8)
        {
            Vector128
                .Narrow(
                    LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i), 65535f),
                    LevelsV128(Vector128.LoadUnsafe(ref from, (nuint)i + 4), 65535f)
                )
                .StoreUnsafe(ref into, (nuint)i);
        }

        return i;
    }

    // Both comparisons are false for a NaN, which so becomes 0.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> LevelsV128(Vector128<float> values, float max)
    {
        Vector128<float> one = Vector128<float>.One;
        values = values & Vector128.GreaterThan(values, Vector128<float>.Zero);
        values = Vector128.ConditionalSelect(Vector128.LessThan(values, one), values, one);
        return Vector128.ConvertToInt32Native(Vector128.Round(values * max)).AsUInt32();
    }
}
