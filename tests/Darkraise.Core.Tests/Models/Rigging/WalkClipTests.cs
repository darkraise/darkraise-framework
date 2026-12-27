using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Gltf;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Rigging;

/// <summary>The walk of a figure, looked at as its skin moves.</summary>
public sealed class WalkClipTests
{
    private const string Ball = """
        { "name": "ball", "shape": "tube", "path": [[0, 0, 100, 5], [0, 0, 190, 5]], "bones": "hips" }
        """;

    private static readonly Lazy<Walking> Doll = new(() => new Walking(WalkingDoll.Text));

    [Fact]
    public void TheLeftFootHalfACycleLater_IsTheRightOneMirrored()
    {
        Walking doll = Doll.Value;
        foreach (string part in new[] { "shoe", "leg", "arm" })
        foreach (double at in new[] { 0, 0.125, 0.3, 0.4 })
        {
            // The points of the two sides are not in the same order: a pair is told by its places at rest.
            Vector3[] rest = doll.Figure.Dots($"{part}.L");
            int[] pairs =
            [
                .. doll
                    .Figure.Dots($"{part}.R")
                    .Select(point => Enumerable.Range(0, rest.Length).MinBy(i => Vector3.Distance(rest[i], Mirrored(point)))),
            ];
            Vector3[] right = doll.At($"{part}.R", at);
            Vector3[] left = doll.At($"{part}.L", at + 0.5);
            for (int i = 0; i < right.Length; i++)
                AssertNear(Mirrored(right[i]), left[pairs[i]], 0.05f);
        }

        static Vector3 Mirrored(Vector3 point) => point with { X = -point.X };
    }

    [Fact]
    public void TheLastFrame_IsTheFirst_AndTheClipLastsOneCycle()
    {
        Walking doll = Doll.Value;

        Assert.Equal("walk", doll.Clip.Name);
        Assert.Equal(32 / 30f, doll.Clip.Duration, 5);
        foreach (string part in new[] { "head", "body", "skirt", "arm.L", "leg.R", "shoe.L" })
            Assert.Equal(doll.At(part, 0), doll.At(part, 1));
        // Every way from key to key is the short one.
        foreach (AnimationChannel turn in doll.Clip.Channels.Where(channel => channel.Path == AnimationPath.Rotation))
        {
            float[] values = turn.Values.ToArray();
            for (int i = 4; i < values.Length; i += 4)
                Assert.True(
                    new Quaternion(values[i], values[i + 1], values[i + 2], values[i + 3]) is { } key
                        && Quaternion.Dot(key, new Quaternion(values[i - 4], values[i - 3], values[i - 2], values[i - 1])) > 0.9
                );
        }
    }

    [Fact]
    public void TheDoll_WalksWithoutAFault()
    {
        MotionFaults faults = MotionFaults.Find(Doll.Value.Figure.Model, Doll.Value.Clip, 0.01);

        Assert.InRange(faults.GroundGap * 1000, 0, 2);
        Assert.Equal(0, faults.TornEdges);
        Assert.True(faults.PokingShare * 100 <= 0.1, $"{faults.PokingShare}: {string.Join("; ", faults.Poking)}");
    }

    [Fact]
    public void WhenTheLeftHeelComesDown_TheLeftLegAndTheRightArmAreInFront()
    {
        Walking doll = Doll.Value;

        // y in dots, below 0 in front.
        (double leftFoot, double rightFoot) = (Middle("shoe.L", 0).Y, Middle("shoe.R", 0).Y);
        (double leftHand, double rightHand) = (Lowest("arm.L").Y, Lowest("arm.R").Y);

        Assert.InRange(rightFoot - leftFoot, 30, 80);
        Assert.InRange(leftHand - rightHand, 10, 50);
        // A little later the right knee is bent and its foot is off the ground, while the left one stands.
        Assert.InRange(Middle("shoe.L", 0.2).Z - Middle("shoe.R", 0.2).Z, 6, 30);
        Assert.InRange(Lowest("shoe.L", 0.2).Z, 199.7, 200.3);

        Vector3 Middle(string part, double at) => doll.At(part, at).Aggregate(Vector3.Add) / doll.At(part, at).Length;

        Vector3 Lowest(string part, double at = 0) => doll.At(part, at).MaxBy(point => point.Z);
    }

