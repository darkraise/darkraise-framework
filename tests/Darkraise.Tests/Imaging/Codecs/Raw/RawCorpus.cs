using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// One stage file of conformance/raw-dng: a header line "U16|F32 width height channels", then little-endian samples.
internal sealed record RawStage(int Width, int Height, int Channels, bool IsFloat, byte[] Data)
{
    public ReadOnlySpan<ushort> Integers => MemoryMarshal.Cast<byte, ushort>(Data);

    public ReadOnlySpan<float> Floats => MemoryMarshal.Cast<byte, float>(Data);

    public static RawStage Read(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        int end = Array.IndexOf(file, (byte)'\n');
        string[] head = Encoding.ASCII.GetString(file, 0, end).Split(' ');
        return new RawStage(Number(head[1]), Number(head[2]), Number(head[3]), head[0] == "F32", file[(end + 1)..]);
    }

    private static int Number(string text) => int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}

// One reference of a case: which stage, its file, the largest difference allowed, and the demosaic method and gains.
internal sealed record RawReference(string Stage, string File, double Tolerance, string? Method, string? Gains)
{
    public RawStage Read() => RawStage.Read(VerificationAssets.Path(RawCorpusCase.Root + File));
}

// The cases of conformance/raw-dng, and enough of a case's own directory to test a part without the DNG reader.
internal sealed class RawCorpusCase
{
    internal const string Root = "conformance/raw-dng/";
    private static readonly Lazy<Dictionary<string, RawCorpusCase>> s_cases = new(Load);

    private RawCorpusCase(string id, string file, bool refuse, IReadOnlyList<RawReference> references)
    {
        Id = id;
        FilePath = VerificationAssets.Path(Root + file);
        Refuse = refuse;
        References = references;
    }

    public string Id { get; }

    public string FilePath { get; }

    public bool Refuse { get; }

    public IReadOnlyList<RawReference> References { get; }

    public static IEnumerable<RawCorpusCase> All => s_cases.Value.Values;

    public static RawCorpusCase Get(string id) => s_cases.Value[id];

    public RawStage Read(string stage) => References.First(reference => reference.Stage == stage).Read();

    // The raw directory: the first one, or its first SubIFD when the first is a preview.
    public (TiffReader Reader, TiffIfd Ifd) OpenDirectory()
    {
        IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(FilePath));
        TiffReader reader = TiffReader.Open(source, 0, new ContainerLimits(16, 64, 1 << 28, 1 << 28), TiffHeaderRules.Tiff);
        TiffIfd first = reader.ReadChain()[0];
        return (reader, first.Find(330) is { } children ? reader.ReadSubIfds(children)[0] : first);
    }

    public ulong[] Values(ushort tag)
    {
        (TiffReader reader, TiffIfd ifd) = OpenDirectory();
        return ifd.Find(tag) is { } entry ? reader.ReadUInt64s(entry) : [];
    }

    public byte[] Bytes(ushort tag)
    {
        (TiffReader reader, TiffIfd ifd) = OpenDirectory();
        return ifd.Find(tag) is { } entry ? reader.ReadBytes(entry) : [];
    }

    // The stored samples of a one-strip, uncompressed, little-endian case. Every levels-, opcode- and demosaic- case is
    // one: of 16-bit integers, or of 32-bit floats when its reference comes from the float path.
    public ushort[] StoredSamples() => Stored<ushort>(16);

    public float[] StoredFloats() => Stored<float>(32);

    private T[] Stored<T>(ulong depth)
        where T : unmanaged
    {
        Assert.Equal((ulong)1, Assert.Single(Values(259)));
        Assert.All(Values(258), bits => Assert.Equal(depth, bits));
        Assert.Equal(depth == 32, Values(339) is [3, ..]);
        int offset = (int)Assert.Single(Values(273));
        int count = (int)Assert.Single(Values(279));
        return MemoryMarshal.Cast<byte, T>(File.ReadAllBytes(FilePath).AsSpan(offset, count)).ToArray();
    }

    public static RawDecodeContext Context(int workers = 1) => new(DecodeLimits.Default, workers, CancellationToken.None);

    public override string ToString() => Id;

    private static Dictionary<string, RawCorpusCase> Load()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(VerificationAssets.Path(Root + "cases.json")));
        var cases = new Dictionary<string, RawCorpusCase>(StringComparer.Ordinal);
        foreach (JsonElement entry in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            RawReference[] references =
            [
                .. entry
                    .GetProperty("stages")
                    .EnumerateArray()
                    .Select(stage => new RawReference(
                        stage.GetProperty("stage").GetString()!,
                        stage.GetProperty("file").GetString()!,
                        stage.GetProperty("tolerance").GetDouble(),
                        stage.TryGetProperty("method", out JsonElement method) ? method.GetString() : null,
                        stage.TryGetProperty("gains", out JsonElement gains) ? gains.GetString() : null
                    )),
            ];
            string id = entry.GetProperty("id").GetString()!;
            cases.Add(
                id,
                new RawCorpusCase(id, entry.GetProperty("file").GetString()!, entry.TryGetProperty("outcome", out _), references)
            );
        }

        return cases;
    }
}
