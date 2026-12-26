using Darkraise.Remote;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// What the vault makes of the memory that Windows hands out. The tests that reach the Credential Manager itself are in
// CredentialManagerTests.
public sealed class CredentialVaultTests
{
    [Fact]
    public void Only_the_vault_of_the_tests_forgets_at_the_end_of_the_session()
    {
        Assert.Equal(NativeMethods.CRED_PERSIST_LOCAL_MACHINE, CredentialVault.Computer.Persistence);
        Assert.Equal(NativeMethods.CRED_PERSIST_SESSION, CredentialVault.Session.Persistence);
    }

    [Fact]
    public unsafe void A_secret_is_taken_out_of_windows_memory_and_cleared_there()
    {
        byte[] blob = [1, 0, 0xFF, 4];
        fixed (byte* bytes = blob)
        {
            NativeMethods.CREDENTIALW credential = Credential(null, bytes, blob.Length);

            using RemoteSecret secret = CredentialVault.TakeSecret((nint)(&credential));

            Assert.Equal(new byte[] { 1, 0, 0xFF, 4 }, secret.Span.ToArray());
        }

        Assert.Equal(new byte[4], blob);
    }

    [Fact]
    public unsafe void The_bytes_in_windows_memory_are_cleared_when_no_secret_can_be_made_of_them()
    {
        byte[] blob = [1, 2, 3];
        byte[]? seen = null;
        fixed (byte* bytes = blob)
        {
            NativeMethods.CREDENTIALW credential = Credential(null, bytes, blob.Length);
            nint address = (nint)(&credential);

            Assert.Throws<InvalidOperationException>(() =>
                CredentialVault.TakeSecret(
                    address,
                    given =>
                    {
                        seen = given.ToArray();
                        throw new InvalidOperationException();
                    }
                )
            );
        }

        Assert.Equal(new byte[] { 1, 2, 3 }, seen);
        Assert.Equal(new byte[3], blob);
    }

    [Fact]
    public unsafe void A_credential_without_bytes_is_an_empty_secret()
    {
        NativeMethods.CREDENTIALW credential = Credential(null, null, 0);

        using RemoteSecret secret = CredentialVault.TakeSecret((nint)(&credential));

        Assert.Equal(0, secret.Length);
    }

    [Fact]
    public unsafe void A_list_gives_the_generic_targets_and_clears_every_secret()
    {
        byte[] first = [1, 2];
        byte[] domain = [3, 4, 5];
        byte[] unnamed = [6];
        fixed (
            byte* firstBytes = first,
                domainBytes = domain,
                unnamedBytes = unnamed
        )
        fixed (
            char* a = "Example/a",
                b = "Example/b",
                c = "Example/c"
        )
        {
            NativeMethods.CREDENTIALW* credentials = stackalloc NativeMethods.CREDENTIALW[4];
            credentials[0] = Credential(a, firstBytes, first.Length);
            credentials[1] = Credential(b, domainBytes, domain.Length);
            // CRED_TYPE_DOMAIN_PASSWORD, which a filter lets through as well.
            credentials[1].Type = 2;
            credentials[2] = Credential(null, unnamedBytes, unnamed.Length);
            credentials[3] = Credential(c, null, 0);
            NativeMethods.CREDENTIALW** list = stackalloc NativeMethods.CREDENTIALW*[4];
            for (int i = 0; i < 4; i++)
            {
                list[i] = &credentials[i];
            }

            Assert.Equal(new[] { "Example/a", "Example/c" }, CredentialVault.TakeTargets((nint)list, 4).ToArray());
        }

        Assert.Equal(new byte[2], first);
        Assert.Equal(new byte[3], domain);
        Assert.Equal(new byte[1], unnamed);
    }

    private static unsafe NativeMethods.CREDENTIALW Credential(char* target, byte* blob, int length) =>
        new()
        {
            Type = NativeMethods.CRED_TYPE_GENERIC,
            TargetName = (nint)target,
            CredentialBlob = (nint)blob,
            CredentialBlobSize = (uint)length,
        };
}
