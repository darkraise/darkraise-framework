using System.Reflection;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests.Verification;

[Portable]
public sealed class HardwareFingerprintTests
{
    [Fact]
    public void TheCurrentMachine_ReportsItsMemoryAndProcessor()
    {
        var current = HardwareFingerprint.Current();

        Assert.True(current.RamBytes > 0, current.Describe());
        Assert.NotEmpty(current.CpuBrand);
        // "unknown" is the brand only where no x86 CPUID exists to read one, so on x86 it would mean the read failed.
        if (X86Base.IsSupported)
            Assert.NotEqual("unknown", current.CpuBrand);
        else
            Assert.Equal("unknown", current.CpuBrand);
    }

    [Fact]
    public void AReferenceNoMachineReaches_DoesNotMatch()
    {
        Assert.False(HardwareFingerprint.Current().Matches(new ReferenceFingerprint(".*", long.MaxValue, 0)));
    }

    [Fact]
    public void TheTestingAssembly_DeclaresNoPlatformInvokeMethods()
    {
        const BindingFlags everyMethod =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;

        string[] offenders = typeof(HardwareFingerprint)
            .Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(everyMethod).Select(method => (type, method)))
            .Where(pair => (pair.method.Attributes & MethodAttributes.PinvokeImpl) != 0)
            .Select(pair => $"{pair.type.FullName}.{pair.method.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "Darkraise.Imaging.Testing loads on Linux and macOS; these methods call native code:\n" + string.Join("\n", offenders)
        );
    }
}
