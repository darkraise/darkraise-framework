using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

// A credential that would outlive the logon, on GitHub's runner alone and under the switch of CredentialManagerTests.
public sealed class RunnerCredentialTests
{
    // CRED_PERSIST_LOCAL_MACHINE: later logons of this user see it, and those on other computers do not, which 3 would mean.
    private const uint ThisComputer = 2;
    private const uint ThisLogon = 1;
    private const int NotFound = 1168;

    [Fact]
    public void What_the_store_keeps_outlives_the_logon_and_stays_on_this_computer()
    {
        Assert.SkipUnless(CredentialManagerTests.IsSwitchedOn, CredentialManagerTests.Reason);
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        string target = $"Darkraise.Tests/{Guid.NewGuid():N}";
        CredentialVault vault = CredentialVault.Computer;
        try
        {
            Assert.Equal(0, vault.Write(target, "secret"u8));
            Assert.Equal(ThisComputer, PersistenceOf(target));
            Assert.Equal(0, vault.Delete(target));
            Assert.Equal(NotFound, vault.Read(target, out _));

            // The same entry for the logon alone reads as another number.
            Assert.Equal(0, CredentialVault.Session.Write(target, "secret"u8));
            Assert.Equal(ThisLogon, PersistenceOf(target));
        }
        finally
        {
            vault.Delete(target);
        }

        Assert.Equal(NotFound, vault.Read(target, out _));
    }

    private static unsafe uint PersistenceOf(string target)
    {
        bool isRead = NativeMethods.CredReadW(target, NativeMethods.CRED_TYPE_GENERIC, 0, out nint credential);
        Assert.True(isRead, $"Windows error {Marshal.GetLastPInvokeError()}");
        try
        {
            return ((NativeMethods.CREDENTIALW*)credential)->Persist;
        }
        finally
        {
            NativeMethods.CredFree(credential);
        }
    }
}
