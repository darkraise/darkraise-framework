using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;

namespace RemoteCryptoSpike;

internal static class Probe
{
    public static int Run()
    {
        Print("MLKem", MLKem.IsSupported);
        Print("ChaCha20Poly1305", ChaCha20Poly1305.IsSupported);
        Print("SHA3_256", SHA3_256.IsSupported);
        Print("SHA3_512", SHA3_512.IsSupported);
        Print("Shake128", Shake128.IsSupported);
        Print("Shake256", Shake256.IsSupported);
        Print("Vector128", Vector128.IsHardwareAccelerated);
        Print("Vector256", Vector256.IsHardwareAccelerated);
        Print("Vector512", Vector512.IsHardwareAccelerated);
        Print("Avx2", Avx2.IsSupported);
        Print("Bmi2", Bmi2.X64.IsSupported);
        Console.WriteLine($"runtime={RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"os={RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture}");
        Print("aot", !RuntimeFeature.IsDynamicCodeSupported);
        return 0;
    }

    private static void Print(string key, bool value) => Console.WriteLine($"{key}={(value ? "true" : "false")}");
}
