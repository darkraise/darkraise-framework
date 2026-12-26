using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Remote;

namespace Darkraise.Win32UI.Remote;

/// <summary>Keeps secrets in the Credential Manager of the Windows user the program runs as.</summary>
/// <remarks>
/// <para>
/// An entry is a generic credential of the name <c>application/name</c> that holds the bytes of the secret as they are. It
/// belongs to this user on this computer. The user finds it in the Control Panel under Credential Manager, and can delete it
/// there. A secret is changed in the application: the store gives the bytes of an entry as they are, and another program that
/// edits one may write its text in another encoding than the application does.
/// </para>
/// <para>
/// This keeps a secret out of the application's own files. It does not hide it from other programs of the same user, which
/// may read and write every generic credential, nor from an administrator. So a name that <see cref="GetNamesAsync"/> gives
/// may be one that another program chose, to be passed through <see cref="RemoteText.Escape(string, int, bool)"/> before it is
/// shown; a name that this store would refuse is left out.
/// </para>
/// <para>
/// Beside what every store refuses in a name, this one refuses <c>:target=</c> in any case, by which Windows marks names of its
/// own.
/// </para>
/// <para>
/// An entry may be gone at any time: the user deletes it, an administrator resets the user's password, or Windows is
/// installed anew. A secret that is not there is one to ask the user for.
/// </para>
/// <para>
/// A network logon, such as an SSH session into Windows, has no such store. Every call then throws a
/// <see cref="RemoteException"/>. Its message names the entry, escaped, so it tells the user and the host to whoever reads a log
/// that it goes to. What Windows said is the <see cref="Win32Exception"/> inside.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class WindowsSecretStore : IRemoteSecretStore
{
    private const int MaxApplicationLength = 64;
    private const int MaxNameLength = 512;

    // The errors that Windows' headers call ERROR_NOT_FOUND and ERROR_NO_SUCH_LOGON_SESSION.
    private const int NotFound = 1168;
    private const int NoSuchLogonSession = 1312;

    private readonly string _prefix;

    /// <summary>Creates a store for one application. It reads nothing yet.</summary>
    /// <param name="application">
    /// The name that sets the entries of this application apart from those of others, of 1 to 64 characters. None of them is a
    /// control character, <c>/</c>, <c>*</c> or <c>?</c>, and <c>:target=</c> does not occur in it in any case. Two names that
    /// differ only in case mean the same entries.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="application"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="application"/> is no such name.</exception>
    public WindowsSecretStore(string application)
        : this(application, CredentialVault.Computer) { }

    internal WindowsSecretStore(string application, ICredentialVault vault)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(vault);
        // The first slash of a target ends the application's part, so that no application reads the entries of another.
        if (!IsAllowed(application, MaxApplicationLength) || application.Contains('/'))
        {
            throw new ArgumentException(
                "The name of an application has 1 to 64 characters, none of them a control character, '/', '*' or '?', and does "
                    + "not hold ':target='.",
                nameof(application)
            );
        }

        Application = application;
        Vault = vault;
        _prefix = application + "/";
    }

    /// <summary>
    /// The most bytes that a secret may have here, 2,560, which is the limit of Windows. A password or the passphrase of a key
    /// file has room; a key file may not have.
    /// </summary>
    public static int MaxSecretLength => 2_560;

    /// <summary>The name of the application, with which the names of its entries start.</summary>
    public string Application { get; }

    internal ICredentialVault Vault { get; }

    // Sees the array SetAsync copied the secret into, before the vault does.
    internal Action<byte[]>? CopiedForTests { get; init; }

    /// <inheritdoc />
    public ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        string target = TargetOf(name);
        return new ValueTask<RemoteSecret?>(Task.Run(() => Read(name, target), cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask SetAsync(string name, RemoteSecret secret, CancellationToken cancellationToken = default)
    {
        string target = TargetOf(name);
        ArgumentNullException.ThrowIfNull(secret);
        if (secret.Length > MaxSecretLength)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The Credential Manager keeps a secret of at most {MaxSecretLength} bytes."
                ),
                nameof(secret)
            );
        }

        return new ValueTask(Task.Run(() => Write(name, target, secret), cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask<bool> RemoveAsync(string name, CancellationToken cancellationToken = default)
    {
        string target = TargetOf(name);
        return new ValueTask<bool>(Task.Run(() => Delete(name, target), cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> GetNamesAsync(CancellationToken cancellationToken = default) =>
        new(Task.Run<IReadOnlyList<string>>(() => ListNames(), cancellationToken));

    private RemoteSecret? Read(string name, string target) =>
        Vault.Read(target, out RemoteSecret? secret) switch
        {
            0 => secret,
            NotFound => null,
            int error => throw Failure($"The secret {Quote(name)} could not be read", error),
        };

    private void Write(string name, string target, RemoteSecret secret)
    {
        // Pinned, because a garbage collection that moved the array would leave a copy of it behind.
        byte[] copy = GC.AllocateUninitializedArray<byte>(secret.Length, pinned: true);
        int error;
        try
        {
            secret.Span.CopyTo(copy);
            CopiedForTests?.Invoke(copy);
            // Disposing the secret clears it. Whoever did so during the copy left zeros in it, which would be kept as the
            // password: this read of Span throws then.
            _ = secret.Span;
            error = Vault.Write(target, copy);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(copy);
        }

        if (error != 0)
        {
            throw Failure($"The secret {Quote(name)} could not be kept", error);
        }
    }

    private bool Delete(string name, string target) =>
        Vault.Delete(target) switch
        {
            0 => true,
            NotFound => false,
            int error => throw Failure($"The secret {Quote(name)} could not be removed", error),
        };

    private string[] ListNames()
    {
        int error = Vault.List(_prefix + "*", out IReadOnlyList<string> targets);
        if (error == NotFound)
        {
            return [];
        }

        if (error != 0)
        {
            throw Failure("The names of the secrets could not be read", error);
        }

        var names = new List<string>(targets.Count);
        foreach (string target in targets)
        {
            // The prefix is cut off by its length: the entry may have been written in another case.
            if (target.Length > _prefix.Length && IsAllowed(target.AsSpan(_prefix.Length), MaxNameLength))
            {
                names.Add(target[_prefix.Length..]);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return [.. names];
    }

    private string TargetOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsAllowed(name, MaxNameLength))
        {
            throw new ArgumentException(
                "The name of a secret has 1 to 512 characters, none of them a control character, '*' or '?', and does not hold "
                    + "':target='.",
                nameof(name)
            );
        }

        return _prefix + name;
    }

    // An asterisk or a question mark in a name would make a filter over the entries mean others than its own. What Windows takes
    // for a namespace of its own ends in ":target=": it finds "LegacyGeneric:target=a/b" as "a/b" too, and takes "a/b:target=c"
    // without listing it under "a/".
    private static bool IsAllowed(ReadOnlySpan<char> text, int maxLength)
    {
        if (text.IsEmpty || text.Length > maxLength || text.Contains(":target=", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (char c in text)
        {
            if (char.IsControl(c) || c is '*' or '?')
            {
                return false;
            }
        }

        return true;
    }

    private static string Quote(string name) => $"\"{RemoteText.Escape(name, MaxNameLength)}\"";

    private static RemoteException Failure(string what, int error)
    {
        string why = error == NoSuchLogonSession ? ", because this logon session has no credential store" : "";
        return new RemoteException(
            string.Create(CultureInfo.InvariantCulture, $"{what}{why} (Windows error {error})."),
            isTransient: false,
            innerException: new Win32Exception(error)
        );
    }
}
