using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote.Sample;

public sealed class SampleArgumentsTests
{
    private const string InnerReason = "--inner is not a host and a port, as in 127.0.0.1:22 or [::1]:22";

    [Fact]
    public void Parse_EveryOption_IsKept()
    {
        SampleArguments? arguments = SampleArguments.Parse(
            [
                "check",
                "--inner",
                "[::1]:2200",
                "--known-hosts",
                "hosts",
                "--legacy",
                "--port",
                "2222",
                "--key",
                "key",
                "--user",
                "u",
                "--host",
                "h",
            ],
            out string reason
        );

        Assert.Equal("", reason);
        Assert.Equal(
            new SampleArguments(
                new RemoteEndpoint("h", 2222),
                "u",
                "key",
                "hosts",
                new RemoteEndpoint("[::1]", 2200),
                IsLegacy: true
            ),
            arguments
        );
    }

    [Fact]
    public void Parse_TheRequiredOptions_TakesTheDefaults()
    {
        SampleArguments? arguments = SampleArguments.Parse(
            ["check", "--host", "::1", "--user", "u", "--key", "key"],
            out string reason
        );

        Assert.Equal("", reason);
        Assert.Equal(
            new SampleArguments(
                new RemoteEndpoint("::1", 22),
                "u",
                "key",
                KnownHostsFile.DefaultPath,
                new RemoteEndpoint("127.0.0.1", 22),
                IsLegacy: false
            ),
            arguments
        );
    }

    // Only the default needs the folder.
    [Fact]
    public void Parse_WithoutAHomeDirectory_NeedsTheFileOfKnownHosts()
    {
        string[] args = ["check", "--host", "h", "--user", "u", "--key", "key"];
        var noHome = new UserFiles(
            static () => throw new InvalidOperationException("There is no home directory."),
            static () => throw new InvalidOperationException("Nobody needs this one.")
        );

        Assert.Null(SampleArguments.Parse(args, noHome, out string reason));
        Assert.Equal("--known-hosts is missing, and the user has no home directory", reason);

        SampleArguments? arguments = SampleArguments.Parse([.. args, "--known-hosts", "hosts"], noHome, out reason);
        Assert.Equal("", reason);
        Assert.Equal("hosts", arguments?.KnownHosts);
    }

    // The words are split at single spaces, so two in a row have an empty value between them.
    [Theory]
    [InlineData("", "--host is missing")]
    [InlineData("--user u --key k", "--host is missing")]
    [InlineData("--host h --key k", "--user is missing")]
    [InlineData("--host h --user u", "--key is missing")]
    [InlineData("--host h --user u --key", "--key has no value")]
    [InlineData("--host  --user u --key k", "--host has no value")]
    [InlineData("--host h --user u --key k --known-hosts ", "--known-hosts has no value")]
    [InlineData("--host h --user u --key k --host h", "--host is there twice")]
    [InlineData("--host h --user u --key k --legacy --legacy", "--legacy is there twice")]
    [InlineData("--host h --user u --key k --legacy yes", "argument 9 is not one of the options")]
    [InlineData("--host h --user u --key k --password secret-x", "argument 8 is not one of the options")]
    [InlineData("secret-x --host h --user u --key k", "argument 2 is not one of the options")]
    [InlineData("--Host h --user u --key k", "argument 2 is not one of the options")]
    [InlineData("--host u@h --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host -h --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host h:22 --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host h --user u --key k --port 0", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port 65536", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port +22", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port ssh", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --inner h", InnerReason)]
    [InlineData("--host h --user u --key k --inner 22", InnerReason)]
    [InlineData("--host h --user u --key k --inner :22", InnerReason)]
    [InlineData("--host h --user u --key k --inner h:", InnerReason)]
    [InlineData("--host h --user u --key k --inner h:0", InnerReason)]
    [InlineData("--host h --user u --key k --inner ::1", InnerReason)]
    [InlineData("--host h --user u --key k --inner fe80::1:22", InnerReason)]
    [InlineData("--host h --user u --key k --inner [::1]", InnerReason)]
    public void Parse_AWrongCommandLine_SaysWhyAndRepeatsNoArgument(string commandLine, string expected)
    {
        string[] args = commandLine.Length == 0 ? ["check"] : ["check", .. commandLine.Split(' ')];

        SampleArguments? arguments = SampleArguments.Parse(args, out string reason);

        Assert.Null(arguments);
        Assert.Equal(expected, reason);
    }

    [Theory]
    [InlineData("", "no command, and there are two: check and connect")]
    [InlineData("--host h --user u --key k", "argument 1 is no command, and there are two: check and connect")]
    [InlineData("secret-x --host h --user u --key k", "argument 1 is no command, and there are two: check and connect")]
    [InlineData("Check --host h --user u --key k", "argument 1 is no command, and there are two: check and connect")]
    public void Parse_NoCommandOrAnUnknownOne_SaysWhyAndRepeatsNoArgument(string commandLine, string expected)
    {
        string[] args = commandLine.Length == 0 ? [] : commandLine.Split(' ');

        SampleArguments? arguments = SampleArguments.Parse(args, out string reason);

        Assert.Null(arguments);
        Assert.Equal(expected, reason);
    }
}
