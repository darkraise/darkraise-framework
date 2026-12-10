using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Models;

public sealed class ModelReaderRegistryTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];
    private static readonly byte[] Positions = Floats(0, 0, 0, 1, 0, 0, 0, 1, 0);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-models-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void ReadFile_ReadsBuffersAndImagesBesideTheModelThroughRelativeAndEscapedPaths()
    {
        Write("parts/mesh data.bin", Positions);
        Write("textures/wood.png", Png);
        string model = Write("parts/model.gltf", ExternalModel("mesh%20data.bin", """[ { "uri": "../textures/wood.png" } ]"""));

        Model read = ModelReaderRegistry.CreateDefault().ReadFile(model);

        Assert.Equal(3, read.Meshes[0].Primitives[0].Positions.Length);
        ModelImage image = Assert.Single(read.Images);
        Assert.Equal(Png, image.Data.ToArray());
        Assert.Equal("../textures/wood.png", image.Uri);
        Assert.Equal("image/png", image.MimeType);
        Assert.Empty(read.Report.Notes);
    }

    [Fact]
    public void ReadFile_ReportsAMissingImageAndKeepsItEmpty()
    {
        Write("mesh.bin", Positions);
        string model = Write("model.gltf", ExternalModel("mesh.bin", """[ { "uri": "gone.png" } ]"""));

        Model read = ModelReaderRegistry.CreateDefault().ReadFile(model);

        Assert.True(Assert.Single(read.Images).Data.IsEmpty);
        ModelLoadNote note = Assert.Single(read.Report.Notes);
        Assert.Equal(ModelLoadNoteKind.MissingFile, note.Kind);
        Assert.Contains("gone.png", note.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFile_RefusesAModelWhoseBufferFileIsMissing()
    {
        string model = Write("model.gltf", ExternalModel("gone.bin", "[]"));

        var exception = Assert.Throws<FileFormatException>(() => ModelReaderRegistry.CreateDefault().ReadFile(model));

        Assert.Contains("gone.bin", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_ReportsEveryExternalFileMissingWithoutAResolver()
    {
        Model read = Read(Json("""{ "asset": { "version": "2.0" }, "images": [ { "uri": "a.png" } ] }"""));

        Assert.Equal(ModelLoadNoteKind.MissingFile, Assert.Single(read.Report.Notes).Kind);
    }

    [Theory]
    [InlineData("C:/secret.png")]
    [InlineData("/etc/secret.png")]
    [InlineData("//server/share/secret.png")]
    [InlineData("http://example.com/secret.png")]
    [InlineData("file:///C:/secret.png")]
    public void Read_RefusesARootedPathOrAUriSchemeWithoutResolvingIt(string uri)
    {
        bool resolved = false;
        var options = new ModelReadOptions
        {
            ResolveFile = _ =>
            {
                resolved = true;
                return null;
            },
        };

        Assert.Throws<MalformedFileException>(() =>
            Read(Json($$"""{ "asset": { "version": "2.0" }, "images": [ { "uri": "{{uri}}" } ] }"""), options)
        );
        Assert.False(resolved);
    }

    [Theory]
    [InlineData(new byte[] { 0x67, 0x6C, 0x54, 0x46, 2, 0, 0, 0 }, ".bin", true)]
    [InlineData(new byte[] { 0x7B }, ".gltf", true)]
    [InlineData(new byte[] { 0x7B }, ".GLB", true)]
    [InlineData(new byte[] { 0x7B }, ".json", false)]
    [InlineData(new byte[] { 0x7B }, null, false)]
    public void CanRead_TakesTheGlbSignatureOrAGltfExtension(byte[] header, string? extension, bool expected)
    {
        Assert.Equal(expected, new GltfReader().CanRead(header, extension));
    }

    [Fact]
    public void Read_PicksTheReaderBySignatureAndRefusesAnUnknownFile()
    {
        var registry = ModelReaderRegistry.CreateDefault();
        byte[] glb = Glb("""{ "asset": { "version": "2.0" }, "nodes": [ { "name": "n" } ] }""");

        using (IByteSource source = ByteSource.FromMemory(glb))
            Assert.Equal("n", registry.Read(source, extensionHint: ".dat").Nodes[0].Name);

        using IByteSource unknown = ByteSource.FromMemory("solid cube"u8.ToArray());
        Assert.Throws<UnsupportedFormatException>(() => registry.Read(unknown, extensionHint: ".stl"));
        Assert.Equal(["gltf", "fbx", "obj"], registry.Readers.Select(reader => reader.Format.Id));
    }

    private static byte[] ExternalModel(string bufferUri, string images) =>
        Json(
            $$"""
            {
              "asset": { "version": "2.0" },
              "nodes": [ { "mesh": 0 } ],
              "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ],
              "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ],
              "bufferViews": [ { "buffer": 0, "byteLength": 36 } ],
              "buffers": [ { "byteLength": 36, "uri": "{{bufferUri}}" } ],
              "images": {{images}}
            }
            """
        );

    private string Write(string relative, byte[] data)
    {
        string path = Path.Combine(_folder.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        return path;
    }
}