    [Fact]
    public void WhatHangs_KeepsHanging_AndWhatDoesNot_GoesAlong()
    {
        const string Tassels = """
            , "loose.L": { "from": [33, -1, 118], "to": [33, -1, 150], "parent": "lower.L", "hang": 1 },
              "fixed.L": { "from": [33, -1, 118], "to": [33, -1, 150], "parent": "lower.L" }
            """;
        const string Parts = """
            { "name": "loose", "shape": "tube", "steps": 8, "path": [[33, -1, 118, 1], [33, -1, 150, 1]], "bones": "loose.L" },
            { "name": "fixed", "shape": "tube", "steps": 8, "path": [[33, -1, 118, 1], [33, -1, 150, 1]], "bones": "fixed.L" }
            """;
        var figure = new Walking(
            WalkingDoll.With(WalkingDoll.Bones + Tassels, """ "walk": { "arms": 30, "elbow": 40 } """, Parts)
        );

        double loose = 0;
        double along = 0;
        for (int f = 0; f < 32; f++)
        {
            loose = Math.Max(loose, LeanOf("loose", f / 32.0));
            along = Math.Max(along, LeanOf("fixed", f / 32.0));
        }

        // The arm goes 30 degrees to the front with its elbow bent by 40 and more; what hangs is only a little late.
        Assert.InRange(along, 70, 110);
        Assert.InRange(loose, 2, 25);

        double LeanOf(string part, double at)
        {
            Vector3[] points = figure.At(part, at);
            Vector3 way = Vector3.Normalize(points[^1] - points[0]);
            return Math.Acos(Math.Clamp(way.Z, -1, 1)) * 180 / Math.PI;
        }
    }

    [Fact]
    public void ASkirt_GoesOutBeforeTheThigh()
    {
        Walking doll = Doll.Value;
        Vector3[] rest = doll.Figure.Dots("skirt");
        // The hem in front of the own left leg, which is in front at 0 and behind at a half.
        int hem = Enumerable.Range(0, rest.Length).MinBy(i => Vector3.Distance(rest[i], new Vector3(10, -23, 140)));

        double inFront = ToTheFront(0);
        double behind = ToTheFront(0.5);

        Assert.InRange(inFront, 5, 20);
        // Cloth takes its neighbours along, so with the other leg in front it goes out too, but less.
        Assert.InRange(behind, 0, inFront * 0.7);

        double ToTheFront(double at) => rest[hem].Y - doll.At("skirt", at)[hem].Y;
    }

    [Fact]
    public void TheNumbersOfAWalk_SetHowFarItGoes_AndCountWithTheRig()
    {
        var small = new Walking(WalkingDoll.With(WalkingDoll.Bones, """ "walk": { "step": 0.3, "arms": 0, "down": 0 } """));

        Assert.InRange(Stride(small), 10, Stride(Doll.Value) * 0.6);
        Assert.Equal(Doll.Value.Figure.RigNumbers + 3, small.Figure.RigNumbers);
        Assert.Equal(Doll.Value.Figure.Numbers, small.Figure.Numbers);

        static double Stride(Walking doll) =>
            doll.At("shoe.R", 0).Min(point => point.Y) - doll.At("shoe.L", 0).Min(point => point.Y);
    }

