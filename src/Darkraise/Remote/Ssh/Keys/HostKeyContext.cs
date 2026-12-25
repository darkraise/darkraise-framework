using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>A key that a host has shown, for an <see cref="IHostKeyVerifier"/> to judge.</summary>
/// <remarks>
/// A verifier that asks another one, about an alias of the host say, passes on <c>context with { Endpoint = alias }</c>, which
/// keeps everything else the context holds.
/// </remarks>
/// <param name="Endpoint">
/// The host the key belongs to and the port it was reached on, as the application named them. Where an <c>ssh_config</c> file
/// gives the host a <c>HostKeyAlias</c> and an <c>SshHostResolver</c> has read it, it is the alias with port 22, under which the
/// key is looked up and stored.
/// </param>
/// <param name="Key">The key. The host has proved that it holds the private half.</param>
/// <exception cref="ArgumentNullException"><paramref name="Endpoint"/> or <paramref name="Key"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record HostKeyContext(RemoteEndpoint Endpoint, SshPublicKey Key)
{
    /// <summary>
    /// The host the key belongs to and the port it was reached on, as the application named them. Where an <c>ssh_config</c> file
    /// gives the host a <c>HostKeyAlias</c> and an <c>SshHostResolver</c> has read it, it is the alias with port 22, under which
    /// the key is looked up and stored.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RemoteEndpoint Endpoint
    {
        get;
        init => field = Require(value, nameof(Endpoint));
    } = Require(Endpoint, nameof(Endpoint));

    /// <summary>The key. The host has proved that it holds the private half.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public SshPublicKey Key
    {
        get;
        init => field = Require(value, nameof(Key));
    } = Require(Key, nameof(Key));

    /// <summary>The fingerprint of <see cref="Key"/>, to show to a person.</summary>
    public string Fingerprint => Key.Fingerprint;

    private static T Require<T>(T value, string name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }
}
