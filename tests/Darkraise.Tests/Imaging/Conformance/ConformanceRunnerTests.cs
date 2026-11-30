using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

public sealed class ConformanceRunnerTests : IDisposable
{
    private const string Pending = "docs/dforge/registers/x.md#5";
    private const string Pointer = "version https://git-lfs.github.com/spec/v1\n";

    // 2x2 RGBA8: pixel (0, 1) has alpha 0 under a non-zero colour; pixel (1, 0) channel 2 is below 255.
    private static readonly int[] Rgba8 = [10, 20, 30, 255, 40, 50, 60, 128, 70, 80, 90, 0, 200, 210, 220, 255];
    private static readonly int OffExpected = Rgba8[6] * 257 + 1;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"conformance_{Guid.NewGuid():N}");
    private readonly ToleranceTable _tolerances;
    private readonly CodecRegistry _default = CodecRegistry.CreateDefault();

    public ConformanceRunnerTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "cases"));
        Directory.CreateDirectory(Path.Combine(_dir, "references"));
        File.WriteAllBytes(Path.Combine(_dir, "cases", "ok.png"), PngFixture.Encode(2, 2, 8, 6, false, Rgba8));
        WritePam("ok.pam", 2, 2, Wide(Rgba8));
        var off = Wide(Rgba8);
        off[6] = OffExpected;
        WritePam("off.pam", 2, 2, off);
        var colour = Wide(Rgba8);
        colour[8] += 1;
        WritePam("colour.pam", 2, 2, colour);
        WritePam("small.pam", 1, 1, Wide(Rgba8[..4]));
        var ok = File.ReadAllBytes(Path.Combine(_dir, "references", "ok.pam"));
        File.WriteAllBytes(Path.Combine(_dir, "references", "trunc.pam"), ok[..^1]);
        File.WriteAllText(Path.Combine(_dir, "cases", "ptr.png"), Pointer);
        File.WriteAllText(Path.Combine(_dir, "references", "ptr.pam"), Pointer);

        var tolerancePath = Path.Combine(_dir, "tolerances.json");
        File.WriteAllText(
            tolerancePath,
            """
            {
              "schemaVersion": 1,
              "rows": [
                { "id": "conformance/t0", "depth": 16, "basis": "native", "maxPerChannelDelta": 0, "meanDelta": 0 },
                { "id": "conformance/t1", "depth": 16, "basis": "native", "maxPerChannelDelta": 1 }
              ]
            }
            """
        );
        _tolerances = ToleranceTable.Load(tolerancePath);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static int[] Wide(int[] samples) => [.. samples.Select(v => v * 257)];

    private void WritePam(string name, int width, int height, int[] samples)
    {
        var header = Encoding.ASCII.GetBytes(
            $"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH 4\nMAXVAL 65535\nTUPLTYPE RGB_ALPHA\nENDHDR\n"
        );
        var body = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            body[2 * i] = (byte)(samples[i] >> 8);
            body[2 * i + 1] = (byte)samples[i];
        }
        File.WriteAllBytes(Path.Combine(_dir, "references", name), [.. header, .. body]);
    }

    private static ConformanceCase Decode(
        string reference = "references/ok.pam",
        string input = "cases/ok.png",
        string tolerance = "conformance/t0",
        string? pending = null
    ) => new("ok", input, "0", "decode", reference, null, pending, tolerance);

    private static ConformanceCase Refuse(string? pending = null) =>
        new("ok", "cases/ok.png", "0", "refuse", null, "libpng refused", pending, "conformance/t0");

    private ConformanceVerdict Run(
        ConformanceCase row,
        CodecRegistry? registry = null,
        AssetGate gate = AssetGate.Commit,
        ConformanceGates? gates = null
    ) => ConformanceRunner.Evaluate(registry ?? _default, row, _dir, _tolerances, gate, gates ?? ConformanceGates.Parse(null));

    private static CodecRegistry Throwing(Exception exception) =>
        new CodecRegistryBuilder().Add(new ThrowingCodec(exception)).Build();

    private static CodecRegistry Malformed() => Throwing(new MalformedFileException("bad chunk"));

    // The registry must see this exact runtime type from a codec to wrap it as a CodecFaultException.
#pragma warning disable CA2201
    private static CodecRegistry Crashing() => Throwing(new IndexOutOfRangeException("crash"));
