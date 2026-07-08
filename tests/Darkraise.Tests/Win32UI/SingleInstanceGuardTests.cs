namespace Darkraise.Tests.Win32UI;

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
}
