using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>
/// A file that lists hosts with their keys, in the format of OpenSSH's <c>known_hosts</c>. The user's own OpenSSH may go on
/// reading and writing the same file.
/// </summary>
/// <remarks>
/// <para>
/// Every member reads the file again, so what another program wrote counts from the next call on. A file that does not exist
/// lists nothing. Any other failure to read it to its end is thrown: a file that was not read never passes for one that does not
/// know a host.
/// </para>
/// <para>
/// A host is listed as <c>host</c> for port 22 and as <c>[host]:port</c> for any other port, an address in its shortest form.
/// Its own lines are those without a marker whose host list covers it, by its name, a wildcard or a hash. The key of a
/// <c>@revoked</c> line is never trusted for the hosts it covers, and a host that it names without a port is covered on every
/// port. When it holds a certificate, it is the key in the certificate that is revoked, whoever signed it. A line that cannot be
/// read is kept and says nothing.
/// </para>
/// <para>
/// A <c>@cert-authority</c> line names an authority whose certificates a <see cref="KnownHostsVerifier"/> trusts for the hosts
/// that the line covers, on every port where it names none. It makes no host known, so the members here say nothing about it, and
/// they never change it.
/// </para>
/// <para>
/// A write replaces the file in one step, and every line that it does not change stays as it is, byte for byte. When the path is
/// a symbolic link, the file it names is replaced. On Linux and macOS the new file keeps the permissions of the old one and
/// belongs to the user the process runs as; on Windows it has the permissions that its folder gives a new file. The writes of a
/// process to one file take turns, whichever object makes them.
/// </para>
/// <para>
/// Right before it replaces the file, a write reads it once more. When another program has written to it meanwhile, the write
/// starts again from what the file holds then. No program that writes such a file takes a lock, OpenSSH included, so what one
/// writes in the microseconds between that look and the replacement is lost.
/// </para>
/// <para>All members may be called from any thread.</para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class KnownHostsFile
{
    private readonly RemoteLimits _limits;

    /// <summary>Names a file, which need not exist. Nothing is read yet.</summary>
    /// <param name="path">The path. A relative one is completed with the current directory of this moment.</param>
    /// <param name="limits">
    /// Caps on what the file may hold, or null for <see cref="RemoteLimits.Default"/>. Of its members
    /// <see cref="RemoteLimits.MaxKnownHostsFileLength"/> and <see cref="RemoteLimits.MaxKnownHostsLineLength"/> count here.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or no path.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public KnownHostsFile(string path, RemoteLimits? limits = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = System.IO.Path.GetFullPath(path);
        _limits = limits ?? RemoteLimits.Default;
    }

    /// <summary>
    /// The path of the file that OpenSSH keeps for the current user, <c>.ssh/known_hosts</c> in the home directory. It is always
    /// an absolute path, and the file need not exist.
    /// </summary>
    /// <exception cref="InvalidOperationException">The user has no home directory.</exception>
    public static string DefaultPath =>
        PathIn(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify));

    /// <summary>The absolute path of the file.</summary>
    public string Path { get; }

    // The clock of the pauses between two tries to replace the file.
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Says what the file knows about a key that a host has shown.</summary>
    /// <param name="endpoint">The host and the port it was reached on.</param>
    /// <param name="key">The key.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// <see cref="HostKeyStatus.Revoked"/> when a <c>@revoked</c> line that covers the host holds the key, wherever it stands in
    /// the file. <see cref="HostKeyStatus.Trusted"/> when one of the host's own lines holds it.
    /// <see cref="HostKeyStatus.Changed"/> when the host has lines of its own and none holds it, whatever the types of their keys
    /// are. <see cref="HostKeyStatus.Unknown"/> when it has none.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="key"/> is null.</exception>
    /// <exception cref="RemoteException">
    /// The file or a line of it is longer than its limit. The message names the limit.
    /// </exception>
    /// <exception cref="IOException">The file exists and could not be read to its end.</exception>
    /// <exception cref="UnauthorizedAccessException">The file exists and may not be read, or it is a directory.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<HostKeyStatus> LookupAsync(
        RemoteEndpoint endpoint,
        SshPublicKey key,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(key);
        var finding = new KnownHostsFileFinding(endpoint, key);
        await ReadAsync(finding, cancellationToken).ConfigureAwait(false);
        return finding.Status;
    }

    /// <summary>Lists the keys a host is known by: those of its own lines.</summary>
    /// <param name="endpoint">The host and the port it is reached on.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// The keys in the order of the file, each once, or an empty list for a host that is not known. A key that another line
    /// revokes is among them, and so is one of a type this module cannot use.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is null.</exception>
    /// <exception cref="RemoteException">
    /// The file or a line of it is longer than its limit. The message names the limit.
    /// </exception>
    /// <exception cref="IOException">The file exists and could not be read to its end.</exception>
    /// <exception cref="UnauthorizedAccessException">The file exists and may not be read, or it is a directory.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async Task<IReadOnlyList<SshPublicKey>> GetKeysAsync(
        RemoteEndpoint endpoint,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var finding = new KnownHostsFileFinding(endpoint, offered: null);
        await ReadAsync(finding, cancellationToken).ConfigureAwait(false);
        return finding.Keys;
    }

    /// <summary>
    /// Lists a key for a host, in place of the host's other keys of the same type. Its keys of other types stay.
    /// </summary>
    /// <remarks>
    /// No other host is known by other keys afterwards. A line about this host alone is replaced, a list of hosts loses this one,
    /// and a line that covers it by a wildcard gets it as an exception, as in <c>*.example.org,!host.example.org</c>. When one of
    /// the host's own lines holds the key already, no line is added. Lines with a marker never change, so a key that one of them
    /// revokes stays revoked. A file that does not exist is made, and so is its directory: on Linux and macOS for their owner
    /// alone, on Windows with the permissions of the folder they are made in.
    /// </remarks>
    /// <param name="endpoint">The host and the port it was reached on.</param>
    /// <param name="key">The key.</param>
    /// <param name="hashHost">
    /// Whether the new line hides the host's name under a hash, as OpenSSH's option <c>HashKnownHosts</c> does. An exception in a
    /// line with a wildcard names the host in the clear all the same, because the format has no hashed one.
    /// The default is false.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the call as long as the file is not replaced. A call that is cancelled has changed nothing.
    /// </param>
    /// <returns>A task that ends when the file holds the key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="key"/> is null.</exception>
    /// <exception cref="RemoteException">
    /// The file or a line of it is longer than its limit, or would be. The message names the limit, and the file is as it was.
    /// </exception>
    /// <exception cref="IOException">
    /// The file could not be read to its end or not be replaced, which holds also for a device such as <c>/dev/null</c> and for a
    /// file that another program keeps writing to. It is as it was.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read or not be replaced. It is as it was.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task AddAsync(
        RemoteEndpoint endpoint,
        SshPublicKey key,
        bool hashHost = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(key);
        return KnownHostsFileStorage.UpdateAsync(this, Adding(endpoint, key, hashHost, cancellationToken), cancellationToken);
    }

    /// <summary>Forgets a host: it is taken out of every line of its own.</summary>
    /// <remarks>
    /// What happens to the lines, and to other hosts in them, is what <see cref="AddAsync"/> describes. Lines with a marker stay,
    /// so a revoked key stays revoked.
    /// </remarks>
    /// <param name="endpoint">The host and the port it was reached on.</param>
    /// <param name="cancellationToken">
    /// Cancels the call as long as the file is not replaced. A call that is cancelled has changed nothing.
    /// </param>
    /// <returns>How many lines of its own the host had, 0 when it was not known.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is null.</exception>
    /// <exception cref="RemoteException">
    /// The file or a line of it is longer than its limit, or would be. The message names the limit, and the file is as it was.
    /// </exception>
    /// <exception cref="IOException">
    /// The file could not be read to its end or not be replaced, or another program keeps writing to it. It is as it was.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read or not be replaced. It is as it was.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public Task<int> RemoveAsync(RemoteEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var editor = new KnownHostsFileEditor(this, endpoint, cancellationToken);
        return KnownHostsFileStorage.UpdateAsync(
            this,
            (content, output) => editor.Remove(content.Span, output),
            cancellationToken
        );
    }

    // An empty or a relative home would put the file into the current directory, where anybody may have left one.
    internal static string PathIn(string home) =>
        System.IO.Path.IsPathFullyQualified(home)
            ? System.IO.Path.Combine(home, ".ssh", "known_hosts")
            : throw new InvalidOperationException("The current user has no home directory to keep a known_hosts file in.");

    // Lists the key that was accepted when a person was shown `shown`. False, with nothing written, when the file says something
    // else about it by now. That it says nothing is no difference: what was shown may stand in another file.
    internal async Task<bool> TryAddAsync(HostKeyContext context, HostKeyStatus shown, bool hashHost)
    {
        Func<WireBuffer, WireBuffer, int> add = Adding(context.Endpoint, context.Key, hashHost, CancellationToken.None);
        bool holds = false;
        await KnownHostsFileStorage
            .UpdateAsync(
                this,
                (content, output) =>
                {
                    var finding = new KnownHostsFileFinding(context.Endpoint, context.Key);
                    finding.Read(content.Span, this, CancellationToken.None);
                    holds = finding.Status == HostKeyStatus.Unknown || finding.Status == shown;
                    if (holds)
                    {
                        return add(content, output);
                    }

                    output.WriteBytes(content.Span);
                    return 0;
                },
                CancellationToken.None
            )
            .ConfigureAwait(false);
        return holds;
    }

    // Adds what this file says to a finding, which may hold what others say.
    internal async Task ReadAsync(KnownHostsFileFinding finding, CancellationToken cancellationToken)
    {
        using WireBuffer content = await KnownHostsFileStorage.ReadAsync(this, cancellationToken).ConfigureAwait(false);
        finding.Read(content.Span, this, cancellationToken);
    }

    internal void CheckLength(long length)
    {
        if (length > _limits.MaxKnownHostsFileLength)
        {
            throw Exceeds(nameof(RemoteLimits.MaxKnownHostsFileLength), _limits.MaxKnownHostsFileLength, Path);
        }
    }

    // The length is that of the line without its end.
    internal void CheckLineLength(int length, int number)
    {
        if (length > _limits.MaxKnownHostsLineLength)
        {
            throw Exceeds(
                nameof(RemoteLimits.MaxKnownHostsLineLength),
                _limits.MaxKnownHostsLineLength,
                string.Create(CultureInfo.InvariantCulture, $"line {number} of {Path}")
            );
        }
    }

    // The edit that lists the key, which may be made several times before the file is replaced.
    private Func<WireBuffer, WireBuffer, int> Adding(
        RemoteEndpoint endpoint,
        SshPublicKey key,
        bool hashHost,
        CancellationToken cancellationToken
    )
    {
        var editor = new KnownHostsFileEditor(this, endpoint, cancellationToken);
        byte[] salt = hashHost ? RandomNumberGenerator.GetBytes(KnownHostsFileName.SaltSize) : [];
        return (content, output) => editor.Add(content.Span, key, salt, output);
    }

    private static RemoteException Exceeds(string limit, int value, string what) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{limit} is {value}; {what} is longer."), isTransient: false);
}
