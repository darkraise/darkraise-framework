using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class EncodeConformanceTests
{
    private const string Format = "jpeg-encode";

    private static readonly ConformanceGates Gates = ConformanceGates.Parse(
        Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES")
    );
    private static readonly Lazy<VerificationAssets> Assets = new(VerificationAssets.Locate);
    private static readonly Lazy<string> FormatDirectory = new(() =>
        VerificationAssets.Path(Path.Combine("conformance", Format))
    );
    private static readonly Lazy<EncodeConformanceManifest> Manifest = new(() =>
        EncodeConformanceManifest.Load(FormatDirectory.Value)
    );
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();
    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        Manifest.Value.Cases.Select(c => new TheoryDataRow<string>(c.Id) { TestDisplayName = $"{Format}/{c.Id}" });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Encodes_byte_identical(string id)
    {
        var row = Manifest.Value.Cases.First(c => c.Id == id);
        var gate = Assets.Value.Register.ById($"conformance.{Format}").Gate;
        var blocks = row.Metadata;
        string?[] metadataFiles = [blocks?.Exif, blocks?.Xmp, blocks?.Icc, blocks?.Iptc];
        if (PreCheck(gate, [row.Source, row.Expected, .. metadataFiles.OfType<string>()]) is { } verdict)
        {
            if (verdict is ConformanceVerdict.Skip skip)
                Assert.Skip(skip.Reason);
            Assert.Fail(((ConformanceVerdict.Fail)verdict).Message);
        }

        using var source = ReadSource(Path.Combine(FormatDirectory.Value, row.Source), row.Orientation);
        var options = new JpegEncoderOptions
        {
            Quality = row.Quality,
            Subsampling = row.Subsampling switch
            {
                "4:4:4" => ChromaSubsampling.Y444,
                "4:2:2" => ChromaSubsampling.Y422,
                _ => ChromaSubsampling.Y420,
            },
            OptimizeHuffman = row.Mode == "optimized",
            Progressive = row.Mode == "progressive",
            Metadata = blocks is null
                ? null
                : new ImageMetadata(
                    IccProfile: ReadBlock(blocks.Icc),
                    Exif: ReadBlock(blocks.Exif),
                    Xmp: ReadBlock(blocks.Xmp),
                    Iptc: ReadBlock(blocks.Iptc)
                ),
        };
        using var output = new MemoryStream();
        Registry.Encode("jpeg", [new EncodeFrame(source)], output, options);

        byte[] actual = output.ToArray();
        byte[] expected = File.ReadAllBytes(Path.Combine(FormatDirectory.Value, row.Expected));
        int length = Math.Min(actual.Length, expected.Length);
        int offset = actual.AsSpan(0, length).CommonPrefixLength(expected.AsSpan(0, length));
        if (offset < length || actual.Length != expected.Length)
            Assert.Fail(
                $"{row.Id}: the encode is {actual.Length} bytes, the reference {expected.Length}; they first differ at offset {offset}"
            );
    }

    // ConformanceRunner.Evaluate's gate and file checks: an unselected gate skips, a missing or unfetched file skips
    // when no gate is selected and fails when one is.
    private static ConformanceVerdict? PreCheck(AssetGate gate, string[] files)
    {
        if (Gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (Gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        foreach (string file in files)
        {
            string path = Path.Combine(FormatDirectory.Value, file);
            if (!File.Exists(path))
                return Gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"corpus not generated: {file}")
                    : new ConformanceVerdict.Skip($"corpus not generated: {file}");
            if (IsPointer(path))
                return Gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"LFS object missing: {file}")
                    : new ConformanceVerdict.Skip($"LFS object not fetched: {file}");
        }
        return null;
    }

    private static byte[]? ReadBlock(string? file) =>
        file is null ? null : File.ReadAllBytes(Path.Combine(FormatDirectory.Value, file));

    private static bool IsPointer(string path)
    {
        using var stream = File.OpenRead(path);
        var prefix = new byte[PointerPrefix.Length];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        return read == prefix.Length && prefix.AsSpan().SequenceEqual(PointerPrefix);
    }

    private static EnginePixelBuffer ReadSource(string path, int orientation)
    {
        var pam = PamFile.Read(path, out string tuple);
        var format = tuple == "GRAYSCALE" ? PixelFormat.Gray8 : PixelFormat.Rgb8;
        var buffer = EnginePixelBuffer.Allocate(pam.Width, pam.Height, format);
        buffer.Orientation = orientation;
        for (int y = 0; y < pam.Height; y++)
        {
            Span<byte> line = buffer.GetRow(0, y);
            for (int x = 0; x < pam.Width; x++)
            for (int c = 0; c < pam.Channels; c++)
                line[(x * pam.Channels) + c] = (byte)pam.SampleAt(x, y, c);
        }
        return buffer;
    }
}
