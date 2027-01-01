using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Polygons;

namespace Darkraise.Models.Fbx;

/// <summary>
/// The clips of a <see cref="PolygonMesh"/> as FBX files have them: for each a stack with one layer, for each bone and the node
/// above them a curve for every axis of place, turn and scale, and a key in every frame.
/// </summary>
[Experimental("DRMODEL001")]
internal static class FbxTakes
{
    /// <summary>One clip of a mesh, and the numbers of its records from <see cref="FirstId"/> on.</summary>
    /// <param name="Clip">The clip.</param>
    /// <param name="FirstId">The id of its stack; the layer's is the next, and those of the curves follow.</param>
    private readonly record struct Take(PolygonClip Clip, long FirstId)
    {
        public long Layer => FirstId + 1;

        /// <summary>The number of ticks from the first frame to the last.</summary>
        public long Stop => Ticks(Clip, Clip.Frames - 1);

        /// <summary>The id of the first of the four records for a kind of motion of a node: itself and its three curves.</summary>
        public long Motion(int node, int kind) => FirstId + 2 + (4 * ((3L * node) + kind));
    }

    // Far above those of the bones, of which there are 65,536 at most.
    private const long FirstClipId = 10_000_000;

    // Straight lines between keys, and tangents that whoever reads them may find himself: what other programs write.
    private const int Straight = 24836;
    private const int KeyVersion = 4008;
    private static readonly string[] s_axes = ["d|X", "d|Y", "d|Z"];
    private static readonly (string Name, string Property)[] s_kinds =
    [
        ("T", "Lcl Translation"),
        ("R", "Lcl Rotation"),
        ("S", "Lcl Scaling"),
    ];

    // By FBX's own numbers; any other rate is told beside 14.
    private static readonly (int Mode, double Rate)[] s_rates =
    [
        (6, 30),
        (11, 24),
        (10, 25),
        (4, 50),
        (3, 60),
        (1, 120),
        (2, 100),
        (5, 48),
        (12, 1000),
        (15, 96),
        (16, 72),
    ];

    private const int OwnRate = 14;

    /// <summary>Refuses clips whose keys would fill the memory, before any is made.</summary>
    public static void Hold(IReadOnlyList<PolygonClip> clips, PolygonSkin skin)
    {
        long keys = clips.Sum(clip => (long)clip.Frames * skin.Bones.Count);
        if (keys > PolygonLimits.Default.MaxBoneFrames)
            throw new ModelLimitExceededException(
                $"an FBX file holds a key for each bone in each frame, moved or not: these are {keys}, allowed are {PolygonLimits.Default.MaxBoneFrames}"
            );
    }

    /// <summary>
    /// The settings that say how many frames a second the clips have and how long the longest is. Clips of different rates leave the
    /// rate out: a file has only one, and their keys tell it.
    /// </summary>
    public static IEnumerable<FbxNode> Settings(IReadOnlyList<PolygonClip> clips)
    {
        if (clips.Count == 0)
            yield break;
        double rate = clips[0].Rate;
        if (clips.All(clip => clip.Rate == rate))
        {
            int mode = s_rates.FirstOrDefault(one => one.Rate == rate).Mode;
            yield return FbxWriter.Property("TimeMode", "enum", "", "", mode == 0 ? OwnRate : mode);
            yield return FbxWriter.Number("CustomFrameRate", rate);
        }

        yield return Time("TimeSpanStart", 0);
        yield return Time("TimeSpanStop", clips.Max(clip => Ticks(clip, clip.Frames - 1)));
    }

    /// <summary>How many records of each kind there are.</summary>
    public static IEnumerable<(string Kind, int Count)> Counts(IReadOnlyList<PolygonClip> clips, int bones) =>
        clips.Count == 0
            ? []
            :
            [
                ("AnimationStack", clips.Count),
                ("AnimationLayer", clips.Count),
                ("AnimationCurveNode", clips.Count * 3 * (bones + 1)),
                ("AnimationCurve", clips.Count * 9 * (bones + 1)),
            ];

    /// <summary>The records of the clips.</summary>
    public static IEnumerable<FbxNode> Objects(
        IReadOnlyList<PolygonClip> clips,
        PolygonSkin skin,
        CancellationToken cancellationToken
    )
    {
        foreach (Take take in Takes(clips, skin))
        {
            PolygonClip clip = take.Clip;
            yield return new FbxNode(
                "AnimationStack",
                [take.FirstId, FbxWriter.Named(clip.Name, "AnimStack"), ""],
                [
                    FbxWriter.Properties(
                        Time("LocalStart", 0),
                        Time("LocalStop", take.Stop),
                        Time("ReferenceStart", 0),
                        Time("ReferenceStop", take.Stop)
                    ),
                ]
            );
            yield return new FbxNode("AnimationLayer", [take.Layer, FbxWriter.Named(clip.Name, "AnimLayer"), ""], []);
            long[] times = new long[clip.Frames];
            for (int frame = 0; frame < times.Length; frame++)
                times[frame] = Ticks(clip, frame);
            float[][] values = Values(skin, clip, cancellationToken);
            for (int node = 0; node <= skin.Bones.Count; node++)
            {
                for (int kind = 0; kind < s_kinds.Length; kind++)
                {
                    int first = 3 * ((3 * node) + kind);
                    long id = take.Motion(node, kind);
                    yield return new FbxNode(
                        "AnimationCurveNode",
                        [id, FbxWriter.Named(s_kinds[kind].Name, "AnimCurveNode"), ""],
                        [
                            FbxWriter.Properties([
                                .. s_axes.Select(
                                    (axis, i) => FbxWriter.Property(axis, "Number", "", "A", (double)values[first + i][0])
                                ),
                            ]),
                        ]
                    );
                    for (int axis = 0; axis < 3; axis++)
                        yield return Curve(id + 1 + axis, times, values[first + axis]);
                }
            }
        }
    }

