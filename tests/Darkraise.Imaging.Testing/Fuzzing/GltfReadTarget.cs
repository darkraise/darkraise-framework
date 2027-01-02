using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>gltf-read</c> target: the whole input is a <c>.gltf</c> or <c>.glb</c> file, read with no external files.
/// It then walks every node's world transform, so a hierarchy the reader accepted must be one it can use.
/// </summary>
/// <remarks>
/// The reader requests nothing from <c>CodecBuffers</c>, so the request budgets only bound what it might; the heap
/// ceiling is what counts. Under <see cref="Limits"/> the most a file can allocate is every attribute array of
/// 262,144 vertices (120 bytes each, twice over while each is converted from floats, about 63 MiB), 786,432 indices
/// read and expanded (about 6 MiB), 4 MiB each of buffers and images, and the JSON document and its strings (a few
/// times the 1 MiB input): <c>HeapCeiling</c> is 256 MiB.
/// </remarks>
public static class GltfReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The limits every run reads with, built on each access (see <see cref="Target"/>).</summary>
    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and ModelLimits is instrumented.
    public static ModelLimits Limits =>
        new()
        {
            MaxInputBytes = MaxFileBytes,
            MaxJsonBytes = MaxFileBytes,
            MaxNodes = 65_536,
            MaxMeshes = 4_096,
            MaxPrimitives = 16_384,
            MaxVertices = 262_144,
            MaxIndices = 786_432,
            MaxBufferBytes = 4_194_304,
            MaxImages = 1_024,
            MaxImageBytes = 4_194_304,
        };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "gltf-read",
            ["Darkraise.Models"],
            [
                "src/Darkraise/Models/Gltf",
                "src/Darkraise/Models/ModelBudget.cs",
                "src/Darkraise/Models/ModelFiles.cs",
                "src/Darkraise/Models/Model.cs",
                "src/Darkraise/Models/ModelNode.cs",
                "src/Darkraise/Models/ModelMesh.cs",
                "src/Darkraise/Models/ModelMaterial.cs",
                "src/Darkraise/Models/ModelTexture.cs",
                "src/Darkraise/Models/ModelImage.cs",
                "src/Darkraise/Models/ModelLoadReport.cs",
                "src/Darkraise/Models/ModelLimits.cs",
                "src/Darkraise/Models/ModelReadOptions.cs",
                "src/Darkraise/Models/ModelExceptions.cs",
                "src/Darkraise/Models/IModelReader.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/GltfReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "gltf-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        context.MarkIdentifyDone();
        Model model = new GltfReader().Read(source, new ModelReadOptions { Limits = Limits }, context.CancellationToken);
        for (int node = 0; node < model.Nodes.Count; node++)
            _ = model.WorldTransform(node);
    }
}
