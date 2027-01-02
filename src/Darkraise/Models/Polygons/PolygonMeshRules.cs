using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>What <see cref="PolygonMeshFile"/> refuses to read, asked of a mesh before it is written.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonMeshRules
{
    /// <summary>Refuses a mesh, which fits in itself, when its file could not be read again.</summary>
    /// <exception cref="ModelLimitExceededException">It could not; the message begins with the key.</exception>
    public static void Hold(PolygonMesh mesh, PolygonLimits limits, CancellationToken cancellationToken)
    {
        Names("name", [mesh.Name]);
        Count("points", mesh.Points.Length, 1, limits.MaxPoints);
        Count("sizes", mesh.Sizes.Length, 1, limits.MaxPoints);
        Count("corners", mesh.Corners.Length, 1, limits.MaxPoints);
        Count("materials", mesh.Materials.Count, 1, limits.MaxMaterials);
        Count("uvs", mesh.Uvs.Count, 0, limits.MaxUvLayers);
        Count("colours", mesh.Colours.Count, 0, limits.MaxColourLayers);
        Count("marks", mesh.Marks.Count, 0, limits.MaxMarks);
        Count("nodes", mesh.Nodes.Count, 0, limits.MaxNodes);
        Names("materials", mesh.Materials.Select(material => material.Name));
        Names("uvs", mesh.Uvs.Select(layer => layer.Name));
        Names("colours", mesh.Colours.Select(layer => layer.Name));
        Names("marks", mesh.Marks.Select(mark => mark.Name));
        Names("nodes", mesh.Nodes.Select(node => node.Name));
        Near("points", mesh.Points.Span);
        foreach (PolygonLayer<Vector2> layer in mesh.Uvs)
            Near("uvs", layer.Values.Span);
        foreach (PolygonLayer<Vector4> layer in mesh.Colours)
            Near("colours", layer.Values.Span);
        Near("normals", mesh.Normals.Span);
        foreach (PolygonMaterial material in mesh.Materials)
            Need(
                Vector3.Clamp(material.Colour, Vector3.Zero, Vector3.One) == material.Colour,
                "materials",
                $"a colour is not from 0 to 1"
            );
        foreach (PolygonNode node in mesh.Nodes)
        {
            Near("nodes", [node.Place]);
            Need(node.Turn.LengthSquared() is >= 0.98f and <= 1.02f, "nodes", $"the turn of '{node.Name}' is none");
            Need(node.Scale is >= 1e-6f and <= PolygonMeshFile.Largest, "nodes", $"the scale of '{node.Name}' is {node.Scale}");
        }

        if (mesh.Skin is PolygonSkin skin)
        {
            Count("bones", skin.Bones.Count, 1, limits.MaxBones);
            Names("bones", skin.Bones.Select(bone => bone.Name));
            Names("armature", [skin.Armature]);
        }

        Count("clips", mesh.Clips.Count, 0, limits.MaxClips);
        Names("clips", mesh.Clips.Select(clip => clip.Name));
        foreach (PolygonClip clip in mesh.Clips)
            Need(
                clip.Frames <= limits.MaxFrames,
                "clips",
                $"'{clip.Name}' has {clip.Frames} frames, allowed are {limits.MaxFrames}"
            );
        limits.CheckBoneFrames(mesh.Clips.Sum(clip => clip.BoneFrames), "clips");

        int[] lastFace = new int[mesh.Points.Length];
        int corner = 0;
        for (int face = 0; face < mesh.Sizes.Length; face++)
        {
            for (int end = corner + mesh.Sizes.Span[face]; corner < end; corner++)
            {
                ref int last = ref lastFace[mesh.Corners.Span[corner]];
                if (last == face + 1)
                    throw Refusal("corners", $"face {face} has the point {mesh.Corners.Span[corner]} twice");
                last = face + 1;
            }
        }

        void Near<T>(string key, ReadOnlySpan<T> values)
            where T : unmanaged
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (float value in MemoryMarshal.Cast<T, float>(values))
            {
                if (!(MathF.Abs(value) <= PolygonMeshFile.Largest))
                    throw Refusal(key, $"{value} is no number, or farther from 0 than {PolygonMeshFile.Largest}");
            }
        }
    }

    private static void Count(string key, int count, int least, int most) =>
        Need(count >= least && count <= most, key, $"there are {count}, allowed are {least} to {most}");

    private static void Names(string key, IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            Need(
                name.Length is > 0 and <= PolygonMeshFile.LongestName && !name.Any(char.IsControl) && name.IsWhole(),
                key,
                $"a name has 1 to {PolygonMeshFile.LongestName} letters"
            );
            Need(seen.Add(name), key, $"two have the name '{name}'");
        }
    }

    /// <summary>Whether no half of a letter that takes two stands alone, which a file cannot hold.</summary>
    private static bool IsWhole(this string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i]))
                continue;
            if (i + 1 >= text.Length || !char.IsSurrogatePair(text[i], text[i + 1]))
                return false;
            i++;
        }

        return true;
    }

    private static void Need(bool holds, string key, FormattableString why)
    {
        if (!holds)
            throw Refusal(key, why);
    }

    private static ModelLimitExceededException Refusal(string key, FormattableString why) =>
        new($"{key}: {FormattableString.Invariant(why)}");
}
