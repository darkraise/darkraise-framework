using System.Numerics;

namespace Darkraise.Models.Rendering;

/// <summary>
/// Lines on the horizontal plane at <see cref="Height"/>, one every <see cref="CellSize"/> along X and Z from the origin,
/// hidden where a surface is in front of them and fading out toward <see cref="Radius"/> and where they crowd; the
/// line z = 0 is the X axis and x = 0 the Z axis.
/// </summary>
public sealed record FloorGrid
{
    /// <summary>The plane's Y.</summary>
    public float Height { get; init; }

    /// <summary>The distance between lines.</summary>
    public float CellSize { get; init; } = 1;

    /// <summary>The point the fade is measured from on the plane; its Y is ignored.</summary>
    public Vector3 Center { get; init; }

    /// <summary>The distance from <see cref="Center"/> at which the lines have faded out.</summary>
    public float Radius { get; init; } = 10;

    /// <summary>The lines' colour; its alpha is their opacity.</summary>
    public RenderColor LineColor { get; init; } = new(128, 128, 128, 160);

    /// <summary>The colour of the X axis, the line z = 0.</summary>
    public RenderColor XAxisColor { get; init; } = new(230, 60, 60, 255);

    /// <summary>The colour of the Z axis, the line x = 0.</summary>
    public RenderColor ZAxisColor { get; init; } = new(60, 110, 240, 255);

    /// <summary>A grid under <paramref name="bounds"/>, its cell the power of ten at or below the box's half diagonal.</summary>
    /// <param name="bounds">The model's bounds; an empty box is taken as the unit cube around the origin.</param>
    public static FloorGrid For(ModelBounds bounds)
    {
        if (bounds.IsEmpty)
            bounds = new ModelBounds(new Vector3(-0.5f), new Vector3(0.5f));
        float radius = MathF.Max(bounds.Size.Length() / 2, 1e-6f);
        return new FloorGrid
        {
            Height = bounds.Min.Y,
            CellSize = MathF.Pow(10, MathF.Floor(MathF.Log10(radius) + 1e-4f)),
            Center = bounds.Center,
            Radius = radius * 4,
        };
    }
}
