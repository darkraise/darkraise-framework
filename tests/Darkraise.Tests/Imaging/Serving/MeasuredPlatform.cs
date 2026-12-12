using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Serving;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

// Serving's memory tables were measured on linux-x64; other platforms' readings are an open owner question (register
// row 15), so the tests that check a table against a fresh measure run only there.
internal static class MeasuredPlatform
{
    public static bool IsDebugBuild =>
        typeof(ImageServer).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    public static void SkipUnlessLinuxX64() =>
        Assert.SkipUnless(
            OperatingSystem.IsLinux()
                && RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64,
            "Serving's memory tables are measured on linux-x64 (register row 15 of "
                + $"docs/dforge/registers/2026-12-11-serving-pipeline.md); this host is {RuntimeInformation.RuntimeIdentifier}"
        );
}