#pragma warning restore CA2201

    private static CodecRegistry Io() => Throwing(new IOException("disk"));

    [Fact]
    public void Decode_row_matches_bit_exact()
    {
        Assert.IsType<ConformanceVerdict.Pass>(Run(Decode()));
        Assert.Equal(
            new ConformanceVerdict.Fail(
                $"sample differs at (1, 0) channel 2: {Rgba8[6] * 257} vs {OffExpected}; max delta 1, mean delta 0.0625"
            ),
            Run(Decode("references/off.pam"))
        );
        Assert.IsType<ConformanceVerdict.Pass>(Run(Decode("references/off.pam", tolerance: "conformance/t1")));
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(), Malformed()));
    }

    [Fact]
    public void Reference_pointer_is_checked_too()
    {
        Assert.Equal(
            new ConformanceVerdict.Fail("LFS object missing: references/ptr.pam"),
            Run(Decode("references/ptr.pam"), gates: ConformanceGates.Parse("commit"))
        );
        Assert.Equal(
            new ConformanceVerdict.Skip("LFS object not fetched: references/ptr.pam"),
            Run(Decode("references/ptr.pam"), gates: ConformanceGates.Parse(null))
        );
    }

    [Fact]
    public void Colour_under_zero_alpha_is_compared()
    {
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode("references/colour.pam")));
    }

    [Fact]
    public void Size_mismatch_names_both_sizes()
    {
        Assert.Equal(
            new ConformanceVerdict.Fail("size 2x2 differs from the reference's 1x1"),
            Run(Decode("references/small.pam"))
        );
    }

    [Fact]
    public void Missing_tolerance_row_fails()
    {
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(tolerance: "conformance/none")));
    }

    [Fact]
    public void Refuse_row_passes_only_on_a_typed_refusal()
    {
        Assert.IsType<ConformanceVerdict.Pass>(Run(Refuse(), Malformed()));
        Assert.Equal(new ConformanceVerdict.Fail("decoded where the reference refused: libpng refused"), Run(Refuse()));
        Assert.Contains(
            nameof(CodecFaultException),
            Assert.IsType<ConformanceVerdict.Fail>(Run(Refuse(), Crashing())).Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            nameof(IOException),
            Assert.IsType<ConformanceVerdict.Fail>(Run(Refuse(), Io())).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Gates_select_and_fail_pointers()
    {
        var ptr = Decode("references/ptr.pam", "cases/ptr.png");
        var commit = ConformanceGates.Parse("commit");
        Assert.Equal(new ConformanceVerdict.Fail("LFS object missing: cases/ptr.png"), Run(ptr, gates: commit));
        Assert.Equal(new ConformanceVerdict.Skip("gate nightly not selected"), Run(ptr, gate: AssetGate.Nightly, gates: commit));

        var typo = ConformanceGates.Parse("comit");
        Assert.Equal(new ConformanceGates.Unknown("comit"), typo);
        var unknown = new ConformanceVerdict.Fail("unknown gate comit in DARKRAISE_CONFORMANCE_GATES");
        Assert.Equal(unknown, Run(ptr, gates: typo));
        Assert.Equal(unknown, Run(Decode(), gates: typo));
        Assert.Equal(unknown, Run(Refuse(), gate: AssetGate.Milestone, gates: typo));

        Assert.Equal(new ConformanceGates.Unknown(""), ConformanceGates.Parse("commit,"));
        var only = Assert.IsType<ConformanceGates.Only>(ConformanceGates.Parse(" nightly , commit"));
        Assert.Equal(new[] { AssetGate.Commit, AssetGate.Nightly }, only.Gates.Order());
    }

    [Fact]
    public void No_gate_skips_pointers()
    {
        foreach (var value in new string?[] { null, "", "  " })
            Assert.IsType<ConformanceGates.All>(ConformanceGates.Parse(value));
        Assert.Equal(
            new ConformanceVerdict.Skip("LFS object not fetched: cases/ptr.png"),
            Run(Decode("references/ptr.pam", "cases/ptr.png"), gate: AssetGate.Milestone)
        );
    }

    [Fact]
    public void Pending_rows()
    {
        var matching = Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(pending: Pending)));
        Assert.StartsWith("ok now matches the reference", matching.Message);
        Assert.Contains(Pending, matching.Message);

        var off = Assert.IsType<ConformanceVerdict.Skip>(Run(Decode("references/off.pam", pending: Pending)));
        Assert.StartsWith($"pending {Pending}: sample differs at (1, 0) channel 2", off.Reason);

        Assert.IsType<ConformanceVerdict.Skip>(Run(Refuse(Pending)));
        var refused = Assert.IsType<ConformanceVerdict.Skip>(Run(Decode(pending: Pending), Malformed()));
        Assert.StartsWith($"pending {Pending}:", refused.Reason);
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(pending: Pending), Crashing()));
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(pending: Pending), Io()));
        Assert.IsType<ConformanceVerdict.Fail>(Run(Decode("references/trunc.pam", pending: Pending)));
    }

    [Fact]
    public void Manifest_loads_cases_with_the_tolerance_id()
    {
        var path = Path.Combine(_dir, "manifest.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "format": "png",
              "toleranceId": "conformance/png",
              "reference": { "library": "libpng", "version": "1.6.43", "compiler": "gcc 13", "os": "ubuntu", "canonical": "rgba16" },
              "cases": [
                { "id": "a", "input": "cases/a.png", "sha256": "aa", "outcome": "decode", "reference": "references/a.pam" },
                { "id": "b", "input": "cases/b.png", "sha256": "bb", "outcome": "refuse", "referenceMessage": "bad", "pending": "docs/dforge/registers/x.md#2" }
              ]
            }
            """
        );
        var manifest = ConformanceManifest.Load(path);
        Assert.Equal(1, manifest.SchemaVersion);
        Assert.Equal("png", manifest.Format);
        Assert.Equal("libpng", manifest.Reference.Library);
        Assert.Equal(
            new[]
            {
                new ConformanceCase("a", "cases/a.png", "aa", "decode", "references/a.pam", null, null, "conformance/png"),
                new ConformanceCase(
                    "b",
                    "cases/b.png",
                    "bb",
                    "refuse",
                    null,
                    "bad",
                    "docs/dforge/registers/x.md#2",
                    "conformance/png"
                ),
            },
            manifest.Cases
        );
    }

    private sealed class ThrowingCodec(Exception exception) : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new("stub", "Stub", ["image/x-stub"], [".stub"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => true;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw exception;

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw exception;

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }
}
