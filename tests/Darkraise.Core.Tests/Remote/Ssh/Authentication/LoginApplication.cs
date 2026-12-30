using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The application's side of a login. Each callback gives the answers of a list, one for each question and the last one again
// and again, where null gives up. It notes in one list what was asked and shown, and it keeps the secrets that it gave, to see
// whether the login has disposed of them.
internal sealed class LoginApplication
{
    private readonly Lock _gate = new();
    private readonly List<string> _asked = [];
    private readonly List<RemoteSecret> _given = [];

    public IEnumerable<string> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    // How many secrets it gave.
    public int Given
    {
        get
        {
            lock (_gate)
            {
                return _given.Count;
            }
        }
    }

    // How many of them are still readable.
    public int Undisposed
    {
        get
        {
            lock (_gate)
            {
                return _given.Count(secret => !IsDisposed(secret));
            }
        }
    }

    public static bool IsDisposed(RemoteSecret secret)
    {
        try
        {
            _ = secret.Span;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    public void Banner(string text) => Note($"banner {text}");

    public ValueTask<RemoteSecret?> Password(SshPasswordRequest request, string?[] answers)
    {
        Assert.Equal("peer.test:22", request.Endpoint.ToString());
        Assert.Equal(ScriptedLogin.UserName, request.UserName);
        Note($"password {request.Attempt}");
        return ValueTask.FromResult(Give(At(answers, request.Attempt)));
    }

    public SshPasswordAuthentication Password(params string?[] answers) => new((request, _) => Password(request, answers));

    public Func<SshPasswordChangeRequest, CancellationToken, ValueTask<RemoteSecret?>> NewPassword(params string?[] answers) =>
        (request, _) =>
        {
            Assert.Equal("peer.test:22", request.Endpoint.ToString());
            Assert.Equal(ScriptedLogin.UserName, request.UserName);
            Note($"new password {request.Attempt}: {request.Prompt}");
            return ValueTask.FromResult(Give(At(answers, request.Attempt)));
        };

    public SshKeyboardInteractiveAuthentication Interactive(params string[]?[] answers) => new(Answer(answers));

    // Each answer is a list of its own, with one entry for each prompt.
    public Func<SshInteractiveRequest, CancellationToken, ValueTask<IReadOnlyList<RemoteSecret>?>> Answer(
        params string[]?[] answers
    )
    {
        int asked = 0;
        return (request, _) =>
        {
            Assert.Equal("peer.test:22", request.Endpoint.ToString());
            Assert.Equal(ScriptedLogin.UserName, request.UserName);
            string prompts = string.Concat(request.Prompts.Select(prompt => $"[{prompt.Text}{(prompt.Echo ? "+" : "")}]"));
            Note($"interactive {request.Attempt}: {request.Name}/{request.Instruction}/{prompts}");
            IReadOnlyList<RemoteSecret>? given = At(answers, ++asked)?.Select(answer => Give(answer)!).ToArray();
            return ValueTask.FromResult(given);
        };
    }

    public Func<SshPassphraseRequest, CancellationToken, ValueTask<RemoteSecret?>> Passphrase(params string?[] answers) =>
        (request, _) =>
        {
            Note($"passphrase of {Path.GetFileName(request.Path)} {request.Attempt}");
            return ValueTask.FromResult(Give(At(answers, request.Attempt)));
        };

    // For what still happens when a login has not waited for a callback.
    public static async Task WaitUntilAsync(Func<bool> isSo, CancellationToken cancellationToken)
    {
        while (!isSo())
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public void Note(string what)
    {
        lock (_gate)
        {
            _asked.Add(what);
        }
    }

    public RemoteSecret? Give(string? text)
    {
        if (text is null)
        {
            return null;
        }

        RemoteSecret secret = RemoteSecret.FromText(text);
        lock (_gate)
        {
            _given.Add(secret);
        }

        return secret;
    }

    private static T At<T>(T[] answers, int question) => answers[Math.Min(question, answers.Length) - 1];
}
