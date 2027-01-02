using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Clips in a mesh file, and what a file of today says better now.</summary>
public sealed class ClipFileTests
{
    private const string Bones =
        """ "bones": [{ "name": "hip", "place": [0,0,1] }, { "name": "knee", "parent": "hip", "place": [0,0,0.5] }] """;

    private const string Walk = """
        "clips": [{ "name": "walk", "rate": 24, "frames": 2, "bones": {
          "hip": { "turns": [0,0,0,1, 0,0,0.6,0.8], "places": [0,0,1, 0,0.1,1] },
          "knee": { "turns": [0,0,0,1, 0,0.6,0,0.8], "places": [0,0,0.5, 0,0.1,0.5], "scales": [1,1,1, 2,1,1] } } },
          { "name": "stand", "rate": 30, "frames": 7 }]
        """;

    private const string Whole = $"{Triangle}, {Bones}, {Walk}";

    [Fact]
    public void ClipsOfAFile_AreThoseOfTheMesh()
    {
        PolygonMesh mesh = Read(Whole).Mesh;

        mesh.Check();
        Assert.Equal([("walk", 24.0, 2), ("stand", 30.0, 7)], mesh.Clips.Select(clip => (clip.Name, clip.Rate, clip.Frames)));
        PolygonMotion knee = mesh.Clips[0].Motions[1];
        Assert.Equal(1, knee.Bone);
        Assert.Equal(new Quaternion(0, 0.6f, 0, 0.8f), knee.Turns.Span[1]);
        Assert.Equal(new Vector3(0, 0.1f, 0.5f), knee.Places.Span[1]);
        Assert.Equal(new Vector3(2, 1, 1), knee.Scales.Span[1]);
        Assert.True(mesh.Clips[0].Motions[0].Scales.IsEmpty);
        Assert.Empty(mesh.Clips[1].Motions);
    }

    [Fact]
    public void ClipsThereAndBack_KeepEveryBit()
    {
        var dice = new Random(11);
        PolygonMesh mesh = Read($"{Triangle}, {Bones}").Mesh;
        PolygonClip[] clips =
        [
            new("a", 23.976, 40, [Motion(0, 40, false), Motion(1, 40, true)]),
            new("b/c", 1000, 1, [Motion(1, 1, false)]),
        ];

        byte[] written = Write(new PolygonMeshFile(mesh.With(clips: clips), []));
        PolygonMeshFile again = PolygonMeshFile.Read(written);

        foreach ((PolygonClip clip, PolygonClip same) in clips.Zip(again.Mesh.Clips))
        {
            Assert.Equal((clip.Name, clip.Rate, clip.Frames), (same.Name, same.Rate, same.Frames));
            foreach ((PolygonMotion one, PolygonMotion other) in clip.Motions.Zip(same.Motions))
            {
                Assert.Equal(one.Bone, other.Bone);
                Assert.Equal(one.Turns.ToArray(), other.Turns.ToArray());
                Assert.Equal(one.Places.ToArray(), other.Places.ToArray());
                Assert.Equal(one.Scales.ToArray(), other.Scales.ToArray());
            }
        }

        Assert.Equal(written, Write(again));

        PolygonMotion Motion(int bone, int frames, bool grows) =>
            new(bone, Many(frames, () => Quaternion.Normalize(new(Next(), Next(), Next(), Next()))), Many(frames, Place))
            {
                Scales = grows ? Many(frames, Place) : default,
            };
        T[] Many<T>(int count, Func<T> one) => [.. Enumerable.Range(0, count).Select(_ => one())];
        Vector3 Place() => new(Next(), Next(), Next());
        float Next() => (float)((dice.NextDouble() * 2) - 1);
    }

    [Fact]
    public void AFileWithoutClips_IsWrittenAsBefore() =>
        Assert.DoesNotContain("clips", Encoding.UTF8.GetString(Write(Read($"{Triangle}, {Bones}"))), StringComparison.Ordinal);

