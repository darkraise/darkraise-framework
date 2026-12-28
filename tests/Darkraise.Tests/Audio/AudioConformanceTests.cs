using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Audio;

/// <summary>
/// The files of <c>tools/conformance/audio_generate.py</c> and <c>aac_generate.py</c> sound as the reference decoders have them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class AudioConformanceTests
{
    // A packet of any codec, and what an encoder puts before the sound.
    private const int MostMore = 2400;

    [Theory]
    [InlineData("audio", 38)]
    [InlineData("aac", 25)]
    public void Files_sound_as_the_reference_decoders_have_them(string corpus, int expected)
    {
        using ZipArchive archive = OpenCorpus(corpus);
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonProperty one in ReadCases(archive))
        {
            count++;
            if (Compare(archive, one) is { } fault)
                wrong.Add($"{one.Name}: {fault}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Equal(expected, count);
    }

    [Theory]
    [InlineData("audio")]
    [InlineData("aac")]
    public void After_a_seek_the_same_is_heard(string corpus)
    {
        const int Length = 1000;
        using ZipArchive archive = OpenCorpus(corpus);
        var wrong = new List<string>();
        foreach (JsonProperty one in ReadCases(archive))
        {
            using AudioStream stream = Open(archive, one.Name);
            float[] all = ReadAll(stream);
            int channels = stream.Info.Channels,
                frames = all.Length / channels;
            string codec = Path.GetFileName(one.Name).Split('-', '.')[0];
            foreach (int frame in (int[])[frames / 2, frames - 2 * Length, 0, frames / 3])
            {
                stream.Seek(frame);
                float[] part = ReadAll(stream, Length * channels);
                // Opus remembers more than it is worth decoding again. High efficiency AAC adds noise that never begins anew, unless a
                // seek goes back to the start of the file, which it does within the first second.
                bool isNoisy = codec is "he" or "ps" && frame > stream.Info.SampleRate * 3 / 2;
                double apart = isNoisy
                    ? NoiseOf(part, all, frame * channels)
                    : Apart(part, all, frame, channels, SlackOf(one.Name));
                if (
                    stream.Position != frame + Length
                    || apart
                        > (
                            isNoisy ? 0.05
                            : codec == "opus" ? 0.01
                            : 0
                        )
                )
                    wrong.Add($"{one.Name}: at {frame} it is {apart} apart, and then at {stream.Position}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    private static string? Compare(ZipArchive archive, JsonProperty one)
    {
        using AudioStream stream = Open(archive, one.Name);
        float[] own = ReadAll(stream);
        if (own.Length != stream.Info.FrameCount * stream.Info.Channels)
            return $"has {own.Length / stream.Info.Channels} frames and tells {stream.Info.FrameCount}";
        if (one.Value.TryGetProperty("sha256", out JsonElement hash))
            return hash.GetString() == HashOf(own) ? null : "has other samples";
        if (one.Value.TryGetProperty("reference", out JsonElement reference))
            return Tell(
                // The references have whole numbers, which hold nothing louder.
                [.. own.Select(sample => Math.Clamp(sample, -1, 1))],
                Decode(archive, reference.GetString()!),
                one.Value.GetProperty("tolerance").GetDouble(),
                !one.Value.TryGetProperty("isWhole", out JsonElement isWhole) || isWhole.GetBoolean(),
                stream.Info.Channels,
                0
            );
        float[] parts = [.. one.Value.GetProperty("of").EnumerateArray().SelectMany(of => Decode(archive, of.GetString()!))];
        return Tell(own, parts, 0, one.Value.GetProperty("isWhole").GetBoolean(), stream.Info.Channels, SlackOf(one.Name));
    }

    private static string? Tell(float[] own, float[] expected, double close, bool isWhole, int channels, int slack)
    {
        if (isWhole ? own.Length != expected.Length : Math.Abs(own.Length - expected.Length) > MostMore)
            return $"has {own.Length} samples and not {expected.Length}";
        int length = Math.Min(own.Length, expected.Length) - 2 * slack * channels;
        double apart = Apart(own.AsSpan(slack * channels, length), expected, slack, channels, slack);
        return apart > close ? $"is {apart} apart" : null;
    }

    // Matroska tells times in whole thousandths of a second, so that the sound may begin a little beside.
    private static int SlackOf(string name) => Path.GetExtension(name) is ".mkv" or ".webm" ? 48 : 0;

    // How far the samples are from others at a place, or at the best one near it.
    private static double Apart(ReadOnlySpan<float> own, ReadOnlySpan<float> others, int frame, int channels, int slack)
    {
        double best = double.PositiveInfinity;
        for (int at = Math.Max(frame - slack, 0) * channels; at <= (frame + slack) * channels; at += channels)
        {
            if (at + own.Length > others.Length)
                break;
            double most = 0;
            for (int i = 0; i < own.Length && most < best; i++)
                most = Math.Max(most, Math.Abs((double)own[i] - others[at + i]));
            best = Math.Min(best, most);
        }

        return best;
    }

    // How loud the difference is against the sound.
    private static double NoiseOf(float[] own, float[] others, int from)
    {
        double sound = 0,
            difference = 0;
        for (int i = 0; i < own.Length; i++)
        {
            sound += (double)others[from + i] * others[from + i];
            difference += Math.Pow((double)own[i] - others[from + i], 2);
        }

        return Math.Sqrt(difference / sound);
    }

    private static string HashOf(float[] samples)
    {
        const int SampleBytes = 3,
            Most = 1 << 23;
        byte[] bytes = new byte[samples.Length * SampleBytes];
        for (int i = 0; i < samples.Length; i++)
        {
            int value = (int)(samples[i] * Most);
            (bytes[i * SampleBytes], bytes[i * SampleBytes + 1], bytes[i * SampleBytes + 2]) = (
                (byte)value,
                (byte)(value >> 8),
                (byte)(value >> 16)
            );
        }

        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static float[] Decode(ZipArchive archive, string name)
    {
        using AudioStream stream = Open(archive, name);
        return ReadAll(stream);
    }

    private static float[] ReadAll(AudioStream stream, int most = int.MaxValue)
    {
        var all = new List<float>();
        // Pieces of a length that goes with no packet.
        float[] buffer = new float[997 * stream.Info.Channels];
        while (
            all.Count < most && stream.Read(buffer.AsSpan(0, Math.Min(buffer.Length, most - all.Count))) is var read && read > 0
        )
            all.AddRange(buffer.AsSpan(0, read * stream.Info.Channels));
        return [.. all];
    }

    private static AudioStream Open(ZipArchive archive, string name) =>
        AudioDecoderRegistry
            .CreateDefault()
            .WithAac()
            .Open(ByteSource.FromMemory(Unpack(archive, name)), Path.GetExtension(name));

    private static JsonProperty[] ReadCases(ZipArchive archive) =>
        [.. JsonDocument.Parse(Unpack(archive, "cases.json")).RootElement.EnumerateObject()];

    private static byte[] Unpack(ZipArchive archive, string name)
    {
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static ZipArchive OpenCorpus(string corpus)
    {
        string archive = $"cases/{corpus}.zip";
        CorpusGate.SkipOrFail("conformance." + corpus, PathOf, archive);
        return ZipFile.OpenRead(PathOf(archive));

        string PathOf(string relative) => VerificationAssets.Path(Path.Combine("conformance", corpus, relative));
    }
}
