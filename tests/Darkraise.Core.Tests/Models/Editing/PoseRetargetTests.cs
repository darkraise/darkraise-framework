using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Editing;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Polygons;

namespace Darkraise.Tests.Models.Editing;

/// <summary>A clip of one model played on another whose bones rest otherwise.</summary>
public sealed class PoseRetargetTests
{
    private const int Frames = 9;

    private static readonly (string From, string To)[] s_limbs =
    [
        ("LeftArm", "LeftForeArm"),
        ("LeftForeArm", "LeftHand"),
        ("RightArm", "RightForeArm"),
        ("RightForeArm", "RightHand"),
        ("LeftUpLeg", "LeftLeg"),
        ("LeftLeg", "LeftFoot"),
        ("RightUpLeg", "RightLeg"),
        ("RightLeg", "RightFoot"),
        ("Neck", "Head"),
    ];

    [Theory]
    [InlineData(0, 0)]
    [InlineData(55, 0)]
    [InlineData(55, 180)]
    [InlineData(0, 90)]
    [InlineData(30, -45)]
    public void ItsLimbsPointAsTheClipsDo_HoweverItsArmsRest_AndWhereverItLooks(double armsDown, double faces)
    {
        var one = new TwoLegs();
        var other = new TwoLegs(Tall: 0.5, ArmsDown: armsDown, Faces: faces);
        Model source = Of(one, Kick);
        Model target = Of(other, null);

        ModelAnimation put = Put(source, target);

        Quaternion facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians((float)faces));
        for (int frame = 0; frame < Frames; frame++)
        {
            Matrix4x4[] there = Posed(source, source.Animations[0], frame);
            Matrix4x4[] here = Posed(target, put, frame);
            foreach ((string from, string to) in s_limbs)
            {
                Vector3 wanted = Vector3.Transform(Line(source, there, from, to), facing);
                Assert.InRange(Vector3.Distance(wanted, Line(target, here, from, to)), 0, 0.002f);
            }

            Vector3 way = Vector3.Transform(Moved(source, there, one), facing) * 0.5f;
            Assert.InRange(Vector3.Distance(way, Moved(target, here, other)), 0, 1e-4f);
        }
    }

    [Fact]
    public void TheSameFigure_PlaysTheClipAsItIs()
    {
        Model source = Of(new TwoLegs(), Kick);

        ModelAnimation put = Put(source, source);

        Assert.Equal((30f, "made"), ((float)put.FramesPerSecond().Rate, put.Name));
        for (int frame = 0; frame < Frames; frame++)
        {
            foreach ((Matrix4x4 was, Matrix4x4 now) in Posed(source, source.Animations[0], frame).Zip(Posed(source, put, frame)))
            {
                foreach (Vector3 beside in (Vector3[])[default, new(0.1f, 0, 0), new(0, 0.1f, 0)])
                    Assert.InRange(Vector3.Distance(Vector3.Transform(beside, was), Vector3.Transform(beside, now)), 0, 5e-4f);
            }
        }
    }

    private static DoubleTurn? Kick(string role, int frame)
    {
        double t = frame / (double)(Frames - 1);
        return role switch
        {
            "Hips" => DoubleTurn.About('z', 25 * t),
            "LeftUpLeg" => DoubleTurn.About('z', 25 * t) * DoubleTurn.About('x', -85 * t),
            "LeftLeg" => DoubleTurn.About('z', 25 * t) * DoubleTurn.About('x', -20 * t),
            "RightArm" => DoubleTurn.About('y', 60 * t),
            "RightForeArm" => DoubleTurn.About('z', 70 * t) * DoubleTurn.About('y', 60 * t),
            _ => null,
        };
    }

    private static Model Of(TwoLegs figure, Func<string, int, DoubleTurn?>? turn)
    {
        PolygonMesh mesh = TwoLegs.Mesh(figure.Skin());
        if (turn is not null)
            mesh = mesh.With(clips: [figure.Clip(Frames, turn, frame => new(0.01 * frame, -0.03 * frame, 0.005 * frame)).Clip]);
        return PolygonToModel.Of(mesh, shared: true, CancellationToken.None);
    }

    private static ModelAnimation Put(Model source, Model target)
    {
        // No spine: its bones go along with the hips here.
        string[] names = [.. s_limbs.SelectMany(limb => new[] { limb.From, limb.To }), "Hips"];
        return PoseRetarget.Retarget(
            source.Animations[0],
            source,
            target,
            names.Distinct().ToDictionary(name => Node(source, name), name => Node(target, name)),
            Node(source, "Hips"),
            Node(target, "Hips")
        );
    }

    private static int Node(Model model, string name) => model.Nodes.ToList().FindIndex(node => node.Name == name);

    private static Matrix4x4[] Posed(Model model, ModelAnimation clip, int frame)
    {
        (var local, var world) = (new Matrix4x4[model.Nodes.Count], new Matrix4x4[model.Nodes.Count]);
        ModelPose.Sample(model, clip, frame / 30f, local);
        ModelPose.World(model, local, world);
        return world;
    }

    private static Vector3 Line(Model model, Matrix4x4[] world, string from, string to) =>
        Vector3.Normalize(world[Node(model, to)].Translation - world[Node(model, from)].Translation);

    private static Vector3 Moved(Model model, Matrix4x4[] world, TwoLegs figure) =>
        world[Node(model, "Hips")].Translation - new Vector3(0, (float)figure.Tall, 0);
}
