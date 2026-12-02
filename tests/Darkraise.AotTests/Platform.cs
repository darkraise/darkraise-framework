using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.AotTests;

internal readonly record struct IsaFlag(string Name, bool Supported);

internal sealed record Platform(string RuntimeIdentifier, bool Vector128, bool Vector256, IReadOnlyList<IsaFlag> Isa)
{
    public static Platform Current()
    {
        IsaFlag[] isa = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => [new("Ssse3", Ssse3.IsSupported), new("Sse41", Sse41.IsSupported), new("Avx2", Avx2.IsSupported)],
            Architecture.Arm64 => [new("AdvSimd", AdvSimd.IsSupported), new("AdvSimd.Arm64", AdvSimd.Arm64.IsSupported)],
            _ => [],
        };
        return new Platform(
            RuntimeInformation.RuntimeIdentifier,
            System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated,
            System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated,
            isa
        );
    }

    public string Describe(int checks)
    {
        string isa = Isa.Count == 0 ? "" : string.Join(' ', Isa.Select(f => f.Name + Sign(f.Supported))) + ", ";
        return $"darkraise-aot: {RuntimeIdentifier}, Vector128{Sign(Vector128)} Vector256{Sign(Vector256)}, {isa}{checks} checks";
    }

    private static char Sign(bool value) => value ? '+' : '-';
}
