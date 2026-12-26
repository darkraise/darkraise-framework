namespace Darkraise.Win32UI.Tests;

using System.Security.AccessControl;
using Darkraise.Win32UI.Application;

public class SingleInstanceGuardTests
{
    [Fact]
    public void SecondAcquire_SameName_Fails_UntilFirstReleased()
    {
        var name = $"darkraise-test-{Guid.NewGuid():N}";

        var first = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(first);

        Assert.Null(SingleInstanceGuard.TryAcquire(name));

        first!.Dispose();
        using var again = SingleInstanceGuard.TryAcquire(name);
        Assert.NotNull(again);
    }

    [Fact]
    public void DifferentNames_DoNotConflict()
    {
        using var a = SingleInstanceGuard.TryAcquire($"darkraise-test-{Guid.NewGuid():N}");
        using var b = SingleInstanceGuard.TryAcquire($"darkraise-test-{Guid.NewGuid():N}");

        Assert.NotNull(a);
        Assert.NotNull(b);
    }

    // What a second launch meets while the first copy runs as administrator.
    [Fact]
    public void AnInstanceThatWindowsDeniesAccessTo_CountsAsRunning()
    {
        var name = $"darkraise-test-{Guid.NewGuid():N}";
        var nobody = new SemaphoreSecurity();
        nobody.SetSecurityDescriptorSddlForm("D:P");
        using var held = SemaphoreAcl.Create(1, 1, @"Local\" + name, out _, nobody);

        Assert.Null(SingleInstanceGuard.TryAcquire(name));
    }
}
