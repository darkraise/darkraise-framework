using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>polygon-mesh-read</c> target: the whole input is a mesh file, which is read, written and read back, taken through
/// its steps, measured, posed for its views, written as FBX, which <see cref="FbxReader"/> then has to read, drawn up as a
/// model and opened from that model again.
/// </summary>
/// <remarks>
/// Reading and each step may refuse with a <see cref="FileFormatException"/>, which ends the run. Any other exception is a
/// finding, and so is a mesh whose own file is refused or says something else, a mesh a step has made larger than allowed or
/// left with an index, a number, a bone or a weight that is none, more triangles after a step that only takes some away or
/// lets them be, more open edges than edges, a view from nowhere, and an FBX file that is refused or has another number of
/// nodes.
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
            MaxSteps = 10,
            MaxRays = 32,
            MaxKept = 2,
            MaxTexels = 64,
            MaxViews = 4,
            MaxBones = 36,
            MaxPoses = 6,
            MaxCubes = 20_000,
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
                "src/Darkraise/Models/Editing/MikkTangents.cs",
                "src/Darkraise/Models/Editing/ModelPicking.cs",
                "src/Darkraise/Models/Painting/FlatPieces.cs",
                "src/Darkraise/Models/Painting/PackedSheet.cs",
                "src/Darkraise/Models/Painting/SheetPacking.cs",
                "src/Darkraise/Models/Painting/TextureLayout.cs",
                "src/Darkraise/Models/Rendering/ModelBounds.cs",
                "src/Darkraise/Models/Rendering/ModelCamera.cs",
                "src/Darkraise/Models/Rendering/SoftwareRenderer.cs",
                "src/Darkraise/Models/Rendering/SoftwareTexture.cs",
                "src/Darkraise/Models/Rendering/SrgbEncoding.cs",
                "src/Darkraise/Models/Wavefront/ObjTriangulator.cs",
                "src/Darkraise/Models/ModelBudget.cs",
                "src/Darkraise/Models/IModelReader.cs",
                "src/Darkraise/Models/ModelFiles.cs",
                "src/Darkraise/Models/Model.cs",
                "src/Darkraise/Models/ModelNode.cs",
                "src/Darkraise/Models/ModelMesh.cs",
                "src/Darkraise/Models/ModelMaterial.cs",
                "src/Darkraise/Models/ModelAnimation.cs",
                "src/Darkraise/Models/ModelImage.cs",
                "src/Darkraise/Models/ModelNotes.cs",
                "src/Darkraise/Models/ModelPose.cs",
                "src/Darkraise/Models/ModelScene.cs",
                "src/Darkraise/Models/ModelTexture.cs",
                "src/Darkraise/Models/ModelLoadReport.cs",
                "src/Darkraise/Models/ModelLimits.cs",
                "src/Darkraise/Models/ModelReadOptions.cs",
                "src/Darkraise/Models/ModelExceptions.cs",
                "src/Darkraise/Models/Gltf/GlbWriter.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PolygonMeshReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            // A run has the identify budget until its first bake, and one without a bake to its end. Each bake then writes three
            // PNG files, whose encoder takes a buffer of 1 MiB whatever their size: 27 MiB for the nine that ten steps have room
            // for, and the rest for the pictures that are opened again.
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 33_554_432, HeapCeiling: 268_435_456),
            "polygon-mesh-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        PolygonLimits limits = Limits;
        CancellationToken token = context.CancellationToken;
        PolygonMeshFile file = PolygonMeshFile.Read(input, limits, token);
        HoldOwnFile(file, limits, token);

        var work = new PolygonWork(file.Mesh, limits);
        foreach (PolygonStep step in file.Steps)
        {
            if (step is BakeStep)
                context.MarkIdentifyDone();
            int before = work.Mesh.TriangleCount;
            work.Do(step, token);
            Hold(work.Mesh, step, before, limits);
        }

        PolygonMesh mesh = work.Mesh;
        PolygonMeasures measures = PolygonMeasures.Of(mesh, token);
        if (measures.OpenEdges > measures.Edges || measures.Inward is not (>= 0 and <= 1))
            throw new InvalidOperationException($"{measures.OpenEdges} open edges of {measures.Edges}, inward {measures.Inward}");
        foreach (PolygonView view in file.Views)
        {
            _ = view.ModelOf(mesh, token);
            System.Numerics.Vector3 eye = view.CameraOf(mesh).Eye;
            if (!float.IsFinite(eye.LengthSquared()))
                throw new InvalidOperationException($"the view {view.Name} is seen from {eye}");
        }

        using var fbx = new MemoryStream();
        FbxWriter.Write(mesh, fbx, token);
        HoldFbx(mesh, fbx.ToArray(), token);
        GlbWriter.Write(mesh.ToModel(token), Stream.Null, cancellationToken: token);
        // Last, for it refuses a mesh whose faces make more corners as triangles than are allowed.
        _ = PolygonModel.Open(mesh.ToModel(token), mesh.Name, limits, cancellationToken: token);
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
        if (step is not (SoftenStep or MendStep or BacksStep) && mesh.TriangleCount > before)
            throw new InvalidOperationException($"{step.Name} made {mesh.TriangleCount} triangles of {before}");
        foreach (int point in mesh.Corners.Span)
            if ((uint)point >= (uint)mesh.Points.Length)
                throw new InvalidOperationException($"{step.Name} left a corner at the point {point} of {mesh.Points.Length}");
        if (mesh.Skin is PolygonSkin skin)
            HoldSkin(skin);
        HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector3, float>(mesh.Points.Span), "point");
        HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector3, float>(mesh.Normals.Span), "normal");
        foreach (PolygonLayer<System.Numerics.Vector2> layer in mesh.Uvs)
            HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector2, float>(layer.Values.Span), "UV");
        foreach (PolygonLayer<System.Numerics.Vector4> layer in mesh.Colours)
            HoldNumbers(MemoryMarshal.Cast<System.Numerics.Vector4, float>(layer.Values.Span), "colour");

        void HoldSkin(PolygonSkin skin)
        {
            if (skin.Bones.Count > limits.MaxBones || skin.Weights.Length != mesh.Points.Length)
                throw new InvalidOperationException(
                    $"{step.Name} left {skin.Bones.Count} bones and {skin.Weights.Length} weights for {mesh.Points.Length} points"
                );
            foreach (PolygonBone bone in skin.Bones)
            {
                if (bone.Parent >= skin.Bones.Count || !float.IsFinite(bone.Place.LengthSquared() + bone.Turn.LengthSquared()))
                    throw new InvalidOperationException($"{step.Name} left the bone {bone}");
            }

            foreach (JointInfluences at in skin.Weights.Span)
            {
                float sum = at.Weights.X + at.Weights.Y + at.Weights.Z + at.Weights.W;
                if (
                    !(sum == 0 || MathF.Abs(sum - 1) < 0.01f)
                    || Math.Max(Math.Max(at.Joint0, at.Joint1), Math.Max(at.Joint2, at.Joint3)) >= skin.Bones.Count
                )
                    throw new InvalidOperationException($"{step.Name} left the weights {at} for {skin.Bones.Count} bones");
            }
        }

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

        // The bones hang under a node of their own.
        int nodes = 1 + mesh.Nodes.Count + (mesh.Skin is PolygonSkin skin ? 1 + skin.Bones.Count : 0);
        if (model.Nodes.Count != nodes)
            throw new InvalidOperationException($"{nodes} nodes read back from FBX as {model.Nodes.Count}");
    }
}
