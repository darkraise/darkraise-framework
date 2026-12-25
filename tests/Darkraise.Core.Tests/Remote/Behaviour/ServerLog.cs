using System.Globalization;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Behaviour;

// What an announced OpenSSH server writes to its log from now on. The log alone tells one refusal from another: the protocol says
// no more than that the server goes on without the key.
internal sealed class ServerLog
{
    private const string Path = "/var/log/darkraise/sshd.log";

    private readonly SshConnection _connection;
    private readonly int _next;

    private ServerLog(SshConnection connection, int next)
    {
        _connection = connection;
        _next = next;
    }

    public static async Task<ServerLog> FromNowAsync(SshConnection connection)
    {
        int lines = int.Parse(await connection.AskAsync($"wc -l < {Path}"), CultureInfo.InvariantCulture);
        return new ServerLog(connection, lines + 1);
    }

    // The log goes through a pipe, so a line may come a moment after the answer to the client. When it does not come in ten
    // seconds the test fails with what the server wrote in its place. The text has no quote in it.
    public async Task AssertSaysAsync(string text) =>
        await _connection.AskAsync(
            $"""
            for _ in $(seq 100); do tail -n +{_next} {Path} | grep -F '{text}' >/dev/null && exit 0; sleep 0.1; done
            tail -n +{_next} {Path} >&2
            exit 1
            """
        );
}
