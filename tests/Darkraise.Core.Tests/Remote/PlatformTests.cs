using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Darkraise.Tests.Remote;

// A reporter: each run's journal records what the platform offers the key exchange kernels, so a gap between the JIT
// and NativeAOT runs, or between runners, can be read from CI without a rerun.
public sealed class PlatformTests(ITestOutputHelper output)
{
    [Fact]
    public void Platform_reports_what_the_kernels_depend_on()
    {
        bool mlKem = MLKem.IsSupported;
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"platform: MLKem.IsSupported={Lower(mlKem)}; os={RuntimeInformation.OSDescription}; arch={RuntimeInformation.ProcessArchitecture}; dynamicCode={Lower(RuntimeFeature.IsDynamicCodeSupported)}"
        );
        output.WriteLine(line);

        Match match = Regex.Match(
            line,
            "^platform: MLKem.IsSupported=(true|false); os=[^;]+; arch=[A-Za-z0-9]+; dynamicCode=(true|false)$",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );
        Assert.True(match.Success, line);
        Assert.Equal(Lower(mlKem), match.Groups[1].Value);
    }

    private static string Lower(bool value) => value ? "true" : "false";
}
