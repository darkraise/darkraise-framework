using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// The user name and password that a test gives a proxy, and a look at whether the route has disposed them.
internal static class TestLogin
{
    public static ProxyCredentials Create(string userName = "user", string password = "password") =>
        new(userName, RemoteSecret.FromText(password));

    public static bool IsDisposed(ProxyCredentials credentials)
    {
        try
        {
            _ = credentials.Password.Span.Length;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    public static async Task DisposedAsync(ProxyCredentials credentials, CancellationToken cancellationToken)
    {
        while (!IsDisposed(credentials))
        {
            await Task.Delay(1, cancellationToken);
        }
    }
}
