using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace Darkraise.Imaging.Benchmarks;

public sealed partial class HardwareFingerprint
{
    public string CpuBrand { get; }
    public long RamBytes { get; }
    public int OsBuild { get; }

    private HardwareFingerprint(string cpu, long ram, int build)
    {
        CpuBrand = cpu;
        RamBytes = ram;
        OsBuild = build;
    }

    public static HardwareFingerprint Current()
    {
        long ram = 0;
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref status))
            ram = (long)status.ullTotalPhys;
        int build = int.TryParse(
            RuntimeInformation.OSDescription.Split(' ').LastOrDefault()?.Split('.').LastOrDefault(),
            out var b
        )
            ? b
            : 0;
        return new HardwareFingerprint(CpuBrandString(), ram, build);
    }

    public bool Matches(ReferenceFingerprint reference) =>
        RamBytes >= reference.MinRamBytes
        && OsBuild >= reference.MinOsBuild
        && Regex.IsMatch(CpuBrand, reference.CpuBrandRegex, RegexOptions.IgnoreCase);

    public string Describe() => $"cpu='{CpuBrand}' ram={RamBytes / (1024 * 1024 * 1024)}GiB osBuild={OsBuild}";

    private static string CpuBrandString()
    {
        // CPUID leaves 0x80000002..0x80000004 hold the 48-char brand string — in-box, AOT-safe,
        // no registry/WMI and no package on the plain net10.0 harness (doc 14 §Benchmark harness NFR-01 pin).
        if (!X86Base.IsSupported)
            return "unknown";
        var sb = new StringBuilder(48);
        for (int leaf = unchecked((int)0x80000002); leaf <= unchecked((int)0x80000004); leaf++)
        {
            var (eax, ebx, ecx, edx) = X86Base.CpuId(leaf, 0);
            foreach (int reg in stackalloc[] { eax, ebx, ecx, edx })
                for (int b = 0; b < 4; b++)
                {
                    char ch = (char)((reg >> (b * 8)) & 0xFF);
                    if (ch != '\0')
                        sb.Append(ch);
                }
        }
        return sb.ToString().Trim();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys,
            ullAvailPhys,
            ullTotalPageFile,
            ullAvailPageFile,
            ullTotalVirtual,
            ullAvailVirtual,
            ullAvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
