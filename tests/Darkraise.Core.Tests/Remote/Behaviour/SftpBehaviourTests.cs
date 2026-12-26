using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// What the SFTP tests against the announced servers share: a login, a folder of their own at either end, and the host's shell,
// which makes what they read and says what they have really written.
public abstract class SftpBehaviourTests : IAsyncDisposable
{
    private readonly DirectoryInfo _localFolder = Directory.CreateTempSubdirectory("darkraise-sftp-");
    private SshConnection? _connection;

    // Seen from the home directory, where a session starts, and a command too.
    protected string RemoteFolder { get; } = $"sftp-{Guid.NewGuid():N}";

    protected string LocalFolder => _localFolder.FullName;

    protected SshConnection Connection => _connection ?? throw new InvalidOperationException("Nobody has logged in yet.");

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_connection is not null)
        {
            await DeleteRemoteFolderAsync(_connection);
            await _connection.DisposeAsync();
        }

        _localFolder.Delete(recursive: true);
    }

    // Logs in, over again when the test has done so before, and opens a client. It skips the row that stands for no server.
    protected async Task<SftpClient> OpenAsync(string server, Action<SshConnectionOptions>? change = null)
    {
        SshConnectionOptions options = AnnouncedServers.Get(server).ConnectOptions();
        change?.Invoke(options);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _connection = await SshConnection.ConnectAsync(options, cancellation);
        SftpClient client = await SftpClient.OpenAsync(_connection, cancellation);
        await client.CreateDirectoryAsync(RemoteFolder, cancellationToken: cancellation);
        return client;
    }

    protected string RemotePath(string name) => $"{RemoteFolder}/{name}";

    // What commands print that run in the folder on the host. The first one that fails, fails the test.
    protected async Task<string> AskHostAsync(string commands)
    {
        SshCommandResult result = await Connection.RunCommandAsync(
            $"set -e; cd {RemoteFolder}; {commands}",
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.True(
            result.Exit.ExitCode == 0,
            $"The host failed at {commands}: {Encoding.UTF8.GetString(result.StandardError.Span)}"
        );
        return Encoding.UTF8.GetString(result.StandardOutput.Span).TrimEnd('\n');
    }

    // Writes a file of which no part repeats, so that bytes in the wrong place show.
    protected string WriteLocalFile(string name, int length)
    {
        string path = Path.Combine(LocalFolder, name);
        byte[] content = new byte[length];
        new Random(length).NextBytes(content);
        File.WriteAllBytes(path, content);
        return path;
    }

    // In the form in which `sha256sum < file` has it.
    protected static async Task<string> HashAsync(string path)
    {
        await using FileStream file = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(file, TestContext.Current.CancellationToken);
        return $"{Convert.ToHexStringLower(hash)}  -";
    }

    private async Task DeleteRemoteFolderAsync(SshConnection connection)
    {
        try
        {
            await connection.RunCommandAsync($"rm -rf {RemoteFolder}", cancellationToken: TestContext.Current.CancellationToken);
        }
        catch (Exception e) when (e is RemoteException or ObjectDisposedException or OperationCanceledException)
        {
            // The test has closed the connection or run out of time. What is left goes with the server.
        }
    }
}
