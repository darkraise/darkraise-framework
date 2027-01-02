using System.Numerics;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Inspection;
using Darkraise.Models.Polygons;

namespace Darkraise.AotTests.Modules;

/// <summary>Clips of a mesh: typed, put on the ground, checked, written, read, moved and drawn, on the doll of the polygon checks.</summary>
internal static class ClipChecks
{
    // A walk of a second, half of it typed and the rest its mirror.
    private const string Walk = """
        { "do": "animate", "as": "walk", "seconds": 1, "loop": true, "mirror": true, "keys": [
          { "at": 0, "hips": [0, 0, -0.08], "turn": { "spine": [4, 0, 8] }, "aim": { "LeftArm": [0.3, 0.5, -1], "RightArm": [-0.3, -0.5, -1] },
            "feet": { "Left": { "at": [0, -0.4, 0] }, "Right": { "at": [0, 0.4, 0] } } },
          { "at": 0.25, "feet": { "Left": { "at": [0, 0, 0] }, "Right": { "at": [0, 0, 0.15] } } }] }
        """;

    private const string Ground = """{ "do": "ground", "clips": ["walk"], "hold": ["Left", "Right"], "speed": 1.2 }""";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Models/Polygons", "A walk typed as two poses is a loop whose half is the other's mirror", Type));
        checks.Add(new("Models/Polygons", "It is put on the ground, and the check finds the soles there", Check));
        checks.Add(new("Models/Polygons", "FBX and GLB with a clip are read back with every bone in its place", Write));
        checks.Add(new("Models/Polygons", "A clip is moved onto a doll with other names that looks the other way", Move));
        checks.Add(new("Models/Inspection", "The keys, the loop and the feet of a walk are measured", Inspect));
        checks.Add(new("Models/Polygons", "A view with moments of a clip gives a picture for each", Draw));
    }

    private static void Type(CheckContext context)
    {
        PolygonMesh doll = PolygonChecks.Done(Walk).Mesh;
        PolygonClip clip = doll.Clips.Single();
        context.Require(clip.Name == "walk" && MathF.Abs((float)clip.Seconds - 1) < 1e-6f, $"{clip.Name}, {clip.Seconds} s");
        ReadOnlySpan<Vector3> left = Places(doll, "LeftFoot");
        ReadOnlySpan<Vector3> right = Places(doll, "RightFoot");
        int half = (clip.Frames - 1) / 2;
        context.Require(Vector3.Distance(left[0], left[^1]) < 1e-4f, "the loop is open");
        for (int frame = 0; frame <= half; frame++)
        {
            Vector3 mirrored = right[frame + half] with { X = -right[frame + half].X };
            context.Require(Vector3.Distance(left[frame], mirrored) < 1e-3f, $"frame {frame}: {left[frame]} and {mirrored}");
        }
    }

    private static void Check(CheckContext context)
    {
        PolygonWork work = PolygonChecks.Done($$"""{{Walk}}, {{Ground}}, { "do": "check", "clip": "walk", "speed": 1.2 }""");
        ClipCheck check = work.Checks.Single();
        context.Require(check.Loop.IsClosed, "the loop is open");
        context.Require(check.Standing.Feet.Count == 2, $"{check.Standing.Feet.Count} feet");
        context.Require(check.Standing.Feet.All(foot => foot.Share > 0.2), "a foot never stands");
        context.Require(check.Feet.Depth < 0.01, $"a sole is {check.Feet.Depth} deep");
    }

    private static void Inspect(CheckContext context)
    {
        Model model = PolygonChecks.Done($"{Walk}, {Ground}").Mesh.ToModel();
        ModelAnimation walk = model.Animations.Single();
        var keys = KeyFacts.Of(model, walk);
        context.Require(keys is { NotFinite: 0, TimesNotGrowing: 0, BadLength: 0, Flipped: 0 }, $"the keys: {keys}");
        LoopFacts loop = LoopInspection.Of(model, walk);
        context.Require(loop is { IsClosed: true, IsStill: false }, $"the loop: {loop}");
        var held = FootFacts.Of(model, walk, null, 1.2);
        context.Require(held.Feet.Count == 2 && held.MeanSlide < 0.1, $"{held.Feet.Count} feet that slide {held.MeanSlide}");
        // At another speed than the one it was held for the feet slide by the difference.
        var other = FootFacts.Of(model, walk, null, 2.4);
        context.Require(other.MeanSlide > 0.3, $"at twice the speed they slide only {other.MeanSlide}");
    }

    private static void Write(CheckContext context)
    {
        PolygonMesh doll = PolygonChecks.Done(Walk).Mesh;
        using var fbx = new MemoryStream();
        FbxWriter.Write(doll, fbx);
        Hold(Fbx(fbx), "FBX");
        using var alone = new MemoryStream();
        FbxWriter.WriteClip(doll, 0, alone);
        context.Require(Fbx(alone) is { Meshes.Count: 0, Animations.Count: 1 }, "the clip alone brings a mesh");
        using var humanoid = new MemoryStream();
        FbxWriter.WriteHumanoidClip(doll, 0, humanoid);
        context.Require(
            Fbx(humanoid) is { Meshes.Count: 1, Animations.Count: 1 },
            "the clip for a Humanoid has no specks of skin"
        );
        using var glb = new MemoryStream();
        GlbWriter.Write(doll.ToModel(), glb);
        using IByteSource source = ByteSource.FromMemory(glb.ToArray());
        Hold(new GltfReader().Read(source, new ModelReadOptions()), "GLB");

        void Hold(Model model, string what)
        {
            PolygonMesh opened = PolygonModel.Open(model, "doll", options: new PolygonModelOptions { Clips = ["*"] });
            context.Require(opened.Clips.Count == 1, $"{what}: {opened.Clips.Count} clips");
            context.Require(opened.Clips[0].Frames == doll.Clips[0].Frames, $"{what}: {opened.Clips[0].Frames} frames");
            foreach (string bone in (string[])["Hips", "LeftHand", "RightFoot"])
            {
                ReadOnlySpan<Vector3> was = Places(doll, bone);
                ReadOnlySpan<Vector3> now = Places(opened, bone);
                for (int frame = 0; frame < was.Length; frame++)
                {
                    float off = Vector3.Distance(was[frame], now[frame]);
                    context.Require(off < 1e-4f, $"{what}: {bone} is {off} m off in frame {frame}");
                }
            }
        }
    }

    private static void Move(CheckContext context)
    {
        PolygonMesh doll = PolygonChecks.Done(Walk).Mesh;
        var source = new ClipSource("", doll.Skin!, doll.Clips[0]);
        PolygonMesh other = new TurnStep(180).Run(
            PolygonChecks
                .Done(
                    """
                    { "do": "bones", "rename": { "LeftUpLeg": "thigh_l", "LeftLeg": "calf_l", "LeftFoot": "foot_l", "RightUpLeg": "thigh_r",
                      "RightLeg": "calf_r", "RightFoot": "foot_r", "LeftArm": "upperarm_l", "LeftForeArm": "lowerarm_l", "LeftHand": "hand_l",
                      "RightArm": "upperarm_r", "RightForeArm": "lowerarm_r", "RightHand": "hand_r", "Hips": "pelvis" } }
                    """
                )
                .Mesh
        );
        PolygonMesh moved = new ClipStep(source, "walk", ClipWay.Moved).Run(other);
        ReadOnlySpan<Vector3> was = Places(doll, "LeftFoot");
        ReadOnlySpan<Vector3> now = Places(moved, "foot_l");
        for (int frame = 0; frame < was.Length; frame++)
        {
            Vector3 wanted = was[frame] * new Vector3(-1, -1, 1);
            context.Require(Vector3.Distance(wanted, now[frame]) < 2e-3f, $"frame {frame}: {now[frame]} and not {wanted}");
        }

        string wrong = "";
        try
        {
            new ClipStep(source, "walk", ClipWay.Moved) { Bones = [new("LeftUpLeg", "leg")] }.Run(other);
        }
        catch (MalformedFileException error)
        {
            wrong = error.Message;
        }

        context.Require(wrong.Contains("'leg'", StringComparison.Ordinal), $"a bone that is not there says '{wrong}'");
    }

    private static void Draw(CheckContext context)
    {
        PolygonMesh doll = PolygonChecks.Done(Walk).Mesh;
        var view = new PolygonView("walk")
        {
            Clip = "walk",
            Moments = [new(0), new(0.25), new(0.5)],
            Turn = 90,
        };
        PolygonShot[] shots = [.. view.Shots(doll, view.ModelOf(doll))];
        context.Require(shots.Length == 3, $"{shots.Length} pictures");
        context.Require(!shots[0].World.Span.SequenceEqual(shots[1].World.Span), "two moments show the same");
    }

    private static Model Fbx(MemoryStream file)
    {
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        return new FbxReader().Read(source, new ModelReadOptions());
    }

    private static ReadOnlySpan<Vector3> Places(PolygonMesh mesh, string bone)
    {
        int number = mesh.Skin!.Bones.ToList().FindIndex(one => one.Name == bone);
        return mesh.Clips[0].Motions.Single(motion => motion.Bone == number).Places.Span;
    }
}