    [Fact]
    public void AFigureWithTheNeededBonesAlone_Walks()
    {
        const string Few = """
            "hips": { "from": [0, 0, 108], "to": [0, 0, 98] },
            "chest": { "from": [0, 0, 84], "to": [0, 0, 62], "parent": "hips" },
            "head": { "from": [0, 0, 54], "to": [0, 0, 20], "parent": "chest" },
            "upper.L": { "from": [18, 0, 68], "to": [27, 0, 94], "parent": "chest" },
            "lower.L": { "from": [27, 0, 94], "to": [33, -1, 118], "parent": "upper.L" },
            "thigh.L": { "from": [8, 0, 108], "to": [8, 0, 150], "parent": "hips" },
            "shin.L": { "from": [8, 0, 150], "to": [8, 2, 188], "parent": "thigh.L" },
            "foot.L": { "from": [8, 2, 188], "to": [8, -12, 196], "parent": "shin.L" },
            "badge": { "from": [0, 0, 60], "to": [0, 0, 70], "parent": "chest" }
            """;

        var figure = new Walking(WalkingDoll.With(Few, WalkingDoll.Walk, Ball));

        int badge = Assert.Single(figure.Figure.Bones, bone => bone.Name == "badge").Node;
        // The hips turn and go up and down, the badge only goes along with the chest.
        Assert.Equal(1 + (figure.Figure.Bones.Count - 1), figure.Clip.Channels.Count);
        Assert.DoesNotContain(figure.Clip.Channels, channel => channel.Node == badge);
        Assert.InRange(MotionFaults.Find(figure.Figure.Model, figure.Clip, 0.01).GroundGap * 1000, 0, 2);
    }

    [Fact]
    public void TheGlbReadBack_WalksTheSame()
    {
        Walking doll = Doll.Value;

        using IByteSource source = ByteSource.FromMemory(doll.Figure.Glb());
        Model read = new GltfReader().Read(source, new ModelReadOptions(), CancellationToken.None);

        ModelAnimation clip = Assert.Single(read.Animations);
        Assert.Equal("walk", clip.Name);
        SkinPose made = new MovingSkin(doll.Figure.Model, CancellationToken.None).At(doll.Clip, 0.4f);
        SkinPose same = new MovingSkin(read, CancellationToken.None).At(clip, 0.4f);
        Assert.Equal(made.Positions.Length, same.Positions.Length);
        for (int i = 0; i < made.Positions.Length; i++)
            AssertNear(made.Positions[i], same.Positions[i], 1e-5f);
    }

    [Fact]
    public void AFigureWithoutAWalkOrWithoutBones_IsRefused_AndAStopIsHeard()
    {
        FigureFile still = Figures.Read(WalkingDoll.With(WalkingDoll.Bones, "", Ball));
        FigureFile walking = Figures.Read(WalkingDoll.With(WalkingDoll.Bones, WalkingDoll.Walk, Ball));
        BuiltFigure bones = FigureRig.Bind(walking, FigureBuilder.Build(walking));

        Assert.False(still.IsWalking);
        Assert.True(walking.IsWalking);
        Assert.Throws<ArgumentException>(() => WalkClip.Make(still, bones));
        Assert.Throws<ArgumentException>(() => WalkClip.Make(walking, FigureBuilder.Build(walking)));
        Assert.ThrowsAny<OperationCanceledException>(() => WalkClip.Make(walking, bones, new CancellationToken(canceled: true)));
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float within) =>
        Assert.True(Vector3.Distance(expected, actual) <= within, $"expected {expected}, is {actual}");

    /// <summary>A figure that walks, its skin at any moment.</summary>
    private sealed class Walking
    {
        private readonly MovingSkin _skin;

        public Walking(string text)
        {
            FigureFile file = Figures.Read(text);
            Figure = WalkClip.Make(file, FigureRig.Bind(file, FigureBuilder.Build(file)));
            Clip = Assert.Single(Figure.Model.Animations);
            _skin = new MovingSkin(Figure.Model, CancellationToken.None);
        }

        public BuiltFigure Figure { get; }

        public ModelAnimation Clip { get; }

        /// <summary>The points of a part as they are typed, in dots.</summary>
        /// <param name="part">The part.</param>
        /// <param name="at">The place in the cycle, from 0 to 1.</param>
        public Vector3[] At(string part, double at)
        {
            Vector3[] points = _skin.At(Clip, (float)(at * WalkClip.Frames / WalkClip.FramesPerSecond)).Positions;
            int number = _skin.Names.ToList().IndexOf(part);
            return
            [
                .. Enumerable
                    .Range(0, points.Length)
                    .Where(i => _skin.PartOf[i] == number)
                    .Select(i => new Vector3(points[i].X * 100, -points[i].Z * 100, 200 - (points[i].Y * 100))),
            ];
        }
    }
}