    [Theory]
    [InlineData("\"knee\": { \"turns\"", "\"kne\": { \"turns\"", "clips[0].bones.kne", "nearest is 'knee'")]
    [InlineData("0,0,1, 0,0.1,1]", "0,0,1]", "clips[0].bones.hip.places", "6 numbers are expected")]
    [InlineData("[1,1,1, 2,1,1]", "[1,1,1]", "clips[0].bones.knee.scales", "6 numbers are expected")]
    [InlineData("0,0,0,1, 0,0,0.6,0.8]", "0,0,0,1, 0,0,0,0]", "clips[0].bones.hip.turns[4]", "length 1")]
    [InlineData("[0,0,1, 0,0.1,1]", "[0,0,1, 0,2e6,1]", "clips[0].bones.hip.places[4]", "")]
    [InlineData("\"name\": \"stand\"", "\"name\": \"walk\"", "clips[1].name", "this name already")]
    [InlineData("\"name\": \"stand\", ", "", "clips[1]", "'name' is missing")]
    [InlineData("\"rate\": 30", "\"rate\": 0", "clips[1].rate", "0.001 to 1000")]
    [InlineData("\"frames\": 7", "\"frames\": 0", "clips[1].frames", "1 to 36000")]
    [InlineData("\"frames\": 7", "\"frames\": 1.5", "clips[1].frames", "whole number")]
    [InlineData("\"frames\": 7", "\"frames\": 7, \"loop\": true", "clips[1].loop", "not known")]
    [InlineData("\"scales\"", "\"sizes\"", "clips[0].bones.knee.sizes", "'scales'")]
    public void AWrongClip_IsRefusedAtItsPlace(string right, string wrong, string place, string says)
    {
        Read(Whole);
        Assert.Contains(right, Whole, StringComparison.Ordinal);

        string said = Assert.Throws<MalformedFileException>(() => Read(Whole.Replace(right, wrong))).Message;

        Assert.StartsWith(place + ":", said, StringComparison.Ordinal);
        Assert.Contains(says, said, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowLongerThanItsFrames_IsRefusedAsEveryLongRow() =>
        Assert.StartsWith(
            "clips[0].bones.hip.turns: ",
            Assert
                .Throws<ModelLimitExceededException>(() =>
                    Read(Whole.Replace("0,0,0,1, 0,0,0.6,0.8]", "0,0,0,1, 0,0,0.6,0.8, 0,0,0,1]", StringComparison.Ordinal))
                )
                .Message
        );

    [Fact]
    public void ClipsWithoutBones_AreRefused() =>
        Assert.StartsWith("clips: ", Assert.Throws<MalformedFileException>(() => Read($"{Triangle}, {Walk}")).Message);

    [Fact]
    public void Limits_HoldBeforeARowIsRead()
    {
        // The rows are none: whoever read one would say so first.
        string file = Whole.Replace("[0,0,0,1, 0,0,0.6,0.8]", "\"?\"", StringComparison.Ordinal);

        string said = Assert
            .Throws<ModelLimitExceededException>(() => Read(file, new PolygonLimits { MaxBoneFrames = 3 }))
            .Message;

        Assert.StartsWith("clips: the clips hold 4", said);
        Assert.StartsWith(
            "clips[1].frames: ",
            Assert.Throws<MalformedFileException>(() => Read(Whole, new PolygonLimits { MaxFrames = 6 })).Message
        );
        Assert.StartsWith(
            "clips: ",
            Assert.Throws<MalformedFileException>(() => Read(Whole, new PolygonLimits { MaxClips = 1 })).Message
        );
    }

    [Fact]
    public void WhatIsWritten_IsHeldToTheLimitsToo()
    {
        PolygonMeshFile file = Read(Whole);

        Assert.Throws<ModelLimitExceededException>(() =>
            file.Write(Stream.Null, new PolygonLimits { MaxBoneFrames = 3 }, CancellationToken.None)
        );
    }

    [Fact]
    public void ReadingTheSteps_HearsAStop()
    {
        // The first step asks for a typed clip, and the stop comes with that: long after the mesh, before the second step.
        const string Use = """{ "do": "animate", "use": "bob", "as": "a", "seconds": 1 }""";
        using var folder = new TemporaryFolder();
        string two = Written("two", $$"""{{Use}}, { "do": "check", "clip": "a" }""");
        string one = Written("one", Use);
        AnimateStep bob = PolygonMeshFile.ReadTyped(
            """{ "seconds": 1, "keys": [{ "at": 0 }, { "at": 1 }] }"""u8.ToArray(),
            "bob"
        );

        Assert.Equal(2, PolygonMeshFile.Read(two, new Dictionary<string, AnimateStep> { ["bob"] = bob }).Steps.Count);
        Assert.Single(Stopped(one).Steps);
        Assert.ThrowsAny<OperationCanceledException>(() => Stopped(two));

        string Written(string name, string steps)
        {
            File.WriteAllText(folder.Path(name + ".json"), $"{{ {Triangle}, {Bones}, \"steps\": [{steps}] }}");
            return folder.Path(name + ".json");
        }

        PolygonMeshFile Stopped(string path)
        {
            using var stop = new CancellationTokenSource();
            return PolygonMeshFile.Read(path, new Typed("bob", bob, stop), null, stop.Token);
        }
    }

    /// <summary>One typed clip that asks for a stop once it is asked for.</summary>
    private sealed class Typed(string name, AnimateStep clip, CancellationTokenSource stop)
        : IReadOnlyDictionary<string, AnimateStep>
    {
        public IEnumerable<string> Keys => [name];

        public IEnumerable<AnimateStep> Values => [clip];

        public int Count => 1;

        public AnimateStep this[string key] =>
            TryGetValue(key, out AnimateStep? found) ? found : throw new KeyNotFoundException();

        public bool ContainsKey(string key) => TryGetValue(key, out _);

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out AnimateStep value)
        {
            stop.Cancel();
            value = key == name ? clip : null;
            return value is not null;
        }

        public IEnumerator<KeyValuePair<string, AnimateStep>> GetEnumerator() =>
            Keys.Zip(Values, KeyValuePair.Create).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ALongName_IsCutInARefusal_AlsoAsTheNearest()
    {
        string name = new('b', 200);
        string bones = $$""" "bones": [{ "name": "{{name}}", "place": [0,0,0] }] """;

        string said = Assert
            .Throws<MalformedFileException>(() =>
                Read($$"""{{Triangle}}, {{bones}}, "steps": [{ "do": "pose", "turn": { "{{name}}c": ["x", 1] } }]""")
            )
            .Message;

        Assert.DoesNotContain(name, said.Replace($"{name}c", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("nearest is 'bbb", said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "do": "backs", "offset": 0.01, "poses": [{}, { "Head": ["z", 40] }] }""", "steps[0].poses[1]: ")]
    [InlineData("""{ "do": "mark", "as": "a", "bones": ["Head"] }""", "steps[0].bones: ")]
    public void ABoneNamedInAMeshWithoutAny_IsRefusedForThat(string step, string place)
    {
        string said = Assert.Throws<MalformedFileException>(() => Read($"{Triangle}, \"steps\": [{step}]")).Message;

        Assert.StartsWith(place, said);
        Assert.Contains("the mesh has no bones", said);
        Read($$"""{{Triangle}}, "steps": [{ "do": "backs", "offset": 0.01, "poses": [{}] }]""");
    }

    [Fact]
    public void APoseWithRestFalse_BendsTheMesh_AndLeavesTheBones()
    {
        const string Weights = """ "weights": { "bones": [0,0,0,0, 0,0,0,0, 0,0,0,0], "values": [1,0,0,0, 1,0,0,0, 1,0,0,0] } """;
        PolygonMeshFile file = Read(
            $$"""{{Triangle}}, {{Bones}}, {{Weights}}, "steps": [{ "do": "pose", "turn": { "hip": ["z", 90] }, "rest": false }]"""
        );

        PolygonMesh bent = file.Steps[0].Run(file.Mesh);

        Assert.Equal(file.Mesh.Skin!.Bones, bent.Skin!.Bones);
        Assert.InRange(Vector3.Distance(Vector3.UnitY, bent.Points.Span[1]), 0, 1e-6f);
        Assert.Contains(
            "\"rest\": false",
            Encoding.UTF8.GetString(Write(file)).Replace("\":f", "\": f"),
            StringComparison.Ordinal
        );
        Assert.False(Assert.IsType<PoseStep>(PolygonMeshFile.Read(Write(file)).Steps[0]).Rest);
    }
}
