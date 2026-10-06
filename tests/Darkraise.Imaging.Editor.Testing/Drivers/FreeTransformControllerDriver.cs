namespace Darkraise.Imaging.Editor.Testing;

/// <summary>The free transform's internal grab radius, read through a method (D-ED9).</summary>
public static class FreeTransformControllerDriver
{
    public static double GrabRadiusForTest(this FreeTransformController controller) =>
        controller.GrabRadiusForTest;
}
