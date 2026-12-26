using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A5 and R2: damaged files fail only with the documented types. AvifConformanceTests holds every malformed and
// unsupported corpus case to its expected type; these rows damage valid commit cases, which reach the container, the
// shared layer and each AV1 stage: 32 truncations spread over each file and 96 seeded byte changes, each decoded through
// Identify and every frame.
public sealed class AvifMalformedTests
{
    public static TheoryData<string> CaseIds() =>
        [
            "gen-intra-d8",
            "gen-grain-d10",
            "gen-superres-d12",
            "gen-palette-d8",
            "gen-intrabc-d8",
            "gen-tiles-d10",
            "gen-grid-alpha",
            "gen-iden-irot",
            "gen-clap-irot-imir",
            "gen-sequence-intra-alpha",
        ];

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Truncations_fail_only_as_documented(string caseId)
    {
        byte[] file = File(caseId);
        var faults = new List<string>();
        for (int k = 0; k < 32; k++)
        {
            int length = (int)((long)file.Length * k / 32);
            Check(file[..length], $"truncated to {length}", faults);
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Byte_changes_fail_only_as_documented(string caseId)
    {
        byte[] file = File(caseId);
        var random = new Random(caseId.Length * 7919 + file.Length);
        var faults = new List<string>();
        for (int k = 0; k < 96; k++)
        {
            byte[] damaged = (byte[])file.Clone();
            int at = random.Next(damaged.Length);
            byte value = (byte)random.Next(256);
            damaged[at] = value;
            Check(damaged, $"byte {at} set to {value}", faults);
        }
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    private static void Check(byte[] file, string damage, List<string> faults)
    {
        var codec = new AvifCodec();
        try
        {
            using IByteSource source = ByteSource.FromMemory(file);
            DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 4_194_304, MaxDecompressedBytes = 268_435_456 };
            codec.Identify(source, limits, CancellationToken.None);
            codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, new NullFrames(), CancellationToken.None);
        }
        catch (Exception e)
            when (e is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException
                && e is not CodecFaultException
            ) { }
        catch (Exception e)
        {
            faults.Add($"{damage}: {e.GetType().FullName}: {e.Message}\n{e.StackTrace}");
        }
    }

    private static byte[] File(string caseId)
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == caseId);
        byte[] file = System.IO.File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the avif-decode cases are not fetched from Git LFS");
        return file;
    }

    private sealed class NullFrames : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new BufferSink();
    }
}
