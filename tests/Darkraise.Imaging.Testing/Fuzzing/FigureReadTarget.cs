using System.Buffers.Binary;
using System.Numerics;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;
using Darkraise.Models.Gltf;
using Darkraise.Models.Painting;
using Darkraise.Models.Rigging;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>figure-read</c> target: the input is a parts file, read once as a set of reference pictures and once as a figure,
/// which is then built, painted, given its bones and its walk, written as GLB, searched for places where a part comes through
/// another and compared with its pictures. After a zero byte, which JSON does not hold, come the rectangles its pictures are
/// painted with.
/// </summary>
/// <remarks>
/// <para>
/// Every picture the file names is the same one of <see cref="PictureWidth"/> by <see cref="PictureHeight"/> pixels, a dark
/// box on a grey ground, over which each seven bytes after the zero paint a rectangle: left, top, width, height, red, green,
/// blue. A name that ends in <c>.json</c> opens a small file of views. So a mutation reaches the cut-out without having to
/// get through a compressed picture, which <c>png-decode</c> and its like are for.
/// </para>
/// <para>
/// <c>MaxRequest</c> is the largest image a comparison draws here: twice the way from its middle, at most
/// <see cref="FarthestLook"/> dots from the picture, to the far edge of the picture and one picture more, four bytes a pixel.
/// </para>
/// <para>
/// A step may refuse with a <see cref="FileFormatException"/>, which ends that step only. Any other exception is a finding,
/// and so is a set whose own text is refused or reads back as another set.
/// </para>
/// </remarks>
public static class FigureReadTarget
{
    /// <summary>The largest input the target reads; a larger one returns before the reader.</summary>
    public const int MaxFileBytes = 16_384;

    /// <summary>The columns of every picture.</summary>
    public const int PictureWidth = 48;

    /// <summary>The rows of every picture.</summary>
    public const int PictureHeight = 64;

    private const int MostRectangles = 1_024;

    /// <summary>The largest text of a set read back: numbers may take more room there than in the input.</summary>
    private const int MostText = 1_048_576;

    /// <summary>The farthest column or row a viewer may look at for the comparison to be drawn.</summary>
    private const int FarthestLook = 256;

    /// <summary>
    /// The height the sides are drawn at to find what comes through: a place of up to 5 pixels is small enough there.
    /// </summary>
    internal const int SpecksHeight = 256;

    /// <summary>The height for a figure much wider than high, whose sixteen sides are up to eight times as wide as high.</summary>
    private const int WideSpecksHeight = 64;

    /// <summary>The limits every run reads with, built on each access (see <see cref="Target"/>).</summary>
    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists, and BuildLimits is instrumented.
    public static BuildLimits Limits =>
        new()
        {
            MaxFileBytes = MaxFileBytes,
            MaxParts = 64,
            MaxPartPoints = 2_500,
            MaxPoints = 4_000,
            MaxMeltCells = 32_768,
            MaxSheet = 512,
            References = new ReferenceLimits
            {
                MaxFileBytes = MaxFileBytes,
                MaxViews = 6,
                MaxPictureBytes = 65_536,
                MaxPicturePixels = PictureWidth * PictureHeight,
                MaxTotalPixels = 6 * PictureWidth * PictureHeight,
                MaxPolygonPoints = 256,
            },
        };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "figure-read",
            ["Darkraise.Models.Building", "Darkraise.Models.Comparing", "Darkraise.Models.Painting", "Darkraise.Models.Rigging"],
            [
                "src/Darkraise/Models/Building",
                "src/Darkraise/Models/Comparing",
                "src/Darkraise/Models/Painting",
                "src/Darkraise/Models/Rigging",
                "src/Darkraise/Models/Editing/Decimator.cs",
                "src/Darkraise/Models/Editing/EditTools.cs",
                "src/Darkraise/Models/Editing/EvenRays.cs",
                "src/Darkraise/Models/Editing/MeshSurfaceIndex.cs",
                "src/Darkraise/Models/Editing/ModelGeometry.cs",
                "src/Darkraise/Models/Gltf/GlbWriter.cs",
                "src/Darkraise/Models/Rendering",
                "src/Darkraise/Models/Model.cs",
                "src/Darkraise/Models/ModelAnimation.cs",
                "src/Darkraise/Models/ModelNode.cs",
                "src/Darkraise/Models/ModelMesh.cs",
                "src/Darkraise/Models/ModelMaterial.cs",
                "src/Darkraise/Models/ModelPose.cs",
                "src/Darkraise/Models/ModelScene.cs",
                "src/Darkraise/Models/ModelExceptions.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FigureReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 2_162_688, IdentifyBudget: 1_048_576, BufferBudget: 33_554_432, HeapCeiling: 536_870_912),
            "figure-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        int end = input.Span.IndexOf((byte)0);
        ReadOnlyMemory<byte> file = end < 0 ? input : input[..end];
        byte[] picture = Paint(end < 0 ? default : input.Span[(end + 1)..]);
        BuildLimits limits = Limits;
        CancellationToken token = context.CancellationToken;

        Step(() =>
        {
            ReferenceSet references = ReferenceSet.Read(file, Open, limits.References, token);
            _ = PictureMeasures.Of(references, token);
            HoldOwnText(references.ToJson(), references.Hash, Open, limits.References, token);
        });
        Step(() =>
        {
            FigureFile figure = FigureFile.Read(file, Open, limits, token);
            BuiltFigure built = FigureBuilder.Build(figure, null, token);
            if (figure.IsPainted)
                built = FigurePainter.Paint(figure, built, token);
            if (figure.IsRigged)
                built = FigureRig.Bind(figure, built, token);
            if (figure.IsWalking)
                built = WalkClip.Make(figure, built, token);
            using var glb = new MemoryStream();
            GlbWriter.Write(built.Model, glb, null, token);
            _ = MeshFaults.Find(built.Model, token);
            Vector3 size = ModelGeometry.Bounds(built.Model).Size;
            bool isWide = Math.Max(size.X, size.Z) > 2 * size.Y;
            _ = PartSpecks.Find(built.Model, isWide ? WideSpecksHeight : SpecksHeight, token);
            if (figure.IsWalking)
                _ = MotionFaults.Find(built.Model, built.Model.Animations[0], figure.MetresPerDot, token);
            if (figure.References is not { } references || !IsNear(references))
                return;
            _ = OutlineComparison.Compare(built.Model, references, token);
            if (figure.IsPainted)
                _ = FigureColours.Compare(built.Model, references, figure.Face, token);
        });

        IByteSource Open(string name) =>
            ByteSource.FromMemory(name.EndsWith(".json", StringComparison.Ordinal) ? Views.ToArray() : picture);
    }

