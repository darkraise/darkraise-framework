using System.Reflection;
using Darkraise.Models.Polygons;

namespace Darkraise.Dlender;

/// <summary>The clips that the program brings along, which a step <c>animate</c> takes by <c>use</c>.</summary>
internal static class TypedSet
{
    private const string Folder = "Clips/";

    /// <summary>The clips by their names, in the order of the alphabet.</summary>
    public static IReadOnlyDictionary<string, AnimateStep> Clips { get; } = Read();

    private static SortedDictionary<string, AnimateStep> Read()
    {
        Assembly own = typeof(TypedSet).Assembly;
        var clips = new SortedDictionary<string, AnimateStep>(StringComparer.Ordinal);
        foreach (
            string resource in own.GetManifestResourceNames().Where(name => name.StartsWith(Folder, StringComparison.Ordinal))
        )
        {
            using Stream stream = own.GetManifestResourceStream(resource)!;
            byte[] file = new byte[stream.Length];
            stream.ReadExactly(file);
            string name = resource[Folder.Length..];
            clips.Add(name, PolygonMeshFile.ReadTyped(file, name));
        }

        return clips;
    }
}
