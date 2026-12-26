using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Sample;

namespace Darkraise.Win32UI.Tests.Remote.Sample;

// connect --agent pageant of darkraise-remote-windows-sample. The real Pageant is in RunnerPageantTests.
public sealed class PageantSampleTests
{
    private const int Limit = 30_000;

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pageant_logs_in_and_without_one_the_login_goes_on(bool isRunning)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var server = new SampleServer
        {
            Methods = ["publickey", "password"],
            Program = static async session =>
            {
                await session.ExitAsync(7);
                return true;
            },
        };
        var pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User)) { Window = isRunning ? 42 : 0 };
        ScriptedTerminal terminal = new ScriptedTerminal().When("Password of user@127.0.0.1", "password\r");

        string[] line = [.. await server.CommandLineAsync(), "--agent", "pageant"];
        int code = await WindowsSample.RunAsync(terminal, line, token, pageant: pageant.Connector);

        Assert.True(code == 7, terminal.Shown);
        Assert.Contains($"login by  {(isRunning ? "publickey" : "password")}", terminal.Shown);
        Assert.Equal(isRunning ? 0 : 1, terminal.Asked);
        Assert.Equal(isRunning ? 1 : 0, pageant.Count(ScriptedPageant.Sign));
    }

    // Nothing else is left to try, so the person hears what is missing.
    [Fact(Timeout = Limit)]
    public async Task No_Pageant_is_said_when_nothing_else_lets_the_user_in()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var server = new SampleServer { Methods = ["publickey"] };
        var pageant = new ScriptedPageant(new ScriptedAgent(PeerKeys.Ed25519User)) { Window = 0 };
        var terminal = new ScriptedTerminal();

        string[] line = [.. await server.CommandLineAsync(), "--agent", "pageant"];
        Assert.Equal(255, await WindowsSample.RunAsync(terminal, line, token, pageant: pageant.Connector));

        Assert.Contains("No Pageant answers for this user.", terminal.Shown);
        Assert.Equal(0, server.RefusedKeys);
    }
}
