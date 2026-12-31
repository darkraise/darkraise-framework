namespace Darkraise.Video;

/// <summary>From where in another picture something comes, in parts of a pixel.</summary>
internal readonly record struct Vector(short X, short Y)
{
    internal bool IsZero => X == 0 && Y == 0;

    public static Vector operator -(Vector vector) => new((short)-vector.X, (short)-vector.Y);
}
