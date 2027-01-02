using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Wavefront;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>obj-read</c> target: the whole input is a <c>.obj</c> file, read with no external files, so every
/// <c>mtllib</c> it names is reported missing. It then walks every node's world transform.
/// </summary>
/// <remarks>
/// The reader requests nothing from <c>CodecBuffers</c>, so the request budgets only bound what it might; the heap
/// ceiling is what counts. The 1 MiB input binds before <see cref="Limits"/> do: each corner of a face costs at least
/// two bytes and each new vertex about six, and a vertex with every attribute, its key in the corner map and its share
/// of the growing lists and the arrays they become is a few hundred bytes, so a file allocates well under its
/// <c>HeapCeiling</c> of 256 MiB.
/// </remarks>
public static class ObjReadTarget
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
            MaxNodes = 65_536,
            MaxMeshes = 4_096,
            MaxPrimitives = 16_384,
            MaxVertices = 262_144,
            MaxIndices = 786_432,
            MaxImages = 1_024,
            MaxImageBytes = 4_194_304,
        };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "obj-read",
            ["Darkraise.Models"],
            [
                "src/Darkraise/Models/Wavefront",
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
                "tests/Darkraise.Imaging.Testing/Fuzzing/ObjReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "obj-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        context.MarkIdentifyDone();
        Model model = new ObjReader().Read(source, new ModelReadOptions { Limits = Limits }, context.CancellationToken);
        for (int node = 0; node < model.Nodes.Count; node++)
            _ = model.WorldTransform(node);
    }
}
