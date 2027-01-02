using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>fbx-read</c> target: the whole input is a binary FBX file, read with no external files. It then walks every
/// node's world transform, so a hierarchy the reader accepted must be one it can use.
/// </summary>
/// <remarks>
/// Under <see cref="Limits"/> the most a file can allocate is 16 MiB of decoded arrays (twice over where an array is
/// widened to doubles), the records of a 1 MiB input, and 262,144 vertices with their corner keys, attributes and
/// dictionary entries (a few hundred bytes each, about 100 MiB): <c>HeapCeiling</c> is 256 MiB.
/// </remarks>
public static class FbxReadTarget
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
            MaxRecords = 262_144,
            MaxNodes = 65_536,
            MaxMeshes = 4_096,
            MaxPrimitives = 16_384,
            MaxVertices = 262_144,
            MaxIndices = 786_432,
            MaxBufferBytes = 16_777_216,
            MaxImages = 1_024,
            MaxImageBytes = 4_194_304,
        };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "fbx-read",
            ["Darkraise.Models"],
            [
                "src/Darkraise/Models/Fbx",
                "src/Darkraise/Models/Wavefront/ObjTriangulator.cs",
                "src/Darkraise/Models/ModelBudget.cs",
                "src/Darkraise/Models/ModelFiles.cs",
                "src/Darkraise/Models/Model.cs",
                "src/Darkraise/Models/ModelNode.cs",
                "src/Darkraise/Models/ModelMesh.cs",
                "src/Darkraise/Models/ModelMaterial.cs",
                "src/Darkraise/Models/ModelTexture.cs",
                "src/Darkraise/Models/ModelImage.cs",
                "src/Darkraise/Models/ModelAnimation.cs",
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
                "tests/Darkraise.Imaging.Testing/Fuzzing/FbxReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "fbx-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        context.MarkIdentifyDone();
        Model model = new FbxReader().Read(source, new ModelReadOptions { Limits = Limits }, context.CancellationToken);
        for (int node = 0; node < model.Nodes.Count; node++)
            _ = model.WorldTransform(node);
    }
}
