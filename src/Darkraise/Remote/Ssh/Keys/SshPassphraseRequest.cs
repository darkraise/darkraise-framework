using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>Asks the application for the passphrase of an encrypted key file.</summary>
/// <param name="Path">The key file, as the caller named it. It is neither null nor empty.</param>
/// <param name="Attempt">Which question this is for the file: 1 for the first one, 2 after a wrong passphrase, and so on.</param>
/// <exception cref="ArgumentNullException"><paramref name="Path"/> is null.</exception>
/// <exception cref="ArgumentException"><paramref name="Path"/> is empty.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Attempt"/> is below 1.</exception>
[Experimental("DRREMOTE001")]
public sealed record SshPassphraseRequest(string Path, int Attempt)
{
    /// <summary>
    /// The key file: the full path with <see cref="Authentication.SshPublicKeyAuthentication"/>, and with
    /// <see cref="SshPrivateKey.LoadAsync"/> the path that the caller gave.
    /// </summary>
    public string Path
    {
        get;
        init => field = RequirePath(value);
    } = RequirePath(Path);

    /// <summary>
    /// Which question this is for the file, from 1. Above 1 the last passphrase was wrong, so a callback that has only a stored
    /// one returns null then, which ends the questions.
    /// </summary>
    public int Attempt
    {
        get;
        init => field = RequireAttempt(value);
    } = RequireAttempt(Attempt);

    private static string RequirePath(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path, nameof(Path));
        return path;
    }

    private static int RequireAttempt(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1, nameof(Attempt));
        return attempt;
    }
}
