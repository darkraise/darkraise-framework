namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The develop coordinator's internal seams, forwarded under their own names (D-ED9).</summary>
public static class DevelopSessionCoordinatorDriver
{
    public const string RecapturedNotice = DevelopSessionCoordinator.RecapturedNotice;

    public static Task DrainForTest(this DevelopSessionCoordinator coordinator) =>
        coordinator.DrainForTest();
}
