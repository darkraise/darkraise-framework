using System.Text;
using Darkraise.Assets;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>unity-meta</c> target: the whole input is the text of a Unity <c>.meta</c> or <c>.mat</c> file, read the way
/// the catalogue and the Unity readers read it: its GUID from the header, a texture importer's sprites, a model
/// importer's material settings and a material's properties.
/// </summary>
/// <remarks>
/// The parsers fail by returning null or an error, never by throwing, so any exception is a finding. The parse keeps
/// a line record per line with its key and value, a few dozen bytes for every two bytes of input at most, so a file
/// allocates well under the 256 MiB <c>HeapCeiling</c> within the 1 MiB input.
/// </remarks>
public static class UnityMetaTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the parsers.</summary>
    public const int MaxFileBytes = 1_048_576;

    private const int TextureSide = 4096;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "unity-meta",
            ["Darkraise.Assets"],
            [
                "src/Darkraise/Assets/UnityYaml.cs",
                "src/Darkraise/Assets/UnityMeta.cs",
                "src/Darkraise/Assets/UnitySprites.cs",
                "src/Darkraise/Assets/UnityMaterials.cs",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/UnityMetaTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "unity-meta.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        _ = UnityMeta.ParseGuid(input.Span[..Math.Min(input.Length, 256)]);
        string text = Encoding.UTF8.GetString(input.Span);
        _ = UnitySprites.Parse(text, "texture", TextureSide, TextureSide);
        _ = UnityMaterials.ReadImporter(text);
        _ = UnityMaterials.ReadMaterial(text, out _);
    }
}
