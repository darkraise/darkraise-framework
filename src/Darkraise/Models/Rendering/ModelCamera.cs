using System.Numerics;

namespace Darkraise.Models.Rendering;

/// <summary>
/// A camera in model space, in perspective or, with <see cref="ParallelHeight"/>, without: right-handed, looking from <see cref="Position"/> at <see cref="Target"/>,
/// with depth from 0 at <see cref="Near"/> to 1 at <see cref="Far"/>.
/// </summary>
public sealed record ModelCamera
{
    // Far enough to be endless to eight bits, and near enough that single precision still tells two dots apart.
    private const float ParallelEyeHeights = 1e4f;

    /// <summary>The eye.</summary>
    public Vector3 Position { get; init; } = new(0, 0, 5);

    /// <summary>The point looked at.</summary>
    public Vector3 Target { get; init; }

    /// <summary>The direction that is up in the image.</summary>
    public Vector3 Up { get; init; } = Vector3.UnitY;

    /// <summary>The vertical field of view, in radians.</summary>
    public float VerticalFieldOfView { get; init; } = MathF.PI / 4;

    /// <summary>
    /// How much of the model the picture shows from top to bottom, when it is seen without perspective: what is far then
    /// looks as large as what is near, and <see cref="VerticalFieldOfView"/> does not count. Null for perspective.
    /// </summary>
    public float? ParallelHeight { get; init; }

    /// <summary>The distance of the near plane; nothing closer is drawn.</summary>
    public float Near { get; init; } = 0.1f;

    /// <summary>The distance of the far plane; nothing farther is drawn.</summary>
    public float Far { get; init; } = 100;

    /// <summary>The transform from model space to view space (row vectors).</summary>
    public Matrix4x4 View => Matrix4x4.CreateLookAt(Position, Target, Up);

    /// <summary>The transform from view space to clip space for an image of <paramref name="aspect"/> width per height.</summary>
    public Matrix4x4 Projection(float aspect) =>
        ParallelHeight is float height
            ? Matrix4x4.CreateOrthographic(height * aspect, height, Near, Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(VerticalFieldOfView, aspect, Near, Far);

    /// <summary>
    /// Where a surface is seen from, for the light it throws back: <see cref="Position"/>, or without perspective a place so
    /// far behind it that every line of sight runs the same way.
    /// </summary>
    public Vector3 Eye =>
        ParallelHeight is float height
            ? Position + (Vector3.Normalize(Position - Target) * height * ParallelEyeHeights)
            : Position;

    /// <summary>
    /// A camera that looks at <paramref name="bounds"/> from the front, a little from above and to the right, close
    /// enough that the box's bounding sphere fills the narrower side of an image of <paramref name="aspect"/>.
    /// </summary>
    /// <param name="bounds">What to frame; an empty box frames the unit cube around the origin.</param>
    /// <param name="aspect">The image's width per height.</param>
    /// <param name="verticalFieldOfView">The vertical field of view, in radians.</param>
    public static ModelCamera Frame(ModelBounds bounds, float aspect, float verticalFieldOfView = MathF.PI / 4)
    {
        if (bounds.IsEmpty)
            bounds = new ModelBounds(new Vector3(-0.5f), new Vector3(0.5f));
        float radius = MathF.Max(bounds.Size.Length() / 2, 1e-6f);
        float horizontal = 2 * MathF.Atan(MathF.Tan(verticalFieldOfView / 2) * aspect);
        float distance = radius / MathF.Sin(MathF.Min(verticalFieldOfView, horizontal) / 2);
        Vector3 direction = Vector3.Normalize(new Vector3(0.6f, 0.45f, 1));
        return new ModelCamera
        {
            Target = bounds.Center,
            Position = bounds.Center + (direction * distance),
            VerticalFieldOfView = verticalFieldOfView,
            Near = MathF.Max(distance - (radius * 1.01f), distance * 1e-3f),
            Far = distance + (radius * 1.01f),
        };
    }
}
