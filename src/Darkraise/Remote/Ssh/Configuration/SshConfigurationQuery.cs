using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>
/// What is asked of an <see cref="SshConfiguration"/>: a host, and what a command line of <c>ssh</c> would say of it.
/// </summary>
/// <remarks>
/// What is given here wins over the files. The host and the user are checked, because the files may put them into paths and
/// commands: neither is empty, starts with <c>-</c>, holds a control character, or is <c>.</c> or <c>..</c>.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshConfigurationQuery
{
    // Beside white space. Each means something of its own to a shell, a path or a list of patterns.
    private const string RefusedInHost = "'\"`$\\;&<>|(){},/";

    /// <summary>Makes a query for a host.</summary>
    /// <param name="host">
    /// The host as a person would name it to <c>ssh</c>: an alias of the files, a host name or an address.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="host"/> is empty, starts with <c>-</c>, is <c>.</c> or <c>..</c>, or holds white space, a control
    /// character or one of <c>' " ` $ \ ; &amp; &lt; &gt; | ( ) { } , /</c>.
    /// </exception>
    public SshConfigurationQuery(string host)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        if (host[0] == '-' || host is "." or ".." || host.Any(IsRefusedInHost))
        {
            throw new ArgumentException(
                "A host that starts with a hyphen, is a dot or two, or holds white space, a control character or one of "
                    + $"{RefusedInHost} is refused.",
                nameof(host)
            );
        }

        Host = host;
    }

    /// <summary>The host that is asked for.</summary>
    public string Host { get; }

    /// <summary>The user to log in as, or null to take the one of the files. It holds no token that is replaced.</summary>
    /// <exception cref="ArgumentException">
    /// The value is empty, starts with <c>-</c>, holds a control character, a <c>/</c> or more than one <c>\</c>, or a part of
    /// it is <c>.</c> or <c>..</c>. One <c>\</c> stands between the domain and the user of a Windows server.
    /// </exception>
    public string? UserName
    {
        get;
        init
        {
            if (value is not null && !IsUser(value))
            {
                throw new ArgumentException(
                    "A user name that is empty, starts with a hyphen, holds a control character, a slash or two backslashes, "
                        + "or has a dot or two for a part is refused.",
                    nameof(UserName)
                );
            }

            field = value;
        }
    }

    /// <summary>The port, from 1 to 65535, or null to take the one of the files.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1 or above 65535.</exception>
    public int? Port
    {
        get;
        init
        {
            if (value is { } port)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(port, 1, nameof(Port));
                ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort, nameof(Port));
            }

            field = value;
        }
    }

    /// <summary>
    /// The tag that <c>Match tagged</c> compares, as <c>ssh -P</c> gives it, or null to take the one of the files.
    /// </summary>
    public string? Tag { get; init; }

    /// <summary>
    /// The command that is to run on the host, which <c>Match command</c> compares. Null, the default, is none, and so is an
    /// empty text. With a command the session type is <see cref="SshSessionType.Exec"/>, unless <see cref="SessionType"/> names
    /// another one.
    /// </summary>
    public string? Command { get; init; }

    /// <summary>
    /// What the connection is for, which <c>Match sessiontype</c> compares. Null, the default, is what <c>ssh</c> would take:
    /// <see cref="SshSessionType.Exec"/> with a <see cref="Command"/>, else <see cref="SshSessionType.Shell"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is none of the enumeration.</exception>
    public SshSessionType? SessionType
    {
        get;
        init
        {
            if (value is { } type && !Enum.IsDefined(type))
            {
                throw new ArgumentOutOfRangeException(nameof(SessionType), type, "The value is no type of a session.");
            }

            field = value;
        }
    }

    // The ProxyJump that `ssh -J` gives to a host in the middle of a list. It wins over that of the files.
    internal SshDirective? Jump { get; init; }

    /// <summary>Shows the query without the text of <see cref="Command"/>, which may hold a secret.</summary>
    /// <returns>The host and what else was given.</returns>
    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{nameof(SshConfigurationQuery)} {{ {nameof(Host)} = {Host}, {nameof(UserName)} = {UserName}, {nameof(Port)} = {Port}, {nameof(Tag)} = {Tag}, {nameof(Command)} = {(string.IsNullOrEmpty(Command) ? "" : "(not shown)")}, {nameof(SessionType)} = {SessionType} }}"
        );

    private static bool IsRefusedInHost(char c) =>
        char.IsWhiteSpace(c) || RemoteText.IsEscaped(c) || RefusedInHost.Contains(c, StringComparison.Ordinal);

    private static bool IsUser(string user)
    {
        if (user.Length == 0 || user[0] == '-' || user.Contains('/', StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = user.Split('\\');
        return parts.Length <= 2 && parts.All(static part => part is not ("." or "..") && !part.Any(RemoteText.IsEscaped));
    }
}
