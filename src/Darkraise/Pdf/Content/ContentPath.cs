// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/cfx_path.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;

namespace Darkraise.Pdf.Content;

internal enum PathStep : byte
{
    Move,
    Line,

    /// <summary>One of three points in a row that make a curve.</summary>
    Curve,
}

/// <param name="Position">Where it is.</param>
/// <param name="Step">How the path comes there.</param>
/// <param name="Closes">Whether a line goes back from here to where the figure began.</param>
internal readonly record struct PathPoint(Vector2 Position, PathStep Step, bool Closes = false);

/// <summary>Lines and curves.</summary>
internal sealed class ContentPath
{
    private readonly PathPoint[] _points;
    private PathPoint[]? _corners;

    /// <param name="points">Its points, of which the first is a move and curves have three each.</param>
    internal ContentPath(PathPoint[] points)
    {
        _points = points;
        Vector2 low = points[0].Position,
            high = low;
        foreach (PathPoint point in points)
        {
            low = Vector2.Min(low, point.Position);
            high = Vector2.Max(high, point.Position);
        }

        Box = new ContentBox(low.X, low.Y, high.X, high.Y);
    }

    internal ReadOnlySpan<PathPoint> Points => _points;

    /// <summary>The box around its points.</summary>
    internal ContentBox Box { get; }

    internal static ContentPath Rectangle(ContentBox box) =>
        new([
            new PathPoint(new Vector2(box.Left, box.Bottom), PathStep.Move),
            new PathPoint(new Vector2(box.Left, box.Top), PathStep.Line),
            new PathPoint(new Vector2(box.Right, box.Top), PathStep.Line),
            new PathPoint(new Vector2(box.Right, box.Bottom), PathStep.Line),
            new PathPoint(new Vector2(box.Left, box.Bottom), PathStep.Line, true),
        ]);

    internal ContentPath Transform(Matrix3x2 matrix) =>
        matrix.IsIdentity
            ? this
            : new ContentPath(
                Array.ConvertAll(_points, point => point with { Position = Vector2.Transform(point.Position, matrix) })
            );

    /// <summary>The rectangle it is once a matrix has moved it; null when it is none, or lies aslant.</summary>
    internal ContentBox? GetRectangle(in Matrix3x2 matrix)
    {
        // A long path may be asked about once for each clip after it.
        PathPoint[] points = _corners ??= GetCorners();
        if (
            points.Length is not (4 or 5)
            || (points.Length == 4 && !points[3].Closes)
            || (points.Length == 5 && !AreEqual(points[0].Position, points[4].Position))
            || AreEqual(points[0].Position, points[2].Position)
            || AreEqual(points[1].Position, points[3].Position)
        )
        {
            return null;
        }

        Vector2 first = Vector2.Transform(points[0].Position, matrix),
            before = first,
            opposite = first;
        for (int i = 1; i < points.Length; i++)
        {
            if (points[i].Step != PathStep.Line)
                return null;
            Vector2 at = Vector2.Transform(points[i].Position, matrix);
            if (IsAslant(at, before) || (i == 3 && IsAslant(at, first)))
                return null;
            if (i == 2)
                opposite = at;
            before = at;
        }

        Vector2 low = Vector2.Min(first, opposite),
            high = Vector2.Max(first, opposite);
        return new ContentBox(low.X, low.Y, high.X, high.Y);
    }

    /// <summary>Adds it to a drawing.</summary>
    internal void AddTo(PathBuilder path, in Matrix3x2 matrix)
    {
        for (int i = 0; i < _points.Length; i++)
        {
            Vector2 at = Vector2.Transform(_points[i].Position, matrix);
            switch (_points[i].Step)
            {
                case PathStep.Move:
                    path.MoveTo(at.X, at.Y);
                    break;
                case PathStep.Line:
                    path.LineTo(at.X, at.Y);
                    break;
                default:
                    Vector2 second = Vector2.Transform(_points[i + 1].Position, matrix),
                        end = Vector2.Transform(_points[i + 2].Position, matrix);
                    path.CubicTo(at.X, at.Y, second.X, second.Y, end.X, end.Y);
                    i += 2;
                    break;
            }

            if (_points[i].Closes)
                path.Close();
        }
    }

    internal GraphicsPath ToGraphics(in Matrix3x2 matrix)
    {
        var path = new PathBuilder();
        AddTo(path, matrix);
        return path.ToPath();
    }

    // Leaves out points that say nothing about a rectangle: those that repeat one, and those on a side.
    private PathPoint[] GetCorners()
    {
        if (_points.Length < 5 || (_points.Length == 5 && AreEqual(_points[0].Position, _points[4].Position)))
            return _points;
        int wanted = AreEqual(_points[0].Position, _points[^1].Position) ? 5 : 4;
        if (wanted == 4 && !_points[^1].Closes)
            return [];
        var left = new List<PathPoint>(wanted) { _points[0] };
        for (int i = 1; i < _points.Length; i++)
        {
            if (left.Count + _points.Length - i == wanted)
            {
                left.AddRange(_points.AsSpan(i));
                break;
            }

            PathPoint point = _points[i];
            Vector2 before = left[^1].Position;
            if (point.Step == PathStep.Line && !left[^1].Closes)
            {
                bool isLast = i == _points.Length - 1;
                if (!point.Closes)
                {
                    if (AreEqual(point.Position, before))
                        continue;
                    if (
                        !isLast
                        && _points[i + 1].Step == PathStep.Line
                        && IsBetween(before, point.Position, _points[i + 1].Position)
                    )
                        continue;
                }
                else if (isLast && (AreEqual(point.Position, before) || IsBetween(before, point.Position, _points[0].Position)))
                {
                    left[^1] = left[^1] with { Closes = true };
                    continue;
                }
            }

            if (left.Count >= wanted)
                return [];
            left.Add(point);
        }

        return [.. left];
    }

    private static bool AreEqual(float a, float b) => Math.Abs(a - b) < 0.0001f;

    private static bool AreEqual(Vector2 a, Vector2 b) => AreEqual(a.X, b.X) && AreEqual(a.Y, b.Y);

    private static bool IsAslant(Vector2 a, Vector2 b) => !AreEqual(a.X, b.X) && !AreEqual(a.Y, b.Y);

    private static bool IsBetween(Vector2 before, Vector2 point, Vector2 next)
    {
        if (AreEqual(before.Y, point.Y) && AreEqual(point.Y, next.Y))
            return (before.X < point.X && point.X < next.X) || (before.X > point.X && point.X > next.X);
        if (AreEqual(before.X, point.X) && AreEqual(point.X, next.X))
            return (before.Y < point.Y && point.Y < next.Y) || (before.Y > point.Y && point.Y > next.Y);
        return false;
    }
}
