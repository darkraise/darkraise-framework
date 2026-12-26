using System.IO.MemoryMappedFiles;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The real Pageant, on GitHub's runner alone.
[Collection(RunningPageant.Collection)]
public sealed class RunnerPageantTests
{
    // SSH_AGENTC_SIGN_REQUEST.
    private const byte SignRequest = 13;

    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(3);

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_lists_its_key_through_its_pipe()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        await ListsItsKeyWhileItRunsAsync(RunningPageant.Pipe, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_lists_its_key_through_its_window_alone()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        await ListsItsKeyWhileItRunsAsync(RunningPageant.Window, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task Pageant_writes_the_name_of_its_pipe_for_ssh_config()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using RunningPageant pageant = await RunningPageant.StartAsync(
            RunningPageant.PlainKey,
            cancellationToken,
            "--openssh-config",
            @"{0}\pageant.conf"
        );

        string written = await File.ReadAllTextAsync(pageant.PathOf("pageant.conf"), cancellationToken);
        string name = Assert.Single(PageantPipes.Find());
        Assert.StartsWith("IdentityAgent", written, StringComparison.Ordinal);
        Assert.Contains(name, written, StringComparison.Ordinal);

        // Core's connector takes the path of that line.
        SshAgentConnector connector = SshAgentConnector.NamedPipe(@"\\.\pipe\" + name);
        SshAgentIdentity key = Assert.Single(await RunningPageant.ListAsync(connector, cancellationToken));
        Assert.Equal(pageant.Key.Fingerprint, key.Key.Fingerprint);
    }

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task A_question_left_open_holds_up_the_window_and_not_the_pipe()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.EncryptedKey, cancellationToken, "--encrypted");
        Task? login = null;
        Task<IReadOnlyList<SshAgentIdentity>>? waiting = null;
        await using (pageant)
        {
            // Before the question the window answers.
            Assert.Single(await RunningPageant.ListAsync(RunningPageant.Window, cancellationToken));

            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var connector = new PageantConnector(
                static () => [],
                static () => PageantWindow.Find("Pageant", "Pageant"),
                (window, mapping) =>
                {
                    if (KindOf(mapping) == SignRequest)
                    {
                        asked.SetResult();
                    }

                    return PageantWindow.Send(window, mapping);
                }
            );
            login = RunnerLogin.RunAsync(pageant.Key, cancellationToken, new SshAgentAuthentication(connector));
            await asked.Task.WaitAsync(cancellationToken);

            // With a turn of its own, or it would wait for the login's and prove nothing about the window. The message may still
            // be on its way, so the window is asked until it is silent, or the test's limit is over.
            var beside = new PageantConnector(
                static () => [],
                static () => PageantWindow.Find("Pageant", "Pageant"),
                PageantWindow.Send
            )
            {
                Turn = new PageantTurn(),
            };
            do
            {
                waiting = RunningPageant.ListAsync(beside, cancellationToken);
            } while (await Task.WhenAny(waiting, Task.Delay(Silence, cancellationToken)) == waiting);

            Assert.Single(await RunningPageant.ListAsync(RunningPageant.Pipe, cancellationToken).WaitAsync(cancellationToken));
            Assert.False(login.IsCompleted);
            Assert.False(waiting.IsCompleted);
        }

        // Both end with Pageant, whose question nobody has answered.
        await Assert.ThrowsAsync<SshAuthenticationException>(() => login);
        await Assert.ThrowsAsync<SshAgentException>(() => waiting);
    }

    // The same connector finds nothing before Pageant runs and after it has ended.
    private static async Task ListsItsKeyWhileItRunsAsync(PageantConnector connector, CancellationToken cancellationToken)
    {
        await Assert.ThrowsAsync<SshAgentException>(() => RunningPageant.ListAsync(NoPageant(connector), cancellationToken));
        await using (RunningPageant pageant = await RunningPageant.StartAsync(RunningPageant.PlainKey, cancellationToken))
        {
            SshAgentIdentity key = Assert.Single(await RunningPageant.ListAsync(connector, cancellationToken));
            Assert.Equal(pageant.Key.Fingerprint, key.Key.Fingerprint);
        }

        await Assert.ThrowsAsync<SshAgentException>(() => RunningPageant.ListAsync(NoPageant(connector), cancellationToken));
    }

    // Without a pipe the connector for the pipe goes on to the window, which it must not here.
    private static PageantConnector NoPageant(PageantConnector connector) =>
        connector == RunningPageant.Pipe
            ? new PageantConnector(PageantPipes.Find, static () => 0, PageantWindow.Send)
            : connector;

    private static byte KindOf(string mappingName)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.Read);
        using MemoryMappedViewAccessor view = mapping.CreateViewAccessor(0, 5, MemoryMappedFileAccess.Read);
        return view.ReadByte(4);
    }
}
