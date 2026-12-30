using Darkraise.Remote.Sample;

namespace Darkraise.Tests.Remote.Sample;

public sealed class ConnectArgumentsTests
{
    [Fact]
    public void Parse_EveryOption_IsKept()
    {
        string agent = OperatingSystem.IsWindows() ? @"\\.\pipe\agent" : "/run/agent";
        string line = $"connect web --legacy --known-hosts hosts --config config --agent {agent} --key key --port 2222 --user u";

        ConnectArguments? arguments = ConnectArguments.Parse(line.Split(' '), out string reason);

        Assert.Equal("", reason);
        Assert.NotNull(arguments);
        Assert.Equal(("web", "u", 2222), (arguments.Host.Host, arguments.Host.UserName, arguments.Host.Port));
        Assert.Equal(("key", "config", "hosts"), (arguments.KeyFile, arguments.Configuration, arguments.KnownHosts));
        Assert.NotNull(arguments.Agent);
        Assert.True(arguments.IsLegacy);
    }

    [Fact]
    public void Parse_TheHostAlone_LeavesTheRestToTheFiles()
    {
        ConnectArguments? arguments = ConnectArguments.Parse(["connect", "::1"], out string reason);

        Assert.Equal("", reason);
        Assert.NotNull(arguments);
        Assert.Equal(("::1", null, null), (arguments.Host.Host, arguments.Host.UserName, arguments.Host.Port));
        Assert.Equal((null, null, null), (arguments.KeyFile, arguments.Configuration, arguments.KnownHosts));
        Assert.Null(arguments.Agent);
        Assert.False(arguments.IsLegacy);
    }

    [Theory]
    [InlineData("connect", "the host is missing")]
    [InlineData("connect ", "argument 2 is not the name or the address of a host")]
    [InlineData("connect --user u", "argument 3 is not one of the options")]
    [InlineData("connect --legacy", "argument 2 is not the name or the address of a host")]
    [InlineData("connect a/b", "argument 2 is not the name or the address of a host")]
    [InlineData("connect h secret-x", "argument 3 is not one of the options")]
    [InlineData("connect h --password secret-x", "argument 3 is not one of the options")]
    [InlineData("connect h --user", "--user has no value")]
    [InlineData("connect h --user ", "--user has no value")]
    [InlineData("connect h --user -u", "--user is not the name of a user")]
    [InlineData("connect h --user u --user u", "--user is there twice")]
    [InlineData("connect h --legacy --legacy", "--legacy is there twice")]
    [InlineData("connect h --port 0", "--port is not a number from 1 to 65535")]
    [InlineData("connect h --port ssh", "--port is not a number from 1 to 65535")]
    public void Parse_AWrongCommandLine_SaysWhyAndRepeatsNoArgument(string commandLine, string expected)
    {
        ConnectArguments? arguments = ConnectArguments.Parse(commandLine.Split(' '), out string reason);

        Assert.Null(arguments);
        Assert.Equal(expected, reason);
    }

    // Longer than the path of a socket may be, on every system.
    [Fact]
    public void Parse_AnAgentThatCannotBeOne_IsRefused()
    {
        Assert.Null(ConnectArguments.Parse(["connect", "h", "--agent", "/" + new string('x', 200)], out string reason));
        Assert.Equal("--agent is not the path of a socket or a pipe", reason);
    }
}
