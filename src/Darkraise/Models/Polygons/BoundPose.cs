using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Where the bones of a model were when its skins were bound to them. Many a file shows its figure in the middle of a movement, for
/// that is how it stood when it was saved; its skins still know how it stood at rest.
/// </summary>
[Experimental("DRMODEL001")]
internal static class BoundPose
{
    // A bone that stands so near to where it was bound stands there: metres, and the numbers of its turn.
    private const float Same = 1e-4f;

    /// <summary>
    /// Every node's transform in the model's space with the joints where they were bound. A node that no skin knows stays as it hangs on
    /// the one above it. When nothing stands elsewhere it is <see cref="EditTools.RestWorld"/>, bit for bit.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="apart">
    /// The nodes that stand otherwise on the one above them than they were bound, which a clip that does not move them has there too; null
    /// when none does.
    /// </param>
    public static Matrix4x4[] World(Model model, out bool[]? apart)
    {
        Matrix4x4[] shown = EditTools.RestWorld(model);
        var bound = new Matrix4x4?[shown.Length];
        var seen = new HashSet<int>();
        bool moved = false;
        for (int node = 0; node < shown.Length; node++)
        {
            int number = model.Nodes[node].Mesh is null ? -1 : EditTools.ValidSkin(model, model.Nodes[node]);
            if (number < 0 || !seen.Add(number))
                continue;
            List<(int Joint, Matrix4x4 Stood)> joints = Joints(model, number);
            // Bones that all lie on one place are those of a file that does not say how they were bound.
            if (joints.Count > 1 && joints.TrueForAll(one => one.Stood == joints[0].Stood))
                continue;
            // Some programs bind to the mesh as its node places it, others to the scene.
            Matrix4x4 from = Far(shown[node]) <= Far(Matrix4x4.Identity) ? shown[node] : Matrix4x4.Identity;
            foreach ((int joint, Matrix4x4 stood) in joints)
            {
                bound[joint] ??= stood * from;
                moved |= !IsSame(bound[joint]!.Value, shown[joint]);
            }

            double Far(Matrix4x4 at) =>
                joints.Sum(one => (double)((one.Stood * at).Translation - shown[one.Joint].Translation).Length());
        }

        apart = moved ? new bool[shown.Length] : null;
        return moved ? Placed(model, shown, bound, apart!) : shown;
    }

    /// <summary>The joints of a skin that are bones, each with its transform in the space of the mesh as it was bound.</summary>
    private static List<(int Joint, Matrix4x4 Stood)> Joints(Model model, int number)
    {
        ModelSkin skin = model.Skins[number];
        var joints = new List<(int, Matrix4x4)>(skin.Joints.Count);
        for (int i = 0; i < skin.Joints.Count; i++)
        {
            if (
                !ModelBones.IsItsMesh(model, skin.Joints[i], number)
                && Matrix4x4.Invert(skin.InverseBindMatrices[i], out Matrix4x4 stood)
                && float.IsFinite(stood.Translation.LengthSquared())
            )
                joints.Add((skin.Joints[i], stood));
        }

        return joints;
    }

    private static Matrix4x4[] Placed(Model model, Matrix4x4[] shown, Matrix4x4?[] bound, bool[] apart)
    {
        var placed = new Matrix4x4[shown.Length];
        var isDone = new bool[shown.Length];
        var chain = new Stack<int>();
        for (int i = 0; i < placed.Length; i++)
        {
            for (int at = i; (uint)at < (uint)placed.Length && !isDone[at]; at = model.Nodes[at].Parent)
            {
                isDone[at] = true;
                chain.Push(at);
            }

            while (chain.TryPop(out int node))
            {
                int parent = model.Nodes[node].Parent;
                Matrix4x4 hangs =
                    (uint)parent < (uint)placed.Length && Matrix4x4.Invert(shown[parent], out Matrix4x4 back)
                        ? shown[node] * back * placed[parent]
                        : shown[node];
                placed[node] = bound[node] ?? hangs;
                apart[node] = !IsSame(placed[node], hangs);
            }
        }

        return placed;
    }

    private static bool IsSame(Matrix4x4 one, Matrix4x4 other)
    {
        // Sizes differ by what a file calls a metre, so axes are held by their directions.
        return (one.Translation - other.Translation).Length() <= Same
            && MathF.Min(
                (ModelBones.TurnOf(one) - ModelBones.TurnOf(other)).Length(),
                (ModelBones.TurnOf(one) + ModelBones.TurnOf(other)).Length()
            ) <= Same;
    }
}
