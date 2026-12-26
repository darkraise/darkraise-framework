using System.Reflection;
using Darkraise.Tests.Remote.Surface;
using Darkraise.Win32UI.Remote;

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
}
