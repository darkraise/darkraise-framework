using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Behaviour;

// Programs that a script has started on an announced server and that run beside the test. The script waits for the end of its
// input, and its own end takes the programs with it.
internal sealed class HostPrograms : IAsyncDisposable
{
    private const string Ready = "the programs are there";

    private static readonly TimeSpan EndLimit = TimeSpan.FromSeconds(10);

    private readonly SshCommand _command;

    private HostPrograms(SshCommand command, string output)
    {
        _command = command;
        Output = output;
    }

    // What the script has printed.
    public string Output { get; }

    public static async Task<HostPrograms> StartAsync(SshConnection connection, string script)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        SshCommand command = await connection.StartCommandAsync(
            $"{script}\necho '{Ready}'\nread -r _ || true",
            cancellationToken: token
        );
        try
        {
            using var output = new StreamReader(command.StandardOutput, Encoding.UTF8, leaveOpen: true);
            var lines = new List<string>();
            while (await output.ReadLineAsync(token) is { } line)
            {
                if (line == Ready)
                {
                    return new HostPrograms(command, string.Join('\n', lines));
                }

                lines.Add(line);
            }

            using var error = new StreamReader(command.StandardError, Encoding.UTF8, leaveOpen: true);
            Assert.Fail($"The script has ended: {await error.ReadToEndAsync(token)}");
            throw new InvalidOperationException();
        }
        catch
        {
            await command.DisposeAsync();
            throw;
        }
    }

    // The next test may want the same port, so this waits until the programs have ended.
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _command.StandardInput.DisposeAsync();
            await _command.Completion.WaitAsync(EndLimit);
        }
        catch (Exception e)
            when (e is RemoteException or ObjectDisposedException or TimeoutException or OperationCanceledException)
        {
            // The connection is lost. The programs end by themselves.
        }

        await _command.DisposeAsync();
    }
}
