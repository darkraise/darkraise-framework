namespace Darkraise.Win32UI.Tests;

using System.Numerics;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Controls;

public class ModelOrbitTests
{
    private static readonly ModelBounds Box = new(new Vector3(-1, 0, -2), new Vector3(3, 2, 2));

    [Fact]
    public void Default_IsTheFramedCameraOfTheRenderer()
    {
        ModelCamera framed = ModelCamera.Frame(Box, 1.5f);

        ModelCamera camera = ModelOrbit.Default(Box, 1.5f).Camera;

        Assert.Equal(framed.Target, camera.Target);
        Assert.True(Vector3.Distance(framed.Position, camera.Position) < 1e-3f, $"{camera.Position} for {framed.Position}");
        Assert.Equal(framed.VerticalFieldOfView, camera.VerticalFieldOfView);
    }

    [Fact]
    public void Camera_SeesTheWholeModelBetweenItsNearAndFarPlanes()
    {
        ModelOrbit orbit = ModelOrbit.Default(Box, 1f);
        float radius = Box.Size.Length() / 2;

        ModelCamera camera = orbit.Camera;

        Assert.True(camera.Near > 0 && camera.Near < orbit.Distance - radius, $"near {camera.Near}");
        Assert.True(camera.Far > orbit.Distance + radius, $"far {camera.Far}");
    }

    [Fact]
    public void Orbited_TurnsAboutTheTarget_KeepingTheDistance_AndHoldsThePitchShortOfTheVertical()
    {
        ModelOrbit orbit = ModelOrbit.Default(Box, 1f);

        ModelOrbit turned = orbit.Orbited(MathF.PI / 2, 0);
        ModelOrbit over = orbit.Orbited(0, 10);

        Assert.Equal(orbit.Distance, Vector3.Distance(turned.Camera.Position, Box.Center), 1e-3f);
        Assert.Equal(orbit.Camera.Position.Y, turned.Camera.Position.Y, 1e-3f);
        Assert.Equal(89 * MathF.PI / 180, over.Pitch, 1e-5f);
        Assert.Equal(-89 * MathF.PI / 180, orbit.Orbited(0, -10).Pitch, 1e-5f);
    }

    [Fact]
    public void Panned_MovesTheTarget_SoThePointUnderThePointerFollowsIt()
    {
        ModelOrbit orbit = ModelOrbit.Default(Box, 1f);

        ModelOrbit panned = orbit.Panned(10, -20, 100);

        (float x, float y) = Project(panned.Camera, Box.Center, 100);
        Assert.Equal(60, x, 0.01f);
        Assert.Equal(30, y, 0.01f);
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(1e-6f, 0.01f)]
    [InlineData(1e6f, 100f)]
    public void Zoomed_ScalesTheDistance_WithinAHundredthAndAHundredTimesTheFramingDistance(float factor, float ratio)
    {
        ModelOrbit orbit = ModelOrbit.Default(Box, 1f);

        Assert.Equal(orbit.Distance * ratio, orbit.Zoomed(factor).Distance, orbit.Distance * 1e-4f);
    }

    [Fact]
    public void Framed_ReturnsToTheFramingDistanceAndCentre_KeepingTheDirection()
    {
        ModelOrbit orbit = ModelOrbit.Default(Box, 1f);
        ModelOrbit moved = orbit.Orbited(1, 0.3f).Panned(30, 10, 100).Zoomed(0.2f);

        ModelOrbit framed = moved.Framed(Box, 1f);

        Assert.Equal(Box.Center, framed.Target);
        Assert.Equal(orbit.Distance, framed.Distance, 1e-4f);
        Assert.Equal(moved.Yaw, framed.Yaw);
        Assert.Equal(moved.Pitch, framed.Pitch);
    }

    // The pixel of a square view of size × size where a point appears.
    private static (float X, float Y) Project(ModelCamera camera, Vector3 point, float size)
    {
        Vector4 clip = Vector4.Transform(new Vector4(point, 1), camera.View * camera.Projection(1));
        return (((clip.X / clip.W) + 1) / 2 * size, (1 - (clip.Y / clip.W)) / 2 * size);
    }
}
