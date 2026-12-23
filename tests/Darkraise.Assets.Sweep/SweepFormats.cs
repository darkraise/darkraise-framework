namespace Darkraise.Assets.Sweep;

/// <summary>The formats the asset-viewer programme has in scope, each with its file extensions.</summary>
internal static class SweepFormats
{
    private static readonly (string Id, string[] Extensions)[] Table =
    [
        ("png", [".png"]),
        ("jpg", [".jpg", ".jpeg"]),
        ("gif", [".gif"]),
        ("bmp", [".bmp"]),
        ("dds", [".dds"]),
        ("jbig2", [".jb2", ".jbig2"]),
        ("svg", [".svg"]),
        ("gltf", [".gltf"]),
        ("glb", [".glb"]),
        ("obj", [".obj"]),
        ("fbx", [".fbx"]),
        ("wav", [".wav"]),
        ("ogg", [".ogg"]),
        ("mp3", [".mp3"]),
    ];

    private static readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> ByExtension = Table
        .SelectMany(format => format.Extensions.Select(extension => (extension, format.Id)))
        .ToDictionary(pair => pair.extension, pair => pair.Id, StringComparer.OrdinalIgnoreCase)
        .GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>Every format id, in the order reports list them.</summary>
    public static IReadOnlyList<string> Ids { get; } = [.. Table.Select(format => format.Id)];

    /// <summary>The format of a file name or path by its extension, or null when it is out of scope.</summary>
    public static string? FromPath(ReadOnlySpan<char> path) =>
        ByExtension.TryGetValue(Path.GetExtension(path), out string? id) ? id : null;

    /// <summary>The position of <paramref name="id"/> in <see cref="Ids"/>, or -1.</summary>
    public static int IndexOf(string id) => Array.FindIndex(Table, format => format.Id == id);
}
