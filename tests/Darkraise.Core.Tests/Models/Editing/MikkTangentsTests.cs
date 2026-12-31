using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Editing;

namespace Darkraise.Tests.Models.Editing;

public sealed class MikkTangentsTests
{
    [Fact]
    public void AFlatSquare_PointsAlongU()
    {
        Vector4[] tangents = Square(uv => uv);
        Vector4[] mirrored = Square(uv => new Vector2(1 - uv.X, uv.Y));
        Vector4[] turned = Square(uv => new Vector2(uv.Y, -uv.X));

        Assert.All(tangents, tangent => Assert.Equal(new Vector4(1, 0, 0, 1), tangent));
        Assert.All(mirrored, tangent => Assert.Equal(new Vector4(-1, 0, 0, -1), tangent));
        Assert.All(turned, tangent => Assert.Equal(new Vector4(0, 1, 0, 1), tangent));
    }

    [Fact]
    public void AcrossAMirroredSeam_NothingIsMixed()
    {
        // Two squares side by side, the second with the picture of the first the other way round: U is 1 on their seam.
        Vector3[] places = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(2, 0, 0), new(2, 1, 0)];
        Vector2[] uvs = [new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0, 0), new(0, 1)];
        int[] corners = [0, 1, 2, 0, 2, 3, 1, 4, 5, 1, 5, 2];

        Vector4[] tangents = Of(places, [.. places.Select(_ => Vector3.UnitZ)], uvs, corners);

        Assert.All(tangents[..6], tangent => Assert.Equal(new Vector4(1, 0, 0, 1), tangent));
        Assert.All(tangents[6..], tangent => Assert.Equal(new Vector4(-1, 0, 0, -1), tangent));
    }

    [Fact]
    public void AFan_HasTheTangentsOfTheAuthorsCode()
    {
        // An uneven tent with normals and UVs that fit nothing; the numbers are what the author's own program gives.
        Vector3[] places = [new(0, 0, 1), new(1, 0, 0), new(.2f, 1.1f, 0), new(-1, .1f, .2f), new(0, -1, 0)];
        Vector3[] normals = [new(0, 0, 1), new(.6f, 0, .8f), new(0, .6f, .8f), new(-.6f, 0, .8f), new(0, -.6f, .8f)];
        Vector2[] uvs = [new(.5f, .5f), new(1, .4f), new(.6f, 1), new(.1f, .6f), new(.45f, 0)];
        Vector4 top = new(0.9884431f, 0.1515929f, 0, 1);
        Vector4 east = new(0.7913291f, 0.1468325f, -0.5934968f, 1);
        Vector4 north = new(0.9665177f, 0.2052797f, -0.1539598f, 1);
        Vector4 west = new(0.79705f, 0.08579887f, 0.5977875f, 1);
        Vector4 south = new(0.9937705f, 0.08915684f, 0.06686766f, 1);
        Vector4[] expected = [top, east, north, top, north, west, top, west, south, top, south, east];

        Vector4[] tangents = Of(places, normals, uvs, [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1]);

        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                Vector4.Distance(expected[i], tangents[i]) < 1e-6f,
                $"{i}: {expected[i]} expected, {tangents[i]} is there"
            );
    }

    [Fact]
    public void ATriangleWhoseUvsTellNothing_TakesThoseOfItsNeighbours()
    {
        // The second triangle of a square has all its corners on one line of the picture; the third has two on one place.
        Vector3[] places = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        Vector2[] uvs = [new(0, 0), new(1, 0), new(1, 1), new(.5f, .5f)];
        Vector3[] normals = [.. places.Select(_ => Vector3.UnitZ)];

        Vector4[] tangents = Of(places, normals, uvs, [0, 1, 2, 0, 2, 3, 1, 1, 2]);
        Vector4[] alone = Of(places, normals, uvs, [0, 2, 3]);

        Assert.All(tangents[..5], tangent => Assert.Equal(new Vector4(1, 0, 0, 1), tangent));
        Assert.All(tangents[6..], tangent => Assert.Equal(new Vector4(1, 0, 0, 1), tangent));
        Assert.All(alone, tangent => Assert.Equal(new Vector4(1, 0, 0, -1), tangent));
    }

    [Fact]
    public void ThousandsOfFacesRoundOnePoint_AreDoneAtOnce_AndTwiceTheSame()
    {
        const int Count = 60_000;
        Vector3[] places =
        [
            Vector3.UnitZ,
            .. Enumerable
                .Range(0, Count)
                .Select(i => new Vector3(MathF.Cos(i * MathF.Tau / Count), MathF.Sin(i * MathF.Tau / Count), 0)),
        ];
        Vector2[] uvs = [.. places.Select(place => new Vector2(place.X, place.Y))];
        Vector3[] normals = [.. places.Select(_ => Vector3.UnitZ)];
        int[] corners = [.. Enumerable.Range(0, Count).SelectMany(i => new[] { 0, i + 1, ((i + 1) % Count) + 1 })];

        Vector4[] once = Of(places, normals, uvs, corners);

        Assert.True(Vector4.Distance(new Vector4(1, 0, 0, 1), once[0]) < 1e-3f);
        Assert.Equal(
            MemoryMarshal.AsBytes(once.AsSpan()).ToArray(),
            MemoryMarshal.AsBytes(Of(places, normals, uvs, corners).AsSpan()).ToArray()
        );
    }

    [Fact]
    public void WhatDoesNotFit_IsRefused_AndAStopIsHeard()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MikkTangents.Of(new Vector3[4], new Vector3[4], new Vector2[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MikkTangents.Of(new Vector3[3], new Vector3[3], new Vector2[2]));
        Assert.Empty(MikkTangents.Of([], [], []));
        Assert.Throws<OperationCanceledException>(() =>
            MikkTangents.Of(new Vector3[3], new Vector3[3], new Vector2[3], new CancellationToken(canceled: true))
        );
    }

    private static Vector4[] Square(Func<Vector2, Vector2> uv)
    {
        Vector3[] places = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        return Of(
            places,
            [.. places.Select(_ => Vector3.UnitZ)],
            [.. places.Select(place => uv(new Vector2(place.X, place.Y)))],
            [0, 1, 2, 0, 2, 3]
        );
    }

    private static Vector4[] Of(Vector3[] places, Vector3[] normals, Vector2[] uvs, int[] corners) =>
        MikkTangents.Of(
            [.. corners.Select(corner => places[corner])],
            [.. corners.Select(corner => normals[corner])],
            [.. corners.Select(corner => uvs[corner])]
        );
}
