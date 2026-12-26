using System.Runtime.InteropServices;
using Darkraise.Remote;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// The only tests that reach Windows' Credential Manager. They run where DARKRAISE_CREDENTIAL_TESTS is 1, which the CI job
// remote-windows sets: on a person's computer only once its owner has said yes. What they write goes with the logon session,
// and is deleted before the test ends. A logon without a store fails them.
public sealed class CredentialManagerTests
{
    private const int NotFound = 1168;
    private const string Reason =
        "It reaches the Credential Manager of this computer, which it does only where DARKRAISE_CREDENTIAL_TESTS is 1.";

    private static bool IsSwitchedOn => Environment.GetEnvironmentVariable("DARKRAISE_CREDENTIAL_TESTS") == "1";

    [Fact]
    public void Windows_keeps_a_generic_credential_without_a_user_name()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        CredentialVault vault = CredentialVault.Session;
        string target = $"Darkraise.Tests/{Guid.NewGuid():N}";
        byte[] longest = [.. Enumerable.Range(0, WindowsSecretStore.MaxSecretLength).Select(i => (byte)(i % 251))];
        try
        {
            Assert.Equal(NotFound, vault.Read(target, out RemoteSecret? none));
            Assert.Null(none);
            Assert.Equal(NotFound, vault.Delete(target));

            Assert.Equal(0, vault.Write(target, longest));
            Assert.Equal(longest, Read(vault, target.ToUpperInvariant()));
            Assert.Equal(0, vault.List("darkraise.tests/*", out IReadOnlyList<string> targets));
            Assert.Contains(target, targets);

            // One byte more than Windows takes: the entry stays what it was.
            Assert.NotEqual(0, vault.Write(target, new byte[longest.Length + 1]));
            Assert.Equal(longest, Read(vault, target));

            Assert.Equal(0, vault.Write(target, []));
            Assert.Equal(Array.Empty<byte>(), Read(vault, target));

            Assert.Equal(0, vault.Delete(target));
            Assert.Equal(NotFound, vault.Read(target, out _));
            Assert.Equal(NotFound, vault.List(target + "*", out targets));
            Assert.Empty(targets);
        }
        finally
        {
            vault.Delete(target);
        }
    }

    [Fact]
    public async Task The_store_keeps_its_secrets_in_the_credential_manager()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        var store = new WindowsSecretStore("Darkraise.Tests", CredentialVault.Session);
        string name = $"DOMAIN\\ren\u00E9e@[2001:db8::1]:22 {Guid.NewGuid():N}";
        using RemoteSecret password = RemoteSecret.FromText("p\u00E4ssword");
        try
        {
            Assert.Null(await store.GetAsync(name));

            await store.SetAsync(name, password);
            Assert.Contains(name, await store.GetNamesAsync());
            using RemoteSecret? kept = await store.GetAsync(name);
            Assert.NotNull(kept);
            Assert.Equal(password.Span.ToArray(), kept.Span.ToArray());

            Assert.True(await store.RemoveAsync(name));
            Assert.False(await store.RemoveAsync(name));
            Assert.DoesNotContain(name, await store.GetNamesAsync());
        }
        finally
        {
            // Not through the store, whose exception would hide the first failure.
            CredentialVault.Session.Delete($"Darkraise.Tests/{name}");
        }
    }

    private static byte[]? Read(CredentialVault vault, string target)
    {
        Assert.Equal(0, vault.Read(target, out RemoteSecret? secret));
        using (secret)
        {
            return secret?.Span.ToArray();
        }
    }

    // A name that nobody has, so nothing is read.
    [Fact]
    public void Each_import_that_reads_credentials_reaches_Windows()
    {
        Assert.SkipUnless(IsSwitchedOn, Reason);
        string absent = $"Darkraise.Tests/{Guid.NewGuid():N}";

        int read = ErrorOf(NativeMethods.CredReadW(absent, NativeMethods.CRED_TYPE_GENERIC, 0, out _));
        int list = ErrorOf(NativeMethods.CredEnumerateW(absent + "/*", 0, out _, out _));

        Assert.Equal((NotFound, NotFound), (read, list));
    }

    private static int ErrorOf(bool succeeded) => succeeded ? 0 : Marshal.GetLastPInvokeError();
}
