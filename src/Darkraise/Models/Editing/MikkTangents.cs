// This is an altered version of mikktspace.c, written anew in C#; the original is Morten S. Mikkelsen's.
//
//  Copyright (C) 2011 by Morten S. Mikkelsen
//
//  This software is provided 'as-is', without any express or implied
//  warranty.  In no event will the authors be held liable for any damages
//  arising from the use of this software.
//
//  Permission is granted to anyone to use this software for any purpose,
//  including commercial applications, and to alter it and redistribute it
//  freely, subject to the following restrictions:
//
//  1. The origin of this software must not be misrepresented; you must not
//     claim that you wrote the original software. If you use this software
//     in a product, an acknowledgment in the product documentation would be
//     appreciated but is not required.
//  2. Altered source versions must be plainly marked as such, and must not be
//     misrepresented as being the original software.
//  3. This notice may not be removed or altered from any source distribution.

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Models.Editing;

/// <summary>
/// Tangents in the MikkTSpace basis, in which game engines and modelling programs read a normal map. A map fits a mesh only
/// where both were made with the same tangents; <see cref="ModelGeometry.ComputeTangents"/> gives others.
/// </summary>
[Experimental("DRMODEL001")]
public static class MikkTangents
{
    /// <summary>
    /// The tangent of every corner of a mesh of triangles. XYZ is the direction in which U grows, W the side of the third
    /// direction: normal × tangent × W points to where V grows. V runs up, 0 at the lower rim of the picture; for a model,
    /// whose V runs down, give 1 - V.
    /// </summary>
    /// <param name="positions">Three positions a triangle.</param>
    /// <param name="normals">The normal of each corner, of length 1.</param>
    /// <param name="uvs">The UV of each corner.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>One tangent a corner. Corners of the same place, normal and UV that hang together share one.</returns>
    public static Vector4[] Of(
        ReadOnlySpan<Vector3> positions,
        ReadOnlySpan<Vector3> normals,
        ReadOnlySpan<Vector2> uvs,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(positions.Length % 3, 0, nameof(positions));
        ArgumentOutOfRangeException.ThrowIfNotEqual(normals.Length, positions.Length, nameof(normals));
        ArgumentOutOfRangeException.ThrowIfNotEqual(uvs.Length, positions.Length, nameof(uvs));
        return new Work(positions, normals, uvs, cancellationToken).Run();
    }

    [Flags]
    private enum Kind : byte
    {
        None = 0,

        /// <summary>Two corners lie on one place.</summary>
        Empty = 1,

        /// <summary>Its UVs tell no direction, so it goes along with any neighbour.</summary>
        WithAny = 2,

        /// <summary>Its UVs run the way its corners do.</summary>
        Forward = 4,
    }

    private struct Triangle
    {
        public Vector3 AlongU;
        public Vector3 AlongV;
        public Kind Kind;
    }

    private sealed class Work
    {
        // The cosine of the angle past which two directions round one point are not mixed: 180 degrees, as all programs take it.
        private const float LeastCosine = -1;

        private readonly Vector3[] _positions;
        private readonly Vector3[] _normals;
        private readonly Vector2[] _uvs;
        private readonly CancellationToken _cancellation;

        // The first corner that has the same place, normal and UV.
        private readonly int[] _same;
        private readonly Triangle[] _triangles;

        // For each side of a triangle, which begins at the corner of its number, the triangle behind it, or -1.
        private readonly int[] _neighbours;

        // For each corner the first corner of the group it was put into, or -1.
        private readonly int[] _groupOf;
        private readonly Vector4[] _tangents;

        public Work(
            ReadOnlySpan<Vector3> positions,
            ReadOnlySpan<Vector3> normals,
            ReadOnlySpan<Vector2> uvs,
            CancellationToken cancellation
        )
        {
            (_positions, _normals, _uvs) = (positions.ToArray(), normals.ToArray(), uvs.ToArray());
            _cancellation = cancellation;
            _same = new int[positions.Length];
            _triangles = new Triangle[positions.Length / 3];
            _neighbours = new int[positions.Length];
            _groupOf = new int[positions.Length];
            _tangents = new Vector4[positions.Length];
            Array.Fill(_neighbours, -1);
            Array.Fill(_groupOf, -1);
            Array.Fill(_tangents, new Vector4(1, 0, 0, -1));
        }

        public Vector4[] Run()
        {
            FindSame();
            for (int t = 0; t < _triangles.Length; t++)
            {
                Listen(t);
                _triangles[t] = Directions(t);
            }

            FindNeighbours();
            var members = new List<int>();
            for (int corner = 0; corner < _same.Length; corner++)
            {
                Listen(corner);
                Kind kind = _triangles[corner / 3].Kind;
                if ((kind & (Kind.WithAny | Kind.Empty)) != 0 || _groupOf[corner] >= 0)
                    continue;
                Gather(corner, members);
                members.Sort();
                GiveTangents(members, (kind & Kind.Forward) != 0);
            }

            FillEmpty();
            return _tangents;
        }

