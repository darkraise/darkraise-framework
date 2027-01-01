using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Inference.Vulkan.Shaders;

namespace Darkraise.Tests.Inference.Vulkan;

public sealed class ShaderModulesTests
{
    private const string Folder = "src/Darkraise/Inference/Vulkan/Shaders";

    [Fact]
    public void TheCommittedFile_WasBuiltFromTheCommittedSources()
    {
        ShaderModules modules = Committed();
        SortedDictionary<string, string> now = new(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(RepositoryFiles.Path(Folder)))
        {
            if (Path.GetExtension(path) is ".comp" or ".glsl")
            {
                string text = File.ReadAllText(path).ReplaceLineEndings("\n");
                now[Path.GetFileName(path)] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            }
        }

        SortedDictionary<string, string> built = new(StringComparer.Ordinal);
        foreach ((string name, byte[] hash) in modules.Sources)
            built[name] = Convert.ToHexString(hash);

        Assert.True(built.SequenceEqual(now), "shaders.bin is old: run tools/inference/shaders.py build");
        const uint spirV = 0x07230203;
        Assert.All(modules.Words, module => Assert.Equal(spirV, module.Value[0]));
        Assert.Contains("elementwise", modules.Words.Keys);
        Assert.InRange(new FileInfo(RepositoryFiles.Path(Folder + "/shaders.bin")).Length, 1, 200 * 1000);
    }

    [Fact]
    public void AFileThatIsCutOffOrOfAnotherKind_IsRefused()
    {
        byte[] name = [1, (byte)'a'];
        byte[] whole = [.. "DRSH"u8, 1, 0, 0, 0, .. name, .. new byte[32], 1, 0, 0, 0, .. name, 5, 0, 0, 0, .. new byte[20]];
        Assert.Equal(5, Read(whole).Words["a"].Length);

        for (int length = 0; length < whole.Length; length++)
            Assert.Throws<EndOfStreamException>(() => Read(whole[..length]));
        byte[] huge = [.. whole];
        huge[^21] = 0x7F;
        Assert.Throws<InvalidDataException>(() => Read(huge));
        Assert.Throws<InvalidDataException>(() => Read([(byte)'X', .. whole[1..]]));
    }

    private static ShaderModules Committed()
    {
        using FileStream file = File.OpenRead(RepositoryFiles.Path(Folder + "/shaders.bin"));
        return ShaderModules.Read(file);
    }

    private static ShaderModules Read(byte[] content)
    {
        using MemoryStream file = new();
        using (GZipStream packed = new(file, CompressionLevel.Fastest, leaveOpen: true))
            packed.Write(content);
        file.Position = 0;
        return ShaderModules.Read(file);
    }
}
