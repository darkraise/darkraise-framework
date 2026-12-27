using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

public sealed class ProxyCredentialsTests
{
    [Fact]
    public void Credentials_own_their_password_and_never_show_it()
    {
        RemoteSecret password = RemoteSecret.FromText("open sesame");
        var credentials = new ProxyCredentials("Aladdin", password);

        Assert.Equal("Aladdin", credentials.UserName);
        Assert.Same(password, credentials.Password);
        Assert.DoesNotContain("sesame", credentials.ToString(), StringComparison.Ordinal);

        credentials.Dispose();
        Assert.True(TestLogin.IsDisposed(credentials));
        credentials.Dispose();
    }

    [Fact]
    public void Neither_part_is_null()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");

        Assert.Throws<ArgumentNullException>(() => new ProxyCredentials(null!, password));
        Assert.Throws<ArgumentNullException>(() => new ProxyCredentials("user", null!));
    }
}
