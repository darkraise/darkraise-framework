using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.WindowsSample;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote.Sample;

// The command line of darkraise-remote-windows-sample.
public sealed class CommandTests
{
    [Theory]
    [InlineData("connect web")]
    [InlineData("connect web --agent pageant --remember --legacy --user u --port 22 --key k --config c --known-hosts h")]
    [InlineData("forget web")]
    [InlineData("forget web --user u --port 22 --config c")]
    [InlineData("serial")]
    [InlineData("serial COM3")]
    public void A_command_with_its_options_is_taken(string commandLine)
    {
        Assert.NotNull(Command.Parse(commandLine.Split(' '), new PageantConnector(), out string reason));
        Assert.Equal("", reason);
    }

    [Theory]
    [InlineData("", "the first argument is not connect, forget or serial")]
    [InlineData("check", "the first argument is not connect, forget or serial")]
    [InlineData("connect", "the host is missing")]
    [InlineData("connect web --remember --remember", "--remember is there twice")]
    [InlineData("connect web --remember secret-x", "argument 4 is not one of the options")]
    [InlineData("forget", "the host is missing")]
    [InlineData("forget web --remember", "argument 3 is not one of the options")]
    [InlineData("forget web --port 0", "--port is not a number from 1 to 65535")]
    [InlineData("serial COM3 secret-x", "serial takes the name of one port, or nothing")]
    [InlineData("serial ", "serial takes the name of one port, or nothing")]
    public void A_wrong_command_line_says_why_and_repeats_no_argument(string commandLine, string expected)
    {
        Assert.Null(Command.Parse(commandLine.Split(' '), SshAgentConnector.Default, out string reason));
        Assert.Equal(expected, reason);
    }
}
