using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Png;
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

    private void WritePam(
        string name,
        int width,
        int height,
        int[] samples,
        string tuple = "RGB_ALPHA",
        int depth = 4,
        int maxval = 65535
    )
    {
        var header = Encoding.ASCII.GetBytes(
            $"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {depth}\nMAXVAL {maxval}\nTUPLTYPE {tuple}\nENDHDR\n"
        );
        byte[] body = maxval > 255 ? new byte[samples.Length * 2] : [.. samples.Select(v => (byte)v)];
        if (maxval > 255)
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
    public void A_row_with_a_reference_hash_checks_both_files_against_the_manifest()
    {
        string Hash(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(_dir, file))));
        string input = Hash("cases/ok.png"),
            reference = Hash("references/ok.pam");

        Assert.IsType<ConformanceVerdict.Pass>(Run(Decode() with { Sha256 = input, ReferenceSha256 = reference }));
        var staleReference = Assert.IsType<ConformanceVerdict.Fail>(
            Run(Decode() with { Sha256 = input, ReferenceSha256 = Hash("references/off.pam") })
        );
        Assert.Contains("references/ok.pam does not match its manifest hash", staleReference.Message, StringComparison.Ordinal);
        var staleInput = Assert.IsType<ConformanceVerdict.Fail>(
            Run(Decode() with { Sha256 = reference, ReferenceSha256 = reference })
        );
        Assert.Contains("cases/ok.png does not match its manifest hash", staleInput.Message, StringComparison.Ordinal);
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

    // A two-frame APNG of the Rgba8 image, delays 10 ms and 20 ms, and its two references.
    private ConformanceCase Frames(int[]? second = null)
    {
        byte[] rows = PngStreamBuilder.Rows([.. Rgba8.Select(v => (byte)v)], 8);
        byte[] secondRows = PngStreamBuilder.Rows([.. (second ?? Rgba8).Select(v => (byte)v)], 8);
        File.WriteAllBytes(
            Path.Combine(_dir, "cases", "anim.png"),
            new PngStreamBuilder()
                .Ihdr(2, 2, 8, PngColorType.Rgba)
                .Actl(2)
                .Fctl(2, 2, delayNum: 1, delayDen: 100)
                .Idat(rows)
                .Fctl(2, 2, delayNum: 2, delayDen: 100)
                .Fdat(secondRows)
                .Iend()
                .Build()
        );
        WritePam("ok-0.pam", 2, 2, Wide(Rgba8));
        WritePam("ok-1.pam", 2, 2, Wide(second ?? Rgba8));
        return Decode(input: "cases/anim.png") with
        {
            Reference = null,
            Frames = ["references/ok-0.pam", "references/ok-1.pam"],
            LoopCount = 0,
            DelayTicks = [100000, 200000],
        };
    }

    [Fact]
    public void Frames_row_compares_every_frame()
    {
        var row = Frames();
        Assert.Equal(new ConformanceVerdict.Pass(), Run(row));

        var off = Wide(Rgba8);
        off[6] = OffExpected;
        WritePam("ok-1.pam", 2, 2, off);
        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(row));
        Assert.StartsWith("frame 1: sample differs at (1, 0) channel 2", fail.Message);
    }

    [Theory]
    [InlineData("frame count", "decoded 2 frames where the reference has 1")]
    [InlineData("loop count", "loop count 0 differs from the reference's 3")]
    [InlineData("delays", "delays [100000, 200000] differ from the reference's [100000, 300000]")]
    [InlineData("warnings", "warnings [] differ from the expected [png.animation-ignored]")]
    public void Frames_row_fails_on_each_field(string field, string message)
    {
        var row = Frames();
        row = field switch
        {
            "frame count" => row with { Frames = [row.Frames![0]] },
            "loop count" => row with { LoopCount = 3 },
            "delays" => row with { DelayTicks = [100000, 300000] },
            _ => row with { Warnings = ["png.animation-ignored"] },
        };

        Assert.Equal(new ConformanceVerdict.Fail(message), Run(row));
    }

    [Fact]
    public void Frames_row_fails_when_DecodeFrames_disagrees_with_Identify()
    {
        var registry = new CodecRegistryBuilder().Add(new FrameCountLyingCodec()).Build();

        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(Frames(), registry));

        Assert.StartsWith("DecodeFrames reports 3 frames", fail.Message);
    }

    [Fact]
    public void Still_row_fails_when_Decode_disagrees_with_Identify()
    {
        var registry = new CodecRegistryBuilder().Add(new FrameCountLyingCodec(Lie.Decode)).Build();

        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(), registry));

        Assert.StartsWith("Decode reports ", fail.Message);
    }

    [Fact]
    public void Still_row_fails_when_DecodeFrames_disagrees_with_Identify()
    {
        var registry = new CodecRegistryBuilder().Add(new FrameCountLyingCodec(Lie.DecodeFrames)).Build();

        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(Decode(), registry));

        Assert.StartsWith("DecodeFrames reports ", fail.Message);
    }

    [Fact]
    public void Frames_row_fails_when_Decode_of_a_frame_disagrees_with_Identify()
    {
        var registry = new CodecRegistryBuilder().Add(new FrameCountLyingCodec(Lie.Decode)).Build();

        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(Frames(), registry));

        Assert.StartsWith("Decode of frame 0 reports ", fail.Message);
    }

    [Fact]
    public void Frames_row_fails_when_Decode_ignores_the_frame_index()
    {
        // Pixel (0, 0) is opaque and the default blend is SOURCE, so frame 1 is delivered as written.
        int[] second = [.. Rgba8];
        second[0] = 11;
        var row = Frames(second);
        Assert.Equal(new ConformanceVerdict.Pass(), Run(row));
        var registry = new CodecRegistryBuilder().Add(new FrameCountLyingCodec(Lie.DecodeIgnoresFrame)).Build();

        var fail = Assert.IsType<ConformanceVerdict.Fail>(Run(row, registry));

        Assert.StartsWith("Decode of frame 1 differs from DecodeFrames' frame 1", fail.Message);
    }

    [Fact]
    public void Frames_pointer_is_checked_too()
    {
        var row = Frames();
        File.WriteAllText(Path.Combine(_dir, "references", "ok-1.pam"), Pointer);

        Assert.Equal(
            new ConformanceVerdict.Fail("LFS object missing: references/ok-1.pam"),
            Run(row, gates: ConformanceGates.Parse("commit"))
        );
        Assert.Equal(new ConformanceVerdict.Skip("LFS object not fetched: references/ok-1.pam"), Run(row));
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
    public void Refuse_row_that_names_its_exception_passes_only_on_that_type()
    {
        ConformanceCase malformed = Refuse() with { Exception = nameof(MalformedFileException) };
        Assert.IsType<ConformanceVerdict.Pass>(Run(malformed, Malformed()));

        var other = Assert.IsType<ConformanceVerdict.Fail>(Run(malformed, Throwing(new UnsupportedFormatException("no"))));
        Assert.Equal(
            "refused with UnsupportedFormatException where the manifest records MalformedFileException: no",
            other.Message
        );
        Assert.IsType<ConformanceVerdict.Fail>(Run(malformed, Throwing(new ImageLimitExceededException("big"))));
    }

    // The registry calls a file no sniff accepts an unknown format; the row names what its extension's decoder says.
    [Fact]
    public void Refuse_row_of_an_unrecognised_file_names_its_decoders_exception()
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "unsigned.stub"), [1, 2, 3, 4, 5, 6, 7, 8]);
        ConformanceCase row = Refuse() with { Input = "cases/unsigned.stub", Exception = nameof(MalformedFileException) };
        static CodecRegistry Unsniffed(Exception exception) =>
            new CodecRegistryBuilder().Add(new ThrowingCodec(exception, sniffs: false)).Build();

        Assert.IsType<ConformanceVerdict.Pass>(Run(row, Unsniffed(new MalformedFileException("no signature"))));

        var other = Assert.IsType<ConformanceVerdict.Fail>(Run(row, Unsniffed(new ImageLimitExceededException("big"))));
        Assert.Equal(
            "refused with ImageLimitExceededException where the manifest records MalformedFileException: big",
            other.Message
        );
        // No decoder has the extension: the registry's own refusal is the one compared.
        File.WriteAllBytes(Path.Combine(_dir, "cases", "unsigned.bin"), [1, 2, 3, 4, 5, 6, 7, 8]);
        var none = Assert.IsType<ConformanceVerdict.Fail>(
            Run(row with { Input = "cases/unsigned.bin" }, Unsniffed(new MalformedFileException("no signature")))
        );
        Assert.StartsWith(
            "refused with UnsupportedFormatException where the manifest records MalformedFileException: ",
            none.Message,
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
    public void Pending_frames_row_skips_on_a_typed_refusal()
    {
        var pending = Frames() with { Pending = Pending };

        var refused = Assert.IsType<ConformanceVerdict.Skip>(Run(pending, Malformed()));
        Assert.StartsWith($"pending {Pending}: refused where the reference decoded: MalformedFileException", refused.Reason);
        Assert.IsType<ConformanceVerdict.Fail>(Run(Frames(), Malformed()));
        Assert.IsType<ConformanceVerdict.Fail>(Run(pending, Crashing()));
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

    [Fact]
    public void Manifest_loads_frames_fields()
    {
        var path = Path.Combine(_dir, "manifest.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "format": "png-apng",
              "toleranceId": "conformance/png",
              "reference": { "library": "libpng-apng", "version": "1.6.48", "compiler": "gcc 14", "os": "debian", "canonical": "rgba16" },
              "cases": [
                { "id": "a", "input": "cases/a.png", "sha256": "aa", "outcome": "decode", "frames": ["references/a-0.pam", "references/a-1.pam"], "loopCount": 3, "delayTicks": [100000, 200000] },
                { "id": "b", "input": "cases/b.png", "sha256": "bb", "outcome": "decode", "reference": "references/b-0.pam", "warnings": ["png.animation-ignored"] }
              ]
            }
            """
        );

        var cases = ConformanceManifest.Load(path).Cases;

        Assert.Null(cases[0].Reference);
        Assert.Equal(["references/a-0.pam", "references/a-1.pam"], cases[0].Frames!);
        Assert.Equal(3, cases[0].LoopCount);
        Assert.Equal([100000L, 200000L], cases[0].DelayTicks!);
        Assert.Null(cases[0].Warnings);
        Assert.Equal("references/b-0.pam", cases[1].Reference);
        Assert.Null(cases[1].Frames);
        Assert.Null(cases[1].LoopCount);
        Assert.Null(cases[1].DelayTicks);
        Assert.Equal(["png.animation-ignored"], cases[1].Warnings!);
    }

    [Fact]
    public void Absent_file_skips_when_gates_unset()
    {
        Assert.Equal(
            new ConformanceVerdict.Skip("corpus not generated: cases/a.jpg"),
            Run(Decode(input: "cases/a.jpg"), gate: AssetGate.Nightly)
        );
        Assert.Equal(
            new ConformanceVerdict.Skip("corpus not generated: references/a.pam"),
            Run(Decode("references/a.pam"), gate: AssetGate.Nightly)
        );
    }

    [Fact]
    public void Absent_file_fails_when_gate_selected()
    {
        Assert.Equal(
            new ConformanceVerdict.Fail("corpus not generated: cases/a.jpg"),
            Run(Decode(input: "cases/a.jpg"), gate: AssetGate.Nightly, gates: ConformanceGates.Parse("nightly"))
        );
    }

    [Fact]
    public void Decode_scale_becomes_TargetSize()
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "scaled.fake"), [1, 2, 3, 4]);
        WritePam("scaled.pam", 5, 3, new int[5 * 3 * 4]);
        var codec = new PixelsCodec(PixelFormat.Rgba16, 17, 9, new byte[8]);
        var row = Decode("references/scaled.pam", "cases/scaled.fake") with { Decode = new ConformanceDecode("1/4") };

        var verdict = Run(row, new CodecRegistryBuilder().Add(codec).Build());

        Assert.Equal(new Darkraise.Imaging.Primitives.SizeI(5, 3), codec.LastRequest?.TargetSize);
        Assert.IsType<ConformanceVerdict.Pass>(verdict);
    }

    [Fact]
    public void Cmyk_reference_compares_stored_values()
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "cmyk.fake"), [1, 2, 3, 4]);
        WritePam("cmyk.pam", 1, 1, [2570, 5140, 7710, 10280], tuple: "CMYK");
        WritePam("cmyk-off.pam", 1, 1, [2571, 5140, 7710, 10280], tuple: "CMYK");
        var registry = new CodecRegistryBuilder().Add(new PixelsCodec(PixelFormat.Cmyk8, 1, 1, [10, 20, 30, 40])).Build();

        Assert.IsType<ConformanceVerdict.Pass>(Run(Decode("references/cmyk.pam", "cases/cmyk.fake"), registry));
        var off = Assert.IsType<ConformanceVerdict.Fail>(Run(Decode("references/cmyk-off.pam", "cases/cmyk.fake"), registry));
        Assert.StartsWith("sample differs at (0, 0) channel 0: 2570 vs 2571", off.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pam_reads_8bit_rgb_and_gray()
    {
        WritePam("rgb8.pam", 2, 1, [1, 2, 3, 4, 5, 6], tuple: "RGB", depth: 3, maxval: 255);
        WritePam("gray8.pam", 2, 1, [7, 8], tuple: "GRAYSCALE", depth: 1, maxval: 255);

        var rgb = PamFile.Read(Path.Combine(_dir, "references", "rgb8.pam"));
        var gray = PamFile.Read(Path.Combine(_dir, "references", "gray8.pam"));

        Assert.Equal((2, 1, 3, BitDepth.Eight), (rgb.Width, rgb.Height, rgb.Channels, rgb.Depth));
        Assert.Equal([1, 2, 3, 4, 5, 6], Enumerable.Range(0, 6).Select(i => rgb.SampleAt(i / 3, 0, i % 3)).ToArray());
        Assert.Equal((2, 1, 1, BitDepth.Eight), (gray.Width, gray.Height, gray.Channels, gray.Depth));
        Assert.Equal([7, 8], new[] { gray.SampleAt(0, 0, 0), gray.SampleAt(1, 0, 0) });
    }

    [Fact]
    public void Pixel_format_is_compared()
    {
        var gray = Assert.IsType<ConformanceVerdict.Fail>(Run(Decode() with { PixelFormat = "Gray8" }));
        Assert.Contains("pixel format: expected Gray8, decoded Rgba8", gray.Message, StringComparison.Ordinal);

        Assert.Equal(new ConformanceVerdict.Pass(), Run(Decode() with { PixelFormat = "Rgba8" }));
        Assert.Equal(new ConformanceVerdict.Pass(), Run(Decode()));
    }

    [Fact]
    public void Pixel_format_is_compared_on_a_frames_row()
    {
        var registry = new CodecRegistryBuilder().Add(new SizedFramesCodec()).Build();

        var gray = Assert.IsType<ConformanceVerdict.Fail>(
            Run(SizedFrames([2, 2], [1, 1]) with { PixelFormat = "Gray8" }, registry)
        );
        Assert.Contains("pixel format: expected Gray8, decoded Rgba8", gray.Message, StringComparison.Ordinal);
        Assert.Equal(new ConformanceVerdict.Pass(), Run(SizedFrames([2, 2], [1, 1]) with { PixelFormat = "Rgba8" }, registry));
    }

    // Frame 0 is 2x2 of (10, 20, 30, 255), frame 1 is 1x1 of (40, 50, 60, 255).
    private ConformanceCase SizedFrames(params int[][] sizes)
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "frames.fake"), [1, 2, 3, 4]);
        WritePam("f-0.pam", 2, 2, Wide([.. Enumerable.Repeat(new[] { 10, 20, 30, 255 }, 4).SelectMany(p => p)]));
        WritePam("f-1.pam", 1, 1, Wide([40, 50, 60, 255]));
        return Decode(input: "cases/frames.fake") with
        {
            Reference = null,
            Frames = ["references/f-0.pam", "references/f-1.pam"],
            FrameSizes = [.. sizes.Select(s => new Darkraise.Imaging.Primitives.SizeI(s[0], s[1]))],
        };
    }

    [Fact]
    public void Frame_sizes_are_compared_in_order()
    {
        var registry = new CodecRegistryBuilder().Add(new SizedFramesCodec()).Build();

        Assert.Equal(new ConformanceVerdict.Pass(), Run(SizedFrames([2, 2], [1, 1]), registry));
        var swapped = Assert.IsType<ConformanceVerdict.Fail>(Run(SizedFrames([1, 1], [2, 2]), registry));
        Assert.Contains("frame 0: expected 1x1, decoded 2x2", swapped.Message, StringComparison.Ordinal);

        var lying = new CodecRegistryBuilder().Add(new SizedFramesCodec(identifyWidth: 1)).Build();
        var identify = Assert.IsType<ConformanceVerdict.Fail>(Run(SizedFrames([2, 2], [1, 1]), lying));
        Assert.Contains("Identify reports 1x2 where frame 0 is 2x2", identify.Message, StringComparison.Ordinal);
    }

    private ConformanceCase FloatRow(params float[] reference)
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "float.fake"), [1, 2, 3, 4]);
        File.WriteAllBytes(
            Path.Combine(_dir, "references", "x.f32"),
            [.. reference.SelectMany(f => BitConverter.GetBytes(BitConverter.SingleToInt32Bits(f)))]
        );
        return Decode("references/x.f32", "cases/float.fake") with
        {
            PixelFormat = "RgbFloat32",
            Width = 2,
            Height = 1,
            Channels = 3,
        };
    }

    [Fact]
    public void Float_reference_compares_bit_exact()
    {
        float[] pixel = [0.5f, -1.25f, 3e-8f];
        var format = new PixelFormat(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);
        var registry = new CodecRegistryBuilder()
            .Add(new PixelsCodec(format, 2, 1, [.. pixel.SelectMany(BitConverter.GetBytes)]))
            .Build();

        Assert.Equal(new ConformanceVerdict.Pass(), Run(FloatRow([.. pixel, .. pixel]), registry));
        float ulp = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(pixel[0]) + 1);
        var off = Assert.IsType<ConformanceVerdict.Fail>(Run(FloatRow([ulp, .. pixel[1..], .. pixel]), registry));
        Assert.Contains("sample 0", off.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Float16_samples_widen_to_float32_against_a_float_reference()
    {
        Half[] pixel = [(Half)0.5f, (Half)(-1.25f), BitConverter.UInt16BitsToHalf(0x0001)];
        var format = new PixelFormat(ColorModel.Rgb, SampleType.Float16, channelOrder: ChannelOrder.Rgb);
        var registry = new CodecRegistryBuilder()
            .Add(new PixelsCodec(format, 2, 1, [.. pixel.SelectMany(h => BitConverter.GetBytes(h))]))
            .Build();
        float[] widened = [.. pixel.Select(h => (float)h)];

        Assert.Equal(
            new ConformanceVerdict.Pass(),
            Run(FloatRow([.. widened, .. widened]) with { PixelFormat = "RgbFloat16" }, registry)
        );
        float ulp = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(widened[2]) + 1);
        var off = Assert.IsType<ConformanceVerdict.Fail>(
            Run(FloatRow([.. widened[..2], ulp, .. widened]) with { PixelFormat = "RgbFloat16" }, registry)
        );
        Assert.Contains("sample 2", off.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lab_reference_compares_three_channels_at_its_depth()
    {
        File.WriteAllBytes(Path.Combine(_dir, "cases", "lab.fake"), [1, 2, 3, 4]);
        WritePam("lab8.pam", 1, 1, [100, 120, 140], tuple: "LAB", depth: 3, maxval: 255);
        WritePam("lab8-off.pam", 1, 1, [100, 121, 140], tuple: "LAB", depth: 3, maxval: 255);
        WritePam("lab16.pam", 1, 1, [25700, 30840, 35980], tuple: "LAB", depth: 3);
        var lab8 = new PixelFormat(ColorModel.Lab, SampleType.UInt8);
        var lab16 = new PixelFormat(ColorModel.Lab, SampleType.UInt16);
        CodecRegistry Codec(PixelFormat format, byte[] pixel) =>
            new CodecRegistryBuilder().Add(new PixelsCodec(format, 1, 1, pixel)).Build();
        byte[] wide = [.. new ushort[] { 25700, 30840, 35980 }.SelectMany(v => BitConverter.GetBytes(v))];

        Assert.Equal(
            new ConformanceVerdict.Pass(),
            Run(Decode("references/lab8.pam", "cases/lab.fake"), Codec(lab8, [100, 120, 140]))
        );
        Assert.Equal(new ConformanceVerdict.Pass(), Run(Decode("references/lab16.pam", "cases/lab.fake"), Codec(lab16, wide)));
        var off = Assert.IsType<ConformanceVerdict.Fail>(
            Run(Decode("references/lab8-off.pam", "cases/lab.fake"), Codec(lab8, [100, 120, 140]))
        );
        Assert.StartsWith("sample differs at (0, 0) channel 1: 120 vs 121", off.Message, StringComparison.Ordinal);
        var depth = Assert.IsType<ConformanceVerdict.Fail>(
            Run(Decode("references/lab16.pam", "cases/lab.fake"), Codec(lab8, [100, 120, 140]))
        );
        Assert.Contains("16-bit Lab samples", depth.Message, StringComparison.Ordinal);
        var rgb = Assert.IsType<ConformanceVerdict.Fail>(
            Run(Decode("references/lab8.pam", "cases/lab.fake"), Codec(PixelFormat.Rgb8, [100, 120, 140]))
        );
        Assert.Contains("where the reference is Lab", rgb.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Cmyk16", ColorModel.Cmyk, SampleType.UInt16, AlphaMode.None)]
    [InlineData("Lab8", ColorModel.Lab, SampleType.UInt8, AlphaMode.None)]
    [InlineData("GrayFloat16", ColorModel.Gray, SampleType.Float16, AlphaMode.None)]
    [InlineData("RgbaFloat32", ColorModel.Rgb, SampleType.Float32, AlphaMode.Straight)]
    [InlineData("GrayAlpha8Premultiplied", ColorModel.Gray, SampleType.UInt8, AlphaMode.Premultiplied)]
    [InlineData("RgbaFloat16Premultiplied", ColorModel.Rgb, SampleType.Float16, AlphaMode.Premultiplied)]
    public void Pixel_format_names_cover_the_tiff_formats(string name, ColorModel model, SampleType sample, AlphaMode alpha)
    {
        Assert.True(ConformancePixelFormats.TryParse(name, out var format));
        Assert.Equal((model, sample, alpha), (format.ColorModel, format.SampleType, format.AlphaMode));
        Assert.Equal(name, ConformancePixelFormats.Name(format));
    }

    [Fact]
    public void Manifest_loads_the_simple_format_fields()
    {
        var path = Path.Combine(_dir, "manifest.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "format": "ico",
              "toleranceId": "conformance/ico",
              "reference": { "library": "libnsbmp", "version": "0.1.7", "compiler": "gcc 14", "os": "debian", "canonical": "rgba16" },
              "cases": [
                { "id": "a", "input": "cases/a.ico", "sha256": "aa", "outcome": "decode", "frames": ["references/a-0.pam", "references/a-1.pam"],
                  "frameSizes": [[2, 3], [1, 1]], "pixelFormat": "Bgra8", "groups": ["ico", "png"], "oracle": "generator", "oracleCheck": "libpng" },
                { "id": "b", "input": "cases/b.pfm", "sha256": "bb", "outcome": "decode", "reference": "references/b.f32", "width": 4, "height": 2, "channels": 1 },
                { "id": "c", "input": "cases/c.bmp", "sha256": "cc", "outcome": "refuse", "exception": "MalformedFileException" }
              ]
            }
            """
        );

        var cases = ConformanceManifest.Load(path).Cases;

        Assert.Equal([new(2, 3), new(1, 1)], cases[0].FrameSizes!);
        Assert.Equal("Bgra8", cases[0].PixelFormat);
        Assert.Equal(["ico", "png"], cases[0].Groups!);
        Assert.Equal(("generator", "libpng"), (cases[0].Oracle, cases[0].OracleCheck));
        Assert.Equal((4, 2, 1), (cases[1].Width, cases[1].Height, cases[1].Channels));
        Assert.Null(cases[1].FrameSizes);
        Assert.Equal((null, "MalformedFileException"), (cases[1].Exception, cases[2].Exception));
    }

    // Two frames of different sizes; Identify reports frame 0's size unless told otherwise.
    private sealed class SizedFramesCodec(int identifyWidth = 2) : IImageCodec
    {
        private static readonly (int Size, byte[] Pixel)[] Frames = [(2, [10, 20, 30, 255]), (1, [40, 50, 60, 255])];

        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => true;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            new()
            {
                FormatId = "fake",
                Width = identifyWidth,
                Height = 2,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
                FrameCount = 2,
            };

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Deliver(request.Frame, sink);
            return Identify(source, request.Limits, cancellationToken);
        }

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            for (int i = request.Frame; i < Frames.Length; i++)
                if (sink.BeginFrame(i, TimeSpan.Zero) is { } pixels)
                    Deliver(i, pixels);
            return Identify(source, request.Limits, cancellationToken);
        }

        private static void Deliver(int index, IPixelSink sink)
        {
            var (size, pixel) = Frames[index];
            var extent = new Darkraise.Imaging.Primitives.RectI(0, 0, size, size);
            sink.Begin(new ImageHeader(new Darkraise.Imaging.Primitives.SizeI(size, size), PixelFormat.Rgba8, 1, null, extent));
            byte[] row = [.. Enumerable.Range(0, size).SelectMany(_ => pixel)];
            for (int y = 0; y < size; y++)
                sink.WriteRows(0, y, 1, row, row.Length);
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    // Decodes to a fixed pixel at the requested target size, or the stored size, and records the request.
    private sealed class PixelsCodec(PixelFormat format, int width, int height, byte[] pixel) : IImageCodec
    {
        public DecodeRequest? LastRequest { get; private set; }
        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => true;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            new()
            {
                FormatId = "fake",
                Width = width,
                Height = height,
                PixelFormat = format,
                BitsPerSample = 8,
            };

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            LastRequest = request;
            var size = request.TargetSize ?? new Darkraise.Imaging.Primitives.SizeI(width, height);
            sink.Begin(
                new ImageHeader(size, format, 1, null, new Darkraise.Imaging.Primitives.RectI(0, 0, size.Width, size.Height))
            );
            byte[] row = [.. Enumerable.Range(0, size.Width).SelectMany(_ => pixel)];
            for (int y = 0; y < size.Height; y++)
                sink.WriteRows(0, y, 1, row, row.Length);
            return Identify(source, request.Limits, cancellationToken);
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    // PNG, except that DecodeFrames reports one frame more than Identify does.
    private enum Lie
    {
        DecodeFrames,
        Decode,
        DecodeIgnoresFrame,
    }

    private sealed class FrameCountLyingCodec(Lie lie = Lie.DecodeFrames) : IImageCodec
    {
        private readonly PngCodec _inner = new();

        public ImageFormatInfo Format => _inner.Format;
        public CodecCapabilities Capabilities => _inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _inner.EncodeFormats;
        public MetadataSupport MetadataSupport => _inner.MetadataSupport;
        public int SniffLength => _inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _inner.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _inner.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            if (lie == Lie.DecodeIgnoresFrame)
                return _inner.Decode(source, request with { Frame = 0 }, sink, cancellationToken);
            ImageInfo info = _inner.Decode(source, request, sink, cancellationToken);
            return lie == Lie.Decode ? info with { FrameCount = (info.FrameCount ?? 1) + 1 } : info;
        }

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            ImageInfo info = _inner.DecodeFrames(source, request, sink, cancellationToken);
            return lie == Lie.DecodeFrames ? info with { FrameCount = (info.FrameCount ?? 1) + 1 } : info;
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    private sealed class ThrowingCodec(Exception exception, bool sniffs = true) : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new("stub", "Stub", ["image/x-stub"], [".stub"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => sniffs;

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
