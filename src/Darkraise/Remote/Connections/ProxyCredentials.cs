using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

/// <summary>The user name and the password a proxy asks for.</summary>
[Experimental("DRREMOTE001")]
public sealed class ProxyCredentials : IDisposable
{
    /// <summary>Creates the credentials, which own the password from here on.</summary>
    /// <param name="userName">The user name.</param>
    /// <param name="password">The password. <see cref="Dispose"/> disposes it.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="userName"/> or <paramref name="password"/> is null.
    /// </exception>
    public ProxyCredentials(string userName, RemoteSecret password)
    {
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);
        UserName = userName;
        Password = password;
    }

    /// <summary>The user name.</summary>
    public string UserName { get; }

    /// <summary>The password.</summary>
    public RemoteSecret Password { get; }

    /// <summary>Disposes the password, which clears it.</summary>
    public void Dispose() => Password.Dispose();
}
