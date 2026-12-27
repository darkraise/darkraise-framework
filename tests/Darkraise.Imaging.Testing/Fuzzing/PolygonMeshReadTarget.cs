using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Polygons;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>polygon-mesh-read</c> target: the whole input is a mesh file, which is read, written and read back, taken through
/// its steps, drawn up as a model and written as FBX, which <see cref="FbxReader"/> then has to read.
/// </summary>
/// <remarks>
/// Reading and each step may refuse with a <see cref="FileFormatException"/>, which ends the run. Any other exception is a
/// finding, and so is a mesh whose own file is refused or says something else, a mesh a step has made larger than allowed or
/// left with an index or a number that is none, a reduced mesh with more triangles than before, and an FBX file that is
/// refused or has another number of nodes.
/// </remarks>
public static class PolygonMeshReadTarget
{
    /// <summary>The largest input the target reads; a larger one returns before the reader.</summary>
    public const int MaxFileBytes = 16_384;

    /// <summary>The limits every run reads with, built on each access (see <see cref="Target"/>).</summary>
    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and PolygonLimits is instrumented.
    public static PolygonLimits Limits =>
        new()
        {
            MaxFileBytes = MaxFileBytes,
            MaxPoints = 4_000,
            MaxNodes = 64,
            MaxMaterials = 16,
            MaxMarks = 16,
            MaxSteps = 6,
            MaxRays = 32,
        };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "polygon-mesh-read",
            ["Darkraise.Models.Polygons", "Darkraise.Models.Fbx"],
            [
                "src/Darkraise/Models/Polygons",
                "src/Darkraise/Models/Fbx",
                "src/Darkraise/Models/Comparing/FileNode.cs",
                "src/Darkraise/Models/Editing/EditTools.cs",
                "src/Darkraise/Models/Editing/MeshSurfaceIndex.cs",
                "src/Darkraise/Models/Wavefront/ObjTriangulator.cs",
                "src/Darkraise/Models/ModelBudget.cs",
                "src/Darkraise/Models/ModelFiles.cs",
                "src/Darkraise/Models/Model.cs",
                "src/Darkraise/Models/ModelNode.cs",
                "src/Darkraise/Models/ModelMesh.cs",
                "src/Darkraise/Models/ModelMaterial.cs",
                "src/Darkraise/Models/ModelLoadReport.cs",
                "src/Darkraise/Models/ModelLimits.cs",
                "src/Darkraise/Models/ModelReadOptions.cs",
                "src/Darkraise/Models/ModelExceptions.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PolygonMeshReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "polygon-mesh-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        PolygonLimits limits = Limits;
        CancellationToken token = context.CancellationToken;
        PolygonMeshFile file = PolygonMeshFile.Read(input, limits, token);
        HoldOwnFile(file, limits, token);

        PolygonMesh mesh = file.Mesh;
        foreach (PolygonStep step in file.Steps)
        {
            int before = mesh.TriangleCount;
            mesh = step.Run(mesh, limits, token);
            Hold(mesh, step, before, limits);
        }

        _ = mesh.ToModel(token);
        using var fbx = new MemoryStream();
        FbxWriter.Write(mesh, fbx, token);
        HoldFbx(mesh, fbx.ToArray(), token);
    }

    /// <summary>Writes a file and reads it back, which has to be allowed and to say the same, byte for byte.</summary>
    private static void HoldOwnFile(PolygonMeshFile file, PolygonLimits limits, CancellationToken token)
    {
        byte[] first = Written(file);
        PolygonMeshFile back;
        try
        {
            // Numbers and escaped names may take more room there than in the input.
            back = PolygonMeshFile.Read(first, limits with { MaxFileBytes = PolygonLimits.Default.MaxFileBytes }, token);
        }
        catch (FileFormatException error)
        {
            throw new InvalidOperationException($"a mesh's own file is refused: {error.Message}", error);
        }

        if (!first.AsSpan().SequenceEqual(Written(back)))
            throw new InvalidOperationException("a mesh's own file reads back as another mesh");

        byte[] Written(PolygonMeshFile what)
        {
            using var output = new MemoryStream();
            what.Write(output, cancellationToken: token);
            return output.ToArray();
        }
    }

    private static void Hold(PolygonMesh mesh, PolygonStep step, int before, PolygonLimits limits)
    {
        if (mesh.Points.Length > limits.MaxPoints || mesh.Corners.Length > limits.MaxPoints)
            throw new InvalidOperationException(
                $"{step.Name} made {mesh.Points.Length} points and {mesh.Corners.Length} corners"
            );
        if (step is ReduceStep && mesh.TriangleCount > before)
            throw new InvalidOperationException($"reduce made {mesh.TriangleCount} triangles of {before}");
        foreach (int point in mesh.Corners.Span)
            if ((uint)point >= (uint)mesh.Points.Length)
                throw new InvalidOperationException($"{step.Name} left a corner at the point {point} of {mesh.Points.Length}");
        HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector3, float>(mesh.Points.Span), "point");
        HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector3, float>(mesh.Normals.Span), "normal");
        foreach (PolygonLayer<System.Numerics.Vector2> layer in mesh.Uvs)
            HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector2, float>(layer.Values.Span), "UV");
        foreach (PolygonLayer<System.Numerics.Vector4> layer in mesh.Colours)
            HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector4, float>(layer.Values.Span), "colour");

        void HoldNumbers(ReadOnlySpan<float> numbers, string what)
        {
            foreach (float number in numbers)
                if (!float.IsFinite(number))
                    throw new InvalidOperationException($"{step.Name} left a {what} of {number}");
        }
    }

    private static void HoldFbx(PolygonMesh mesh, byte[] fbx, CancellationToken token)
    {
        using IByteSource source = ByteSource.FromMemory(fbx);
        Model model;
        try
        {
            model = new FbxReader().Read(source, new ModelReadOptions(), token);
        }
        catch (FileFormatException error)
        {
            throw new InvalidOperationException($"the FBX of a mesh is refused: {error.Message}", error);
        }

        if (model.Nodes.Count != 1 + mesh.Nodes.Count)
            throw new InvalidOperationException($"{1 + mesh.Nodes.Count} nodes read back from FBX as {model.Nodes.Count}");
    }
}