    /// <summary>Reads a set's own text back, which has to be allowed and to be the same set.</summary>
    internal static void HoldOwnText(
        string text,
        string hash,
        Func<string, IByteSource> open,
        ReferenceLimits limits,
        CancellationToken token
    )
    {
        string back;
        try
        {
            byte[] file = System.Text.Encoding.UTF8.GetBytes(text);
            back = ReferenceSet.Read(file, open, limits with { MaxFileBytes = MostText }, token).Hash;
        }
        catch (FileFormatException error)
        {
            throw new InvalidOperationException($"the own text of the set {hash} is refused, {error.Message}: {text}", error);
        }

        if (back != hash)
            throw new InvalidOperationException($"the set {hash} reads back as {back}: {text}");
    }

    private static ReadOnlySpan<byte> Views =>
        """{ "metresPerDot": 0.01, "groundRow": 60, "front": { "picture": "front", "centre": 24 } }"""u8;

    /// <summary>Whether the viewer looks at a point near the picture: the image drawn to compare with grows with the way there.</summary>
    private static bool IsNear(ReferenceSet references) =>
        Math.Abs(references.EyeRow) <= FarthestLook && references.Views.All(view => Math.Abs(view.Centre) <= FarthestLook);

    /// <summary>Runs one step; a refusal ends the step alone.</summary>
    private static void Step(Action step)
    {
        try
        {
            step();
        }
        catch (FileFormatException error) when (error is not CodecFaultException) { }
    }

    /// <summary>The picture as an uncompressed BMP of 24 bits a pixel.</summary>
    private static byte[] Paint(ReadOnlySpan<byte> rectangles)
    {
        const int Start = 54;
        const int Row = PictureWidth * 3;
        var file = new byte[Start + (Row * PictureHeight)];
        "BM"u8.CopyTo(file);
        Write(2, file.Length);
        Write(10, Start);
        Write(14, 40);
        Write(18, PictureWidth);
        Write(22, PictureHeight);
        file[26] = 1;
        file[28] = 24;
        Fill(file, 0, 0, PictureWidth, PictureHeight, 200, 200, 200);
        Fill(file, 14, 8, 20, 52, 60, 60, 60);
        for (int i = 0; i < MostRectangles && rectangles.Length >= 7; i++, rectangles = rectangles[7..])
            Fill(
                file,
                rectangles[0] % PictureWidth,
                rectangles[1] % PictureHeight,
                rectangles[2],
                rectangles[3],
                rectangles[4],
                rectangles[5],
                rectangles[6]
            );
        return file;

        void Write(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);

        static void Fill(byte[] file, int left, int top, int width, int height, byte red, byte green, byte blue)
        {
            for (int y = top; y < Math.Min(PictureHeight, top + height); y++)
            {
                // A BMP begins with its lowest row.
                int at = Start + ((PictureHeight - 1 - y) * Row) + (left * 3);
                for (int x = left; x < Math.Min(PictureWidth, left + width); x++, at += 3)
                    (file[at], file[at + 1], file[at + 2]) = (blue, green, red);
            }
        }
    }
}