        private void Listen(int count)
        {
            if ((count & 0xFFF) == 0)
                _cancellation.ThrowIfCancellationRequested();
        }

        private void FindSame()
        {
            var first = new Dictionary<(Vector3, Vector3, Vector2), int>(_same.Length);
            for (int corner = 0; corner < _same.Length; corner++)
            {
                Listen(corner);
                ref int same = ref CollectionsMarshal.GetValueRefOrAddDefault(
                    first,
                    (_positions[corner], _normals[corner], _uvs[corner]),
                    out bool there
                );
                if (!there)
                    same = corner;
                _same[corner] = same;
            }
        }

        private Triangle Directions(int t)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (_positions[t * 3], _positions[(t * 3) + 1], _positions[(t * 3) + 2]);
            if (a == b || a == c || b == c)
                return new Triangle { Kind = Kind.Empty };
            (Vector2 ua, Vector2 ub, Vector2 uc) = (_uvs[t * 3], _uvs[(t * 3) + 1], _uvs[(t * 3) + 2]);
            float bu = ub.X - ua.X;
            float bv = ub.Y - ua.Y;
            float cu = uc.X - ua.X;
            float cv = uc.Y - ua.Y;
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            float area = (bu * cv) - (bv * cu);
            Vector3 alongU = Scale(cv, ab) - Scale(bv, ac);
            Vector3 alongV = Scale(-cu, ab) + Scale(bu, ac);
            Kind forward = area > 0 ? Kind.Forward : Kind.None;
            if (!NotZero(area))
                return new Triangle { Kind = Kind.WithAny | forward };

            float lengthU = Length(alongU);
            float lengthV = Length(alongV);
            float sign = area > 0 ? 1 : -1;
            float all = MathF.Abs(area);
            return new Triangle
            {
                AlongU = NotZero(lengthU) ? Scale(sign / lengthU, alongU) : default,
                AlongV = NotZero(lengthV) ? Scale(sign / lengthV, alongV) : default,
                Kind = forward | (NotZero(lengthU / all) && NotZero(lengthV / all) ? Kind.None : Kind.WithAny),
            };
        }

        /// <summary>Joins triangles along edges whose corners are the same on both sides, each side with one other at most.</summary>
        private void FindNeighbours()
        {
            var sidesAt = new Dictionary<(int, int), List<int>>(_same.Length / 2);
            for (int side = 0; side < _same.Length; side++)
            {
                Listen(side);
                if ((_triangles[side / 3].Kind & Kind.Empty) != 0)
                    continue;
                (int from, int to) = (_same[side], _same[Next(side)]);
                ref List<int>? sides = ref CollectionsMarshal.GetValueRefOrAddDefault(
                    sidesAt,
                    from < to ? (from, to) : (to, from),
                    out _
                );
                (sides ??= new List<int>(2)).Add(side);
            }

            foreach (List<int> sides in sidesAt.Values)
            {
                for (int i = 0; i < sides.Count; i++)
                {
                    // All triangles of a mesh may stand on one edge, and each is then held against each.
                    _cancellation.ThrowIfCancellationRequested();
                    for (int k = i + 1; k < sides.Count && _neighbours[sides[i]] < 0; k++)
                    {
                        if (_same[sides[i]] == _same[sides[k]] || _neighbours[sides[k]] >= 0)
                            continue;
                        _neighbours[sides[i]] = sides[k] / 3;
                        _neighbours[sides[k]] = sides[i] / 3;
                    }
                }
            }
        }

        /// <summary>
        /// The triangles round one corner that are reached over edges and run the same way in the picture. One without a
        /// direction of its own takes the way of the first group that reaches it.
        /// </summary>
        private void Gather(int start, List<int> members)
        {
            members.Clear();
            int same = _same[start];
            Kind way = _triangles[start / 3].Kind & Kind.Forward;
            var pending = new Stack<int>();
            Take(start);
            while (pending.TryPop(out int t))
            {
                int corner = t * 3;
                while (_same[corner] != same)
                    corner++;
                if (_groupOf[corner] >= 0)
                    continue;
                ref Triangle triangle = ref _triangles[t];
                bool free = _groupOf[t * 3] < 0 && _groupOf[(t * 3) + 1] < 0 && _groupOf[(t * 3) + 2] < 0;
                if ((triangle.Kind & Kind.WithAny) != 0 && free)
                    triangle.Kind = (triangle.Kind & ~Kind.Forward) | way;
                if ((triangle.Kind & Kind.Forward) == way)
                    Take(corner);
            }

            void Take(int corner)
            {
                _groupOf[corner] = start;
                members.Add(corner);
                (int left, int right) = (_neighbours[corner], _neighbours[Before(corner)]);
                if (right >= 0)
                    pending.Push(right);
                if (left >= 0)
                    pending.Push(left);
            }
        }

