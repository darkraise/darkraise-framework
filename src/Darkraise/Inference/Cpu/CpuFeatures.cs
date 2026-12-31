using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace Darkraise.Inference.Cpu;

/// <summary>What the processor and the running code offer.</summary>
internal static class CpuFeatures
{
    static CpuFeatures()
    {
        // The kernels read files' numbers and packed rows as they lie in memory.
        Best =
            !BitConverter.IsLittleEndian ? CpuTier.Scalar
            : Avx512BW.IsSupported ? CpuTier.V512
            : Avx2.IsSupported && Fma.IsSupported ? CpuTier.V256
            : Vector128.IsHardwareAccelerated && (Ssse3.IsSupported || AdvSimd.Arm64.IsSupported) ? CpuTier.V128
            : CpuTier.Scalar;
        Name = $"{RuntimeInformation.ProcessArchitecture} processor";
        if (!X86Base.IsSupported)
            return;

        // A program that was compiled without these instructions is told that they are not supported, whatever the processor
        // has, so the processor itself is asked.
        const int fma = 1 << 12,
            savedBySystem = 1 << 27,
            avx = 1 << 28,
            avx2 = 1 << 5;
        const int first = fma | savedBySystem | avx;
        if (X86Base.CpuId(0, 0).Eax >= 7)
            HasAvx2 = (X86Base.CpuId(1, 0).Ecx & first) == first && (X86Base.CpuId(7, 0).Ebx & avx2) != 0;

        const int extended = unchecked((int)0x80000000);
        if ((uint)X86Base.CpuId(extended, 0).Eax < unchecked((uint)extended + 4))
            return;
        Span<int> brand = stackalloc int[12];
        for (int part = 0; part < 3; part++)
            (brand[part * 4], brand[part * 4 + 1], brand[part * 4 + 2], brand[part * 4 + 3]) = X86Base.CpuId(
                extended + 2 + part,
                0
            );
        string name = Encoding.ASCII.GetString(MemoryMarshal.AsBytes(brand)).Trim('\0', ' ');
        if (name.Length > 0)
            Name = name;
    }

    /// <summary>The widest kernels that the running code can use.</summary>
    internal static CpuTier Best { get; }

    /// <summary>The processor's own name where it tells one.</summary>
    internal static string Name { get; }

    /// <summary>Whether the processor has AVX2 and FMA, even when this program was compiled without them.</summary>
    internal static bool HasAvx2 { get; }

    /// <summary>The text of <see cref="ComputeDevice.Details"/>.</summary>
    internal static string Describe(CpuTier tier, int threads)
    {
        string width = tier switch
        {
            CpuTier.V128 => "128-bit",
            CpuTier.V256 => "256-bit",
            CpuTier.V512 => "512-bit",
            _ => "no vectors",
        };
        string details = $"{width}, {threads} {(threads == 1 ? "thread" : "threads")}";
        return HasAvx2 && Best < CpuTier.V256
            ? $"{details}; the processor has AVX2, but the program does not use it: "
                + "publish it with <IlcInstructionSet>x86-64-v3</IlcInstructionSet> to make it several times as fast"
            : details;
    }
}
