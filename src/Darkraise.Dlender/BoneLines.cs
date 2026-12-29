using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rendering;

namespace Darkraise.Dlender;

/// <summary>Draws a mesh's bones over a picture of it: a dot for each joint, a line to each bone that hangs on it.</summary>
internal static class BoneLines
{
    // Blue, green, red, as the picture has them.
    private static readonly (byte B, byte G, byte R) Left = (230, 110, 20),
        Right = (20, 120, 245),
        Middle = (60, 160, 30),
        Rim = (255, 255, 255);

    /// <summary>Draws them.</summary>
    /// <param name="picture">A square picture of four bytes a dot, blue first.</param>
    /// <param name="camera">What it was drawn with.</param>
    /// <param name="skin">The bones in the pose of the picture.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static void Draw(PixelBuffer picture, ModelCamera camera, PolygonSkin skin, CancellationToken cancellationToken)
    {
        Matrix4x4 onto = camera.View * camera.Projection(1);
        Vector2?[] at = [.. skin.Bones.Select(bone => Dot(bone.Place))];
        float thick = MathF.Max(picture.Width / 400f, 0.75f);
        // The rims of all first, so that no line has another's rim over it.
        foreach (bool rim in new[] { true, false })
        {
            float more = rim ? thick : 0;
            for (int i = 0; i < at.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PolygonBone bone = skin.Bones[i];
                if (at[i] is not Vector2 here)
                    continue;
                (byte, byte, byte) colour = rim ? Rim : ColourOf(bone.Name);
                if (bone.Parent >= 0 && at[bone.Parent] is Vector2 parent)
                    Line(picture, parent, here, (thick / 2) + more, colour);
                Line(picture, here, here, (thick * 1.6f) + more, colour);
            }
        }

        Vector2? Dot(Vector3 place)
        {
            Vector4 seen = Vector4.Transform(new Vector4(place.X, place.Z, -place.Y, 1), onto);
            var dot = new Vector2(((seen.X / seen.W) + 1) / 2 * picture.Width, (1 - (seen.Y / seen.W)) / 2 * picture.Height);
            // Behind the viewer, or so far beside the picture that a line there would be of no use.
            return seen.W > 0 && dot.Length() < 1e6f ? dot : null;
        }
    }

    private static (byte, byte, byte) ColourOf(string name) =>
        name.Contains("Left", StringComparison.OrdinalIgnoreCase) ? Left
        : name.Contains("Right", StringComparison.OrdinalIgnoreCase) ? Right
        : Middle;

    /// <summary>Fills every dot that is no farther than some dots from a line; a line of no length is a round dot.</summary>
    private static void Line(PixelBuffer picture, Vector2 from, Vector2 to, float half, (byte B, byte G, byte R) colour)
    {
        (Vector2 low, Vector2 high) = (Vector2.Min(from, to) - new Vector2(half), Vector2.Max(from, to) + new Vector2(half));
        Vector2 along = to - from;
        float length = along.LengthSquared();
        for (int y = Math.Max(0, (int)low.Y); y <= Math.Min(picture.Height - 1, (int)high.Y); y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            // Only beside the part of the line that is near this row, or a long line would cost its whole box.
            (double left, double right) = Beside(y + 0.5);
            for (int x = Math.Max(0, (int)left); x <= Math.Min(picture.Width - 1, (int)right); x++)
            {
                var dot = new Vector2(x + 0.5f, y + 0.5f);
                float share = length > 0 ? Math.Clamp(Vector2.Dot(dot - from, along) / length, 0, 1) : 0;
                if (Vector2.DistanceSquared(dot, from + (along * share)) <= half * half)
                    (row[4 * x], row[(4 * x) + 1], row[(4 * x) + 2], row[(4 * x) + 3]) = (colour.B, colour.G, colour.R, 255);
            }
        }

        (double, double) Beside(double y)
        {
            double down = (double)to.Y - from.Y;
            if (down == 0)
                return (low.X, high.X);
            double one = Math.Clamp((y - half - from.Y) / down, 0, 1);
            double other = Math.Clamp((y + half - from.Y) / down, 0, 1);
            double across = (double)to.X - from.X;
            (double a, double b) = (from.X + (across * one), from.X + (across * other));
            return (Math.Min(a, b) - half - 1, Math.Max(a, b) + half + 1);
        }
    }
}