        private void GiveTangents(List<int> members, bool forward)
        {
            Vector3 normal = _normals[_same[members[0]]];
            var alongU = new Vector3[members.Count];
            var alongV = new Vector3[members.Count];
            for (int i = 0; i < alongU.Length; i++)
            {
                alongU[i] = Flat(_triangles[members[i] / 3].AlongU, normal);
                alongV[i] = Flat(_triangles[members[i] / 3].AlongV, normal);
            }

            float side = forward ? 1 : -1;
            if (LieTogether(alongU) && LieTogether(alongV))
            {
                var one = new Vector4(Mean(members, alongU, normal), side);
                foreach (int corner in members)
                    _tangents[corner] = one;
                return;
            }

            // Some point against each other: each corner leaves those out that point against its own.
            var some = new List<int>();
            for (int i = 0; i < alongU.Length; i++)
            {
                _cancellation.ThrowIfCancellationRequested();
                some.Clear();
                bool any = (_triangles[members[i] / 3].Kind & Kind.WithAny) != 0;
                for (int k = 0; k < alongU.Length; k++)
                {
                    if (
                        any
                        || i == k
                        || (_triangles[members[k] / 3].Kind & Kind.WithAny) != 0
                        || (Dot(alongU[i], alongU[k]) > LeastCosine && Dot(alongV[i], alongV[k]) > LeastCosine)
                    )
                        some.Add(k);
                }

                Vector3[] own = [.. some.Select(k => alongU[k])];
                _tangents[members[i]] = new Vector4(Mean([.. some.Select(k => members[k])], own, normal), side);
            }
        }

        /// <summary>Whether all directions lie well within one half of the plane, so that no two are against each other.</summary>
        private static bool LieTogether(Vector3[] directions)
        {
            Vector3 middle = default;
            foreach (Vector3 direction in directions)
                middle += direction;
            float length = Length(middle);
            foreach (Vector3 direction in directions)
            {
                if (direction != default && !(Dot(direction, middle) > 0.01f * length))
                    return false;
            }

            return true;
        }

        /// <summary>The mean of the directions, each by the angle its triangle has at the corner.</summary>
        private Vector3 Mean(List<int> corners, Vector3[] directions, Vector3 normal)
        {
            Vector3 sum = default;
            for (int i = 0; i < directions.Length; i++)
            {
                int corner = corners[i];
                if ((_triangles[corner / 3].Kind & Kind.WithAny) != 0)
                    continue;
                Vector3 at = _positions[corner];
                Vector3 one = Flat(_positions[Before(corner)] - at, normal);
                Vector3 other = Flat(_positions[Next(corner)] - at, normal);
                float angle = (float)Math.Acos(Math.Clamp(Dot(one, other), -1, 1));
                sum += Scale(angle, directions[i]);
            }

            return Unit(sum);
        }

        /// <summary>A triangle without a surface takes the tangents of others at the same corners.</summary>
        private void FillEmpty()
        {
            var good = new Dictionary<int, int>();
            for (int corner = 0; corner < _same.Length; corner++)
            {
                Listen(corner);
                if ((_triangles[corner / 3].Kind & Kind.Empty) == 0)
                    good.TryAdd(_same[corner], corner);
            }

            for (int corner = 0; corner < _same.Length; corner++)
            {
                Listen(corner);
                if ((_triangles[corner / 3].Kind & Kind.Empty) != 0 && good.TryGetValue(_same[corner], out int other))
                    _tangents[corner] = _tangents[other];
            }
        }

        private static int Next(int corner) => corner % 3 == 2 ? corner - 2 : corner + 1;

        private static int Before(int corner) => corner % 3 == 0 ? corner + 2 : corner - 1;

        // The sums are written out one by one, so that every machine rounds them the same way.
        private static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

        private static float Length(Vector3 v) => MathF.Sqrt(Dot(v, v));

        private static Vector3 Scale(float by, Vector3 v) => new(by * v.X, by * v.Y, by * v.Z);

        private static bool NotZero(float x) => MathF.Abs(x) > 1.17549435e-38f;

        private static Vector3 Unit(Vector3 v) => NotZero(v.X) || NotZero(v.Y) || NotZero(v.Z) ? Scale(1 / Length(v), v) : v;

        /// <summary>The direction within the plane of the normal, of length 1.</summary>
        private static Vector3 Flat(Vector3 v, Vector3 normal) => Unit(v - Scale(Dot(normal, v), normal));
    }
}
