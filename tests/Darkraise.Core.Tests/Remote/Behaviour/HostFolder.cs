using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Behaviour;

// A folder of a test's own on an announced server with OpenSSH, for the programs that its users have: OpenSSH's own, PuTTY's
// `puttygen` and the authenticator in software, `$PROVIDER`, which OpenSSH takes for a security key and which touches itself. A
// script runs in the folder and stops at the first command that fails. What it starts in the background it starts with
// `timeout 60`, so that nothing outlives the test for long, and when the script ends it waits until that has ended too.
internal sealed class HostFolder : IAsyncDisposable
{
    // The programs of the release first: Debian has some of the same names.
    private const string Prologue = """
        set -euo pipefail
        export PATH=/opt/openssh/bin:$PATH PROVIDER=/usr/local/lib/sk-dummy.so
        trap 'kill $(jobs -p) 2>/dev/null || true; wait' EXIT
        await() { for _ in $(seq 100); do if "$@" 2>/dev/null; then return; fi; sleep 0.1; done; echo "no end of waiting: $*" >&2; exit 1; }

        """;

    private readonly SshConnection _connection;

    private HostFolder(SshConnection connection, string path)
    {
        _connection = connection;
        Path = path;
    }

    // Where it is on the server.
    public string Path { get; }

    public static async Task<HostFolder> MakeAsync(SshConnection connection) =>
        new(connection, await connection.AskAsync("mktemp -d"));

    // What the script prints.
    public Task<string> RunAsync(string script, SshCommandOptions? options = null) =>
        _connection.AskAsync(Whole(script), options);

    // Runs the script to its end and keeps what it has started until the answer is disposed.
    public Task<HostPrograms> StartAsync(string script) => HostPrograms.StartAsync(_connection, Whole(script));

    // The files that a pattern of the shell names, by their names. All of them are text.
    public async Task<Dictionary<string, string>> ReadAsync(string pattern)
    {
        string listed = await RunAsync($"for file in {pattern}; do echo \"$file $(base64 -w0 \"$file\")\"; done");
        return listed
            .Split('\n')
            .Select(static line => line.Split(' '))
            .ToDictionary(static file => file[0], static file => Encoding.UTF8.GetString(Convert.FromBase64String(file[1])));
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _connection.AskAsync($"rm -rf {Path}");
        }
        catch (Exception e) when (e is RemoteException or ObjectDisposedException or OperationCanceledException)
        {
            // The test has lost the connection or run out of time. What is left goes with the server.
        }
    }

    private string Whole(string script) => $"cd {Path}\n{Prologue}{script}";
}
