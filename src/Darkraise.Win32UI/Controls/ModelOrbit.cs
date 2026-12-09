namespace Darkraise.Win32UI.Controls;

using System.Numerics;
using Darkraise.Models.Rendering;

/// <summary>
/// A turntable camera: it looks at <see cref="Target"/> from <see cref="Distance"/>, turned <see cref="Yaw"/> about +Y
/// from +Z and raised <see cref="Pitch"/> toward +Y, which stays up in the image.
/// </summary>
/// <param name="Target">The point looked at.</param>
/// <param name="Yaw">The turn about +Y, in radians; 0 looks from +Z.</param>
/// <param name="Pitch">The elevation, in radians, held within ±89°.</param>
/// <param name="Distance">The distance from the target.</param>
/// <param name="FramingDistance">The distance that frames the model; zoom is held between 1% and 100 times it.</param>
/// <param name="Radius">The model's bounding radius, which places the near and far planes.</param>
internal readonly record struct ModelOrbit(
    Vector3 Target,
    float Yaw,
    float Pitch,
    float Distance,
    float FramingDistance,
    float Radius
)
{
    private const float FieldOfView = MathF.PI / 4;
    private const float MaxPitch = 89 * MathF.PI / 180;

    /// <summary>The renderer's framed view of <paramref name="bounds"/> (<see cref="ModelCamera.Frame"/>).</summary>
    public static ModelOrbit Default(ModelBounds bounds, float aspect)
    {
        ModelCamera framed = ModelCamera.Frame(bounds, aspect, FieldOfView);
        Vector3 offset = framed.Position - framed.Target;
        float distance = offset.Length();
        Vector3 direction = offset / distance;
        return new ModelOrbit(
            framed.Target,
            MathF.Atan2(direction.X, direction.Z),
            MathF.Asin(Math.Clamp(direction.Y, -1, 1)),
            distance,
            distance,
            RadiusOf(bounds)
        );
    }

    /// <summary>This view's direction, at the distance and centre that frame <paramref name="bounds"/>.</summary>
    public ModelOrbit Framed(ModelBounds bounds, float aspect)
    {
        ModelOrbit framed = Default(bounds, aspect);
        return framed with { Yaw = Yaw, Pitch = Pitch };
    }

    public ModelOrbit Orbited(float yaw, float pitch) =>
        this with
        {
            Yaw = Yaw + yaw,
            Pitch = Math.Clamp(Pitch + pitch, -MaxPitch, MaxPitch),
        };

    /// <summary>Moves the target in the view plane so a point at its depth follows a pointer moved by (dx, dy) pixels.</summary>
    /// <param name="dx">Pixels to the right.</param>
    /// <param name="dy">Pixels down.</param>
    /// <param name="viewHeight">The view's height in pixels.</param>
    public ModelOrbit Panned(float dx, float dy, float viewHeight)
    {
        if (!(viewHeight > 0))
            return this;
        float unit = 2 * Distance * MathF.Tan(FieldOfView / 2) / viewHeight;
        (Vector3 right, Vector3 up) = Axes();
        return this with { Target = Target - (right * dx * unit) + (up * dy * unit) };
    }

    public ModelOrbit Zoomed(float factor) =>
        this with
        {
            Distance = Math.Clamp(Distance * factor, FramingDistance * 0.01f, FramingDistance * 100),
        };

    public Vector3 Position => Target + (Direction * Distance);

    public ModelCamera Camera
    {
        get
        {
            // The far plane reaches past the floor grid, which fades out four radii from the model.
            float far = Distance + (Radius * 5);
            return new ModelCamera
            {
                Position = Position,
                Target = Target,
                VerticalFieldOfView = FieldOfView,
                Near = MathF.Max(Distance - (Radius * 1.01f), far * 1e-4f),
                Far = far,
            };
        }
    }

    private Vector3 Direction => new(MathF.Cos(Pitch) * MathF.Sin(Yaw), MathF.Sin(Pitch), MathF.Cos(Pitch) * MathF.Cos(Yaw));

    private (Vector3 Right, Vector3 Up) Axes()
    {
        Vector3 forward = -Direction;
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        return (right, Vector3.Cross(right, forward));
    }

    private static float RadiusOf(ModelBounds bounds) =>
        bounds.IsEmpty ? MathF.Sqrt(3) / 2 : MathF.Max(bounds.Size.Length() / 2, 1e-6f);
}
