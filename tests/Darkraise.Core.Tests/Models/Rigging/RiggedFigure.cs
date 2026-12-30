using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Rigging;

/// <summary>A figure built and rigged out of bones and parts a test writes, and bent by hand.</summary>
internal sealed class RiggedFigure(FigureFile file)
{
    public BuiltFigure Figure { get; } = FigureRig.Bind(file, FigureBuilder.Build(file));

    public Model Model => Figure.Model;

    /// <summary>A file with bones.</summary>
    /// <param name="rig">The bones, without the braces round them.</param>
    /// <param name="parts">The parts.</param>
    public static string Text(string rig, params ReadOnlySpan<string> parts) =>
        $$"""{ "dlender": 1, {{Figures.Views}}, "rig": { {{rig}} }, "parts": [ {{string.Join(", ", parts)}} ] }""";

    public static RiggedFigure Of(string rig, params ReadOnlySpan<string> parts) => new(Figures.Read(Text(rig, parts)));

    /// <summary>How much of a point follows each bone, the points in the order of <see cref="Figures.Dots"/>.</summary>
    public Dictionary<string, double>[] Weights(string part) => [.. Figure.Mesh(part).Influences.ToArray().Select(WeightsOf)];

    /// <summary>The weights of the point of a part nearest to a place, typed in dots.</summary>
    public Dictionary<string, double> WeightsAt(string part, double x, double y, double row)
    {
        Vector3[] dots = Figure.Dots(part);
        var place = new Vector3((float)x, (float)y, (float)row);
        return Weights(part)[Enumerable.Range(0, dots.Length).MinBy(i => Vector3.Distance(dots[i], place))];
    }

    /// <summary>A part's points in dots, with bones turned about the axis to the figure's left: what hangs below goes to the front.</summary>
    public Vector3[] Bent(string part, params ReadOnlySpan<(string Bone, double Degrees)> turns)
    {
        MeshPrimitive mesh = Figure.Mesh(part);
        var local = new Matrix4x4[Model.Nodes.Count];
        ModelPose.Sample(Model, null, 0, local);
        foreach ((string bone, double degrees) in turns)
        {
            int node = Assert.Single(Figure.Bones, one => one.Name == bone).Node;
            local[node] = Matrix4x4.CreateRotationX((float)(-degrees * Math.PI / 180)) * local[node];
        }

        var world = new Matrix4x4[local.Length];
        ModelPose.World(Model, local, world);
        ModelSkin skin = Assert.Single(Model.Skins);
        var joints = new Matrix4x4[skin.Joints.Count];
        ModelPose.JointMatrices(skin, world, joints);
        ReadOnlySpan<Vector3> rest = mesh.Positions.Span;
        ReadOnlySpan<JointInfluences> influences = mesh.Influences.Span;
        var dots = new Vector3[rest.Length];
        for (int i = 0; i < dots.Length; i++)
        {
            Vector3 at = Vector3.Transform(rest[i], ModelPose.Blend(influences[i], joints));
            dots[i] = new Vector3(at.X * 100, -at.Z * 100, 200 - (at.Y * 100));
        }

        return dots;
    }

    private Dictionary<string, double> WeightsOf(JointInfluences at)
    {
        var weights = new Dictionary<string, double>();
        foreach (
            (int joint, float weight) in new[]
            {
                ((int)at.Joint0, at.Weights.X),
                (at.Joint1, at.Weights.Y),
                (at.Joint2, at.Weights.Z),
                (at.Joint3, at.Weights.W),
            }
        )
        {
            if (weight != 0)
                weights.Add(Figure.Bones[joint].Name, weight);
        }

        return weights;
    }
}
