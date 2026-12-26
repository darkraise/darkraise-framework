using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Rigging;

/// <summary>Gives a figure the skeleton of its file and hangs every point of its skin on it.</summary>
[Experimental("DRMODEL001")]
public static class FigureRig
{
    /// <summary>Rigs a figure.</summary>
    /// <param name="file">The file the figure was built from; it has a <c>rig</c>.</param>
    /// <param name="figure">The figure, painted or not, without bones as yet.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>
    /// The figure whose model has a node for every bone, all turned like the model itself, one skin, and at most four bones
    /// for each point. It stands as it did.
    /// </returns>
    /// <exception cref="ArgumentException">The file has no rig, or the figure is rigged already.</exception>
    public static BuiltFigure Bind(FigureFile file, BuiltFigure figure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(figure);
        if (file.Rig is not RigSpec rig)
            throw new ArgumentException("the file has no rig", nameof(file));
        if (figure.Bones.Count > 0)
            throw new ArgumentException("the figure is rigged already", nameof(figure));
        Model model = figure.Model;
        int first = model.Nodes.Count;
        Vector3[] steps = [.. rig.Bones.Select(StepOf)];

        // Added up as the pose of the nodes does it, so that at rest no point moves by even a rounding.
        var joints = new Vector3[steps.Length];
        for (int b = 0; b < joints.Length; b++)
            joints[b] = rig.Bones[b].Parent is >= 0 and int parent ? steps[b] + joints[parent] : steps[b];

        var nodes = new List<ModelNode>();
        for (int n = 0; n < first; n++)
        {
            var node = new NodeEdit(model.Nodes[n]);
            if (node.Mesh is not null)
                node.Skin = 0;
            if (n == 0)
                node.Children = [.. node.Children, .. Of(-1)];
            nodes.Add(node.Build());
        }

        for (int b = 0; b < joints.Length; b++)
        {
            int parent = rig.Bones[b].Parent;
            nodes.Add(
                new ModelNode
                {
                    Name = rig.Bones[b].Name,
                    Parent = parent < 0 ? 0 : first + parent,
                    Children = [.. Of(b)],
                    Rest = NodeTransform.Identity with { Translation = steps[b] },
                    LocalTransform = Matrix4x4.CreateTranslation(steps[b]),
                }
            );
        }

        ModelMesh[] meshes = [.. model.Meshes];
        Parallel.ForEach(
            figure.Parts,
            new ParallelOptions { CancellationToken = cancellationToken },
            built =>
            {
                int mesh = model.Nodes[built.Node].Mesh!.Value;
                PartSpec part = file.Parts.First(part => part.Names.Contains(built.Name));
                meshes[mesh] = new ModelMesh
                {
                    Name = meshes[mesh].Name,
                    Primitives =
                    [
                        new PrimitiveEdit(meshes[mesh].Primitives[0])
                        {
                            Influences = Hang(
                                file,
                                part.Bones ?? PartBones.Of(rig, 0),
                                meshes[mesh].Primitives[0].Positions,
                                figure.Places[mesh],
                                built.Name != part.Names[0],
                                cancellationToken
                            ),
                        }.Build(),
                    ],
                };
            }
        );

        return figure with
        {
            Model = new ModelEdit(model)
            {
                Nodes = nodes,
                Meshes = meshes,
                Skins =
                [
                    new ModelSkin
                    {
                        Name = "skeleton",
                        Joints = [.. Enumerable.Range(first, joints.Length)],
                        InverseBindMatrices = [.. joints.Select(joint => Matrix4x4.CreateTranslation(-joint))],
                    },
                ],
            }.Build(),
            Bones = [.. rig.Bones.Select((bone, b) => new BuiltBone(bone.Name, first + b))],
        };

        Vector3 StepOf(BoneSpec bone) =>
            bone.Parent < 0 ? file.PointOf(bone.From) : file.PointOf(bone.From) - file.PointOf(rig.Bones[bone.Parent].From);

        IEnumerable<int> Of(int parent) =>
            Enumerable.Range(0, joints.Length).Where(b => rig.Bones[b].Parent == parent).Select(b => first + b);
    }

    private static JointInfluences[] Hang(
        FigureFile file,
        PartBones bones,
        ReadOnlyMemory<Vector3> positions,
        ReadOnlyMemory<Vector2> places,
        bool isMirrored,
        CancellationToken cancellationToken
    )
    {
        var influences = new JointInfluences[positions.Length];
        for (int i = 0; i < influences.Length; i++)
        {
            if (i % 1024 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            FigurePlace at = FigurePlace.Of(positions.Span[i], file.MetresPerDot, file.GroundRow);
            Vector2 place = places.Span[i];
            influences[i] = bones.At(new Spot(isMirrored ? -at.X : at.X, at.Y, at.Row), place.Y, place.X, isMirrored);
        }

        return influences;
    }
}
