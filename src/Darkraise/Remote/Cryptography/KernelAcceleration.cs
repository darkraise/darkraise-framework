using System.Runtime.Intrinsics;
using ArmAes = System.Runtime.Intrinsics.Arm.Aes;
using X86Aes = System.Runtime.Intrinsics.X86.Aes;

namespace Darkraise.Remote.Cryptography;

internal enum KernelWidth
{
    Scalar = 0,
    V128 = 1,
    V256 = 2,
}

// What the processor offers the module's kernels. This is the module's one reader of the acceleration flags: a kernel picks
// its path by Width, and a test reaches each path by its own name whatever the processor has.
internal static class KernelAcceleration
{
    // The widest vectors the running code may use. A NativeAOT build without an instruction set of its own has 128-bit
    // ones at most, whatever the processor offers. The vector paths write words as they lie in memory, so a big-endian
    // processor takes the scalar ones.
    internal static KernelWidth Width { get; } =
        !BitConverter.IsLittleEndian ? KernelWidth.Scalar
        : Vector256.IsHardwareAccelerated ? KernelWidth.V256
        : Vector128.IsHardwareAccelerated ? KernelWidth.V128
        : KernelWidth.Scalar;

    // Whether the processor has AES instructions, which the platform's AES then uses: with them AES-GCM outruns
    // ChaCha20-Poly1305, without them it is far slower.
    internal static bool Aes { get; } = X86Aes.IsSupported || ArmAes.IsSupported;
}
