using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>A point of a <see cref="MeshPaint"/>.</summary>
/// <param name="Position">The place.</param>
/// <param name="Color">Red, green, blue and alpha, 0 to 1, the colours not multiplied by the alpha.</param>
public readonly record struct MeshVertex(PointD Position, Vector4 Color);
