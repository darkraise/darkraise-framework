using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Audio;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Audio;

/// <summary>
/// The libvorbis-encoded files of <c>conformance/vorbis</c> against libvorbis's own decode of each
/// (<c>tools/assets/vorbis_conformance.py</c>): the same frame count, every sample within 2^-15.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class VorbisConformanceTests
{
    private const float Tolerance = 1f / 32768;

    private static readonly Lazy<Dictionary<string, JsonElement>> Cases = new(LoadCases);

    public static TheoryData<string> CaseIds => [.. Cases.Value.Keys.Order(StringComparer.Ordinal)];

    [Fact]
    public void The_set_is_registered_and_covers_the_required_behaviours()
    {
        var register = AssetRegister.Load(VerificationAssets.Path("register.json"));
        Assert.Contains(
            register.Assets,
            asset =>
                asset.Id == "conformance.vorbis" && asset.PathGlob == "conformance/vorbis/**" && asset.Storage == AssetStorage.Lfs
        );

        var cases = Cases.Value.Values.ToList();
        Assert.True(cases.Count >= 8, $"{cases.Count} cases");
        Assert.Contains(cases, c => c.GetProperty("channels").GetInt32() == 1);
        Assert.Contains(cases, c => c.GetProperty("channels").GetInt32() == 2);
        Assert.Contains(cases, c => c.GetProperty("channels").GetInt32() > 2);
        Assert.Contains(cases, c => c.GetProperty("sampleRate").GetInt32() <= 8000);
        Assert.Contains(cases, c => c.GetProperty("sampleRate").GetInt32() >= 48000);
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void A_case_decodes_as_libvorbis_decodes_it(string id)
    {
        JsonElement expected = Cases.Value[id];
        string casePath = VerificationAssets.Path(Path.Combine("conformance", "vorbis", "cases", id + ".ogg"));
        byte[] referenceBytes = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "vorbis", "references", id + ".f32"))
        );
        if (IsPointer(File.ReadAllBytes(casePath)) || IsPointer(referenceBytes))
            Assert.Skip($"{id}: the LFS objects are not fetched");

        int channels = expected.GetProperty("channels").GetInt32();
        long frames = expected.GetProperty("frames").GetInt64();
        Assert.Equal(frames * channels * sizeof(float), referenceBytes.Length);

        using AudioStream stream = AudioDecoderRegistry.CreateDefault().OpenFile(casePath);
        Assert.Equal("Vorbis", stream.Info.Codec);
        Assert.Equal(expected.GetProperty("sampleRate").GetInt32(), stream.Info.SampleRate);
        Assert.Equal(channels, stream.Info.Channels);

        float[] decoded = ReadAll(stream);
        Assert.Equal(frames, decoded.Length / channels);
        Assert.Equal(frames, stream.Info.FrameCount);

        // The references have the order of Vorbis, and what is decoded that of WAVE files.
        int[] order = channels switch
        {
            1 => [0],
            2 => [0, 1],
            3 => [0, 2, 1],
            6 => [0, 2, 1, 5, 3, 4],
            _ => throw new InvalidOperationException($"No order for {channels} channels."),
        };
        float worst = 0;
        int worstAt = 0;
        for (int i = 0; i < decoded.Length; i++)
        {
            float want = BinaryPrimitives.ReadSingleLittleEndian(
                referenceBytes.AsSpan((i - i % channels + order[i % channels]) * sizeof(float))
            );
            float error = MathF.Abs(decoded[i] - want);
            if (error > worst)
            {
                worst = error;
                worstAt = i;
            }
        }

        Assert.True(
            worst <= Tolerance,
            $"{id}: frame {worstAt / channels}, channel {worstAt % channels} is {worst} from the reference"
        );
    }

    private static float[] ReadAll(AudioStream stream)
    {
        var all = new List<float>();
        var buffer = new float[4096 * stream.Info.Channels];
        int read;
        while ((read = stream.Read(buffer)) > 0)
            all.AddRange(buffer.AsSpan(0, read * stream.Info.Channels));
        return [.. all];
    }

    private static bool IsPointer(byte[] bytes) => bytes.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8);

    private static Dictionary<string, JsonElement> LoadCases()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "vorbis", "source.json")))
        );
        return document
            .RootElement.GetProperty("cases")
            .EnumerateObject()
            .ToDictionary(c => c.Name, c => c.Value.Clone(), StringComparer.Ordinal);
    }
}