    /// <summary>What belongs to what among them.</summary>
    public static IEnumerable<FbxNode> Connections(IReadOnlyList<PolygonClip> clips, PolygonSkin skin)
    {
        foreach (Take take in Takes(clips, skin))
        {
            yield return FbxWriter.Record("C", "OO", take.Layer, take.FirstId);
            for (int node = 0; node <= skin.Bones.Count; node++)
            {
                for (int kind = 0; kind < s_kinds.Length; kind++)
                {
                    long id = take.Motion(node, kind);
                    yield return FbxWriter.Record("C", "OO", id, take.Layer);
                    yield return FbxWriter.Record(
                        "C",
                        "OP",
                        id,
                        node == 0 ? FbxWriter.ArmatureId : FbxWriter.BoneId(node - 1),
                        s_kinds[kind].Property
                    );
                    for (int axis = 0; axis < 3; axis++)
                        yield return FbxWriter.Record("C", "OP", id + 1 + axis, id, s_axes[axis]);
                }
            }
        }
    }

    /// <summary>The list of clips at the end of the file, which older readers go by.</summary>
    public static IEnumerable<FbxNode> List(IReadOnlyList<PolygonClip> clips) =>
        clips.Select(clip =>
        {
            long stop = Ticks(clip, clip.Frames - 1);
            return new FbxNode(
                "Take",
                [clip.Name],
                [
                    FbxWriter.Record("FileName", $"{clip.Name}.tak"),
                    FbxWriter.Record("LocalTime", 0L, stop),
                    FbxWriter.Record("ReferenceTime", 0L, stop),
                ]
            );
        });

    private static IEnumerable<Take> Takes(IReadOnlyList<PolygonClip> clips, PolygonSkin skin) =>
        clips.Select((clip, i) => new Take(clip, FirstClipId + (i * (2 + (12L * (skin.Bones.Count + 1))))));

    /// <summary>
    /// The numbers of every curve, nine for the node above the bones and nine for each bone: place, turn in degrees and scale, as the
    /// one it hangs on sees them.
    /// </summary>
    private static float[][] Values(PolygonSkin skin, PolygonClip clip, CancellationToken cancellationToken)
    {
        var values = new float[9 * (skin.Bones.Count + 1)][];
        for (int i = 0; i < values.Length; i++)
            values[i] = new float[clip.Frames];
        // The node above keeps its own place; a clip that is played on another file's figure turns that upright, too.
        values[3].AsSpan().Fill(-90);
        for (int axis = 6; axis < 9; axis++)
            values[axis].AsSpan().Fill(1);
        var frames = new ClipFrames(skin, clip);
        double[]?[] before = new double[]?[skin.Bones.Count];
        for (int frame = 0; frame < clip.Frames; frame++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            frames.Take(frame);
            for (int bone = 0; bone < skin.Bones.Count; bone++)
            {
                (Double3 place, DoubleTurn turn, Double3 size) = frames.OnParent(bone);
                double[] degrees = before[bone] = turn.Degrees(before[bone]);
                Span<float[]> own = values.AsSpan(9 * (bone + 1), 9);
                (own[0][frame], own[1][frame], own[2][frame]) = ((float)place.X, (float)place.Y, (float)place.Z);
                (own[3][frame], own[4][frame], own[5][frame]) = ((float)degrees[0], (float)degrees[1], (float)degrees[2]);
                (own[6][frame], own[7][frame], own[8][frame]) = ((float)size.X, (float)size.Y, (float)size.Z);
            }
        }

        return values;
    }

    private static FbxNode Curve(long id, long[] times, float[] values) =>
        new(
            "AnimationCurve",
            [id, FbxWriter.Named("", "AnimCurve"), ""],
            [
                FbxWriter.Record("Default", (double)values[0]),
                FbxWriter.Record("KeyVer", KeyVersion),
                FbxWriter.Record("KeyTime", times),
                FbxWriter.Record("KeyValueFloat", values),
                // One set of these for all keys.
                FbxWriter.Record("KeyAttrFlags", new[] { Straight }),
                FbxWriter.Record("KeyAttrDataFloat", new float[4]),
                FbxWriter.Record("KeyAttrRefCount", new[] { times.Length }),
            ]
        );

    private static long Ticks(PolygonClip clip, int frame) => (long)Math.Round(frame * (FbxCurve.TicksPerSecond / clip.Rate));

    private static FbxNode Time(string name, long ticks) => FbxWriter.Property(name, "KTime", "Time", "", ticks);
}
