using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ArmAes = System.Runtime.Intrinsics.Arm.Aes;

namespace Darkraise.IO;

// IEEE 802.3 CRC-32 (reflected, polynomial 0xEDB88320) — the ZIP/PNG variant. Recorded per stored tile in the
// manifest tile map so a reader can verify a chunk slice before decoding it (doc 10 §The .dfp container). The
// same algorithm the recovery store (doc 11) shares, kept table-driven and allocation-free.
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static bool CanFold => Pclmulqdq.IsSupported || ArmAes.IsSupported;

    public static uint Compute(ReadOnlySpan<byte> data) => Update(0xFFFFFFFFu, data) ^ 0xFFFFFFFFu;

    /// <summary>The CRC of <paramref name="first"/> followed by <paramref name="second"/>, without joining them.</summary>
    public static uint Compute(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        Update(Update(0xFFFFFFFFu, first), second) ^ 0xFFFFFFFFu;

    /// <summary>Folds data into a running CRC that is not yet inverted: start from 0xFFFFFFFF and invert the end.</summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        if (data.Length >= 64 && CanFold)
            return UpdateIsa(crc, data);
        return UpdateScalar(crc, data);
    }

    public static uint UpdateScalar(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
            crc = (crc >> 8) ^ Table[(crc ^ b) & 0xFF];
        return crc;
    }

    // Four lanes of 16 bytes are each carried 64 bytes on by a carry-less multiplication with x^(512+64) and x^512 modulo the
    // polynomial, then joined with x^(128+64) and x^128 (Gopal et al., "Fast CRC Computation for Generic Polynomials Using
    // PCLMULQDQ Instruction", Intel 2009, its constants for the reflected polynomial). The 16 bytes that are left have the
    // CRC of all that went into them.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static uint UpdateIsa(uint crc, ReadOnlySpan<byte> data)
    {
        if (!CanFold || data.Length < 64)
            return UpdateScalar(crc, data);

        ref byte from = ref MemoryMarshal.GetReference(data);
        Vector128<ulong> by64 = Vector128.Create(0x154442BD4UL, 0x1C6E41596UL),
            by16 = Vector128.Create(0x1751997D0UL, 0x0CCAA009EUL);
        Vector128<ulong> a = Load(ref from, 0) ^ Vector128.CreateScalar(crc).AsUInt64(),
            b = Load(ref from, 16),
            c = Load(ref from, 32),
            d = Load(ref from, 48);
        int at = 64;
        for (; at <= data.Length - 64; at += 64)
        {
            a = Fold(a, by64) ^ Load(ref from, at);
            b = Fold(b, by64) ^ Load(ref from, at + 16);
            c = Fold(c, by64) ^ Load(ref from, at + 32);
            d = Fold(d, by64) ^ Load(ref from, at + 48);
        }
        a = Fold(a, by16) ^ b;
        a = Fold(a, by16) ^ c;
        a = Fold(a, by16) ^ d;
        for (; at <= data.Length - 16; at += 16)
            a = Fold(a, by16) ^ Load(ref from, at);

        Span<byte> rest = stackalloc byte[16];
        a.AsByte().CopyTo(rest);
        return UpdateScalar(UpdateScalar(0, rest), data[at..]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Load(ref byte from, int at) => Vector128.LoadUnsafe(ref from, (nuint)at).AsUInt64();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Fold(Vector128<ulong> lane, Vector128<ulong> by) =>
        Pclmulqdq.IsSupported
            ? Pclmulqdq.CarrylessMultiply(lane, by, 0x00) ^ Pclmulqdq.CarrylessMultiply(lane, by, 0x11)
            : ArmAes.PolynomialMultiplyWideningLower(lane.GetLower(), by.GetLower())
                ^ ArmAes.PolynomialMultiplyWideningUpper(lane, by);

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
