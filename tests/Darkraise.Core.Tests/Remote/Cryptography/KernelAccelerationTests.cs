using System.Runtime.Intrinsics.X86;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Tests.Remote.Cryptography;

public sealed class KernelAccelerationTests
{
    // SshAlgorithms.Modern puts AES-GCM first where this says yes. A native build is made for processors without these
    // instructions too, and has to ask the one it runs on, or its connections would take the slower cipher: CI runs this test in
    // such a build.
    [Fact]
    public void The_processors_AES_is_seen_in_every_build()
    {
        Assert.SkipUnless(X86Base.IsSupported, "Only an x86 processor is asked here.");

        // CPUID 1: bit 25 of ECX, "AESNI" (Intel's manual, volume 2A).
        bool hasAes = (X86Base.CpuId(1, 0).Ecx & (1 << 25)) != 0;

        Assert.Equal(hasAes, KernelAcceleration.Aes);
    }
}
