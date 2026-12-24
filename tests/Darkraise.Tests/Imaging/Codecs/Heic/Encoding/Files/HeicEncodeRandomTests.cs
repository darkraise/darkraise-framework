using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;

// The pictures and streams "heic_encode_generate.py --random N --keep DIR" leaves, whose names hold the seed, index, size,
// depth, chroma format, QP and setting: random-1-198-126x112-8-420-q28-slow.
public sealed class HeicEncodeRandomTests
{
    private const string Variable = "DARKRAISE_HEIC_ENCODE_CASES";

    [Fact]
    public void Random_pictures_give_Kvazaars_slices()
    {
        string? folder = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(folder))
            Assert.Skip($"{Variable} names no folder of random cases.");
        string[] pictures = Directory.GetFiles(folder, "random-*.yuv");
        Assert.NotEmpty(pictures);

        var wrong = new List<string>();
        foreach (string path in pictures)
        {
            byte[] stream = File.ReadAllBytes(Path.ChangeExtension(path, ".hevc"));
            (HevcEncoderInput input, HevcEncoderSettings settings) = Read(path);
            byte[] end = [0, 0, 1, .. HevcPictureEncoder.Encode(input, settings, CancellationToken.None).Slice];
            if (!stream.AsSpan().EndsWith(end))
                wrong.Add(Path.GetFileNameWithoutExtension(path));
        }

        Assert.Empty(wrong);
        TestContext.Current.TestOutputHelper?.WriteLine($"{pictures.Length} random pictures give Kvazaar's slices.");
    }

    private static (HevcEncoderInput Input, HevcEncoderSettings Settings) Read(string path)
    {
        string[] parts = Path.GetFileNameWithoutExtension(path).Split('-');
        int[] size = [.. parts[3].Split('x').Select(Number)];
        int depth = Number(parts[4]);
        int luma = size[0] * size[1];
        byte[] bytes = File.ReadAllBytes(path);
        ushort[] samples = depth == 8 ? [.. bytes.Select(b => (ushort)b)] : MemoryMarshal.Cast<byte, ushort>(bytes).ToArray();
        bool hasChroma = parts[5] == "420";
        HevcEncoderInput input = HevcEncoderInput.Whole(
            size[0],
            size[1],
            samples[..luma],
            hasChroma ? samples[luma..(luma * 5 / 4)] : null,
            hasChroma ? samples[(luma * 5 / 4)..] : null
        );
        HevcSearchEffort effort = parts[7] == "fast" ? HevcSearchEffort.Fast : HevcSearchEffort.Slow;
        return (input, new HevcEncoderSettings(depth, Number(parts[6][1..]), effort));
    }

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
}
