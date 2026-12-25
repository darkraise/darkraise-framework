using System.Security.Cryptography;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Behaviour;

// Lines of a test's own in the user's authorized_keys on an announced server, for as long as the test holds them. They go in and
// out over a connection that is the test's and outlives them. A test that runs out of time leaves its lines behind, so each line
// names a key that no other test logs in with.
internal sealed class AuthorizedLines : IAsyncDisposable
{
    private readonly SshConnection _connection;
    private readonly string[] _lines;

    private AuthorizedLines(SshConnection connection, string[] lines)
    {
        _connection = connection;
        _lines = lines;
    }

    // An authority of users that nobody else has.
    public static SshPrivateKey NewAuthority() => NewKey("an authority of one test");

    public static SshPrivateKey NewKey(string comment = "a key of one test") =>
        SshPrivateKey.FromEd25519(RandomNumberGenerator.GetBytes(32), comment);

    // A line is options without a value, a type, base64 and perhaps a word, so no character in it means anything to a shell between quotes.
    public static async Task<AuthorizedLines> AddAsync(SshConnection connection, params string[] lines)
    {
        await connection.AskAsync($"printf '%s\\n' {string.Join(' ', lines.Select(Quoted))} >> ~/.ssh/authorized_keys");
        return new AuthorizedLines(connection, lines);
    }

    // The file is replaced as a whole and only when the other lines have been written: without the client's key in it nobody
    // could log in any more.
    public async ValueTask DisposeAsync()
    {
        string patterns = string.Join(' ', _lines.Select(static line => $"-e {Quoted(line)}"));
        try
        {
            await _connection.AskAsync(
                $"cd ~/.ssh && umask 077 && grep -vxF {patterns} authorized_keys > others && mv others authorized_keys"
            );
        }
        catch (Exception e) when (e is RemoteException or ObjectDisposedException or OperationCanceledException)
        {
            // The test has lost the connection or run out of time. What is left goes with the server.
        }
    }

    private static string Quoted(string line) => $"'{line}'";
}
