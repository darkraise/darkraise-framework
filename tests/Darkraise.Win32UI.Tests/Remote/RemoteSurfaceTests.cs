using System.Reflection;
using Darkraise.Tests.Remote.Surface;
using Darkraise.Win32UI.Remote;
using Darkraise.Win32UI.Tests.Remote.Surface;

namespace Darkraise.Win32UI.Tests.Remote;

// The rules S1 to S11 of the Remote module's README, "The public face", hold for its Windows half too.
public sealed class RemoteSurfaceTests
{
    private const string Root = "Darkraise.Win32UI.Remote";

    private static readonly Assembly WindowsHalf = typeof(SerialTerminal).Assembly;

    [Fact]
    public void The_public_types_keep_the_rules_of_the_module() => Assert.Empty(RemoteSurfaceRules.Faults(WindowsHalf, Root));

    // A scan that sees no type finds no fault.
    [Fact]
    public void The_rules_see_the_types_of_the_half()
    {
        IReadOnlyList<Type> seen = RemoteSurfaceRules.Types(WindowsHalf, Root);
        Assert.Contains(typeof(SerialTerminal), seen);
        Assert.Contains(typeof(SerialTerminalOptions), seen);
        Assert.Contains(typeof(PageantConnector), seen);
        Assert.Contains(typeof(WindowsSecretStore), seen);
    }

    // The rules know the module's own types by its assembly, which has another name in each of the builds.
    [Fact]
    public void A_type_that_breaks_the_rules_is_found_in_the_half_too() =>
        Assert.Equal(
            ["S1 SerialBroken", "S10 SerialBroken.Ask(confirm)", "S2 SerialBroken.OpenAsync", "S4 SerialBroken.Received"],
            RemoteSurfaceRules
                .Faults(typeof(SerialBroken).Assembly, typeof(SerialBroken).Namespace!)
                .Select(static fault => fault[..fault.IndexOf(':', StringComparison.Ordinal)])
        );
}
