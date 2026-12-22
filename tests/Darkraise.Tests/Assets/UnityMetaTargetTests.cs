using System.Text;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Assets;

public sealed class UnityMetaTargetTests
{
    private const string SpriteMeta =
        "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\nTextureImporter:\n  spriteMode: 2\n  textureType: 8\n"
        + "  spriteSheet:\n    sprites:\n    - name: hero_0\n      rect:\n        x: 0\n        y: 0\n        width: 16\n"
        + "        height: 16\n      alignment: 9\n      pivot: {x: 0.25, y: 0.5}\n      border: {x: 1, y: 2, z: 3, w: 4}\n";

    private const string ModelMeta =
        "fileFormatVersion: 2\nguid: cc000000000000000000000000000001\nModelImporter:\n  externalObjects:\n  - first:\n"
        + "      type: UnityEngine:Material\n      name: crate\n    second: {fileID: 2100000, guid: aa000000000000000000000000000001, type: 2}\n"
        + "  materials:\n    materialImportMode: 2\n    materialName: 0\n    materialSearch: 1\n    materialLocation: 1\n";

    private const string Material =
        "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: crate\n  m_ValidKeywords: [_NORMALMAP]\n  m_SavedProperties:\n"
        + "    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: bb000000000000000000000000000001, type: 3}\n"
        + "    m_Floats:\n    - _Metallic: 0.5\n    m_Colors:\n    - _Color: {r: 1, g: 0.5, b: 0, a: 1}\n";

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("unity-meta");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Assets"], target.InstrumentPrefixes);
        Assert.Equal("unity-meta.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Assets/UnityYaml.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Assets/UnitySprites.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Assets/UnityMaterials.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Assets/UnityMeta.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/UnityMetaTarget.cs", target.SourcePaths);
    }

    [Theory]
    [InlineData(SpriteMeta)]
    [InlineData(ModelMeta)]
    [InlineData(Material)]
    [InlineData("")]
    [InlineData(
        "TextureImporter:\n  spriteMode: 2\n  spriteSheet:\n    sprites:\n    - rect:\n        x: 2147483647\n        width: 2147483647\n"
    )]
    [InlineData("Material:\n  m_SavedProperties:\n    m_Colors:\n    - _Color: {r: 1e999, g: -, b\n")]
    [InlineData("ModelImporter:\n  externalObjects:\n  - first:\n  - second: {guid: \n\t\t- : :\n")]
    public void A_file_passes(string text)
    {
        FuzzVerdict verdict = Evaluate(Encoding.UTF8.GetBytes(text));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Fact]
    public void Invalid_utf8_passes()
    {
        FuzzVerdict verdict = Evaluate([0xFF, 0xFE, 0x0A, 0xC0, 0x80, 0x3A, 0x0A]);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    // The most a file can make the parsers keep within the input cap: a list item on every line, each a line record
    // with its key and value strings.
    [Fact]
    public void The_peak_input_passes_within_its_heap_ceiling()
    {
        var file = new StringBuilder("TextureImporter:\n  spriteSheet:\n    sprites:\n");
        int lines = 0;
        while (file.Length < UnityMetaTarget.MaxFileBytes - 8)
        {
            file.Append("- a: b\n");
            lines++;
        }

        FuzzVerdict verdict = Evaluate(Encoding.ASCII.GetBytes(file.ToString()));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(
            verdict.HeapBytes > lines * 16L,
            $"the peak input allocated only {verdict.HeapBytes} bytes for {lines} lines"
        );
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("unity-meta")!, input, FuzzOracle.TheoryDeadline);
    }
}
