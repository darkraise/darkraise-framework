using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

// Acceptance tests for the fuzz harness spec (A1-A9, A19), written from the spec's statements.
public sealed class FuzzHarnessAcceptanceTests
{
    private const long KiB = 1024;
    private const long MiB = 1024 * KiB;
    private const long GiB = 1024 * MiB;

    private static readonly string[] AllIds =
    [
        "png-decode",
        "jpeg-decode",
        "jxl-decode",
        "jxl-jbrd",
        "jxl-encode",
        "gif-decode",
        "dds-decode",
        "webp-decode",
        "bmp-decode",
        "ico-decode",
        "tga-decode",
        "pnm-decode",
        "qoi-decode",
        "icc-profile",
        "tiff-ifd",
        "riff",
        "isobmff",
        "gltf-read",
        "obj-read",
        "fbx-read",
        "figure-read",
        "polygon-mesh-read",
        "svg-read",
        "unity-meta",
        "wav-decode",
        "vorbis-decode",
        "data-postgres-messages",
        "data-postgres-values",
        "data-postgres-scram",
        "data-postgres-connstring",
        "data-mysql-connstring",
        "data-mysql-packets",
        "data-mysql-values",
        "data-mysql-auth",
        "data-sqlserver-connstring",
        "data-sqlserver-tokens",
        "data-sqlserver-values",
        "data-sqlite-file",
        "data-sqlite-journal",
        "games-ktex-decode",
        "games-ktex-file",
        "games-zl-unpack",
        "games-zl01",
        "games-zl-chunks",
        "metadata-read",
        "metadata-rewrite",
        "xmp",
        "jxl-header",
        "serving",
        "avif-encode",
        "avif-decode",
        "av1-frame",
        "heic-decode",
        "heic-encode",
        "hevc-stream",
        "font-sfnt",
        "font-woff2",
        "font-charstrings",
        "font-subset",
        "html-parse",
        "css-parse",
        "web-layout",
        "graphics-canvas",
        "graphics-glyphs",
        "svg-draw",
        "pdf-read",
        "pdf-draw",
        "pdf-signature",
        "book-read",
        "book-pages",
        "archive-read",
        "kindle-read",
        "djvu-read",
        "markdown-read",
        "office-read",
        "ocr-read",
        "media-read",
        "audio-tags",
        "sound-decode",
        "video-decode",
        "js-parse",
        "text-shaping",
        "text-paragraph",
        "tiff-decode",
        "ccitt-fax",
        "jbig2-decode",
        "raw-dng",
        "raw-lossless-jpeg",
        "raw-canon",
        "raw-crx",
        "raw-nikon-sony",
        "raw-fujifilm",
        "raw-compact",
        "raw-medium",
        "raw-vc5",
        "raw-legacy",
        "raw-x3f",
        "jpeg2000-decode",
        "psd-read",
        "dfp-read",
        "dcp-read",
        "remote-connections-proxies",
        "remote-ssh-keys-public",
        "remote-ssh-keys-private",
        "remote-ssh-keys-putty",
        "remote-ssh-keys-certificate",
        "remote-ssh-knownhosts-file",
        "remote-ssh-transport-packets",
        "remote-ssh-agent-messages",
        "remote-ssh-authentication-messages",
        "remote-ssh-channels-messages",
        "remote-ssh-forwarding-requests",
        "remote-ssh-configuration-files",
        "remote-sftp-replies",
        "remote-telnet-stream",
        "net-sse",
        "net-jsonrpc",
        "llm-stream",
        "inference-files",
        "inference-text",
        "self-test-crash",
        "self-test-hang",
        "self-test-overcap",
        "self-test-contract",
        "self-test-abort",
    ];

    private volatile bool _release;

    private static FuzzBudgets Budgets(long maxRequest = GiB, long identify = GiB, long buffer = GiB, long heap = GiB) =>
        new(maxRequest, identify, buffer, heap);

    private static FuzzTarget Target(Action<ReadOnlyMemory<byte>, FuzzContext> run, FuzzBudgets? budgets = null) =>
        new("acceptance", [], [], budgets ?? new FuzzBudgets(MiB, MiB, MiB, 64 * MiB), null, true, run);

    private static FuzzVerdict Evaluate(FuzzTarget target, TimeSpan? deadline = null)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, new byte[] { 1, 2, 3 }, deadline ?? FuzzOracle.TheoryDeadline);
    }

    private static void Request(long bytes) => CodecBuffers.Return(CodecBuffers.Rent((int)bytes));

    private static FuzzTarget PngDecode => FuzzTargets.Find("png-decode") ?? throw new InvalidOperationException("no png-decode");

    private static byte[] Rgba8(int width, int height) =>
        PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6));

    private static byte[] WithSelector(byte selector, byte[] file) => [selector, .. file];

    private static (FuzzVerdict Verdict, ContractSink? Sink) EvaluatePng(byte[] input, TimeSpan? deadline = null)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(PngDecode, input, deadline ?? FuzzOracle.ReplayDeadline);
        return (verdict, oracle.LastSink);
    }

    private static (int Exit, string Stdout, string Stderr) Cli(string[] args, Action<string>? runCampaign = null)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = FuzzCli.Main(args, stdout, stderr, runCampaign);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    // ---------------------------------------------------------------- A1

    [Fact]
    public void a1_list_prints_every_target_as_json()
    {
        var (exit, stdout, _) = Cli(["list"]);

        Assert.Equal(0, exit);
        using JsonDocument document = JsonDocument.Parse(stdout);
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        JsonElement[] listed = [.. document.RootElement.EnumerateArray()];
        Assert.Equal(AllIds, listed.Select(item => item.GetProperty("id").GetString()!).ToArray());

        foreach (JsonElement item in listed)
        {
            string id = item.GetProperty("id").GetString()!;
            string[] prefixes = [.. item.GetProperty("instrumentPrefixes").EnumerateArray().Select(e => e.GetString()!)];
            string[] sources = [.. item.GetProperty("sourcePaths").EnumerateArray().Select(e => e.GetString()!)];
            Assert.NotEmpty(sources);
            // The container targets instrument only Darkraise.IO; ContainerTargetTests pins the rest of each.
            if (id is "tiff-ifd" or "riff" or "isobmff")
            {
                Assert.Equal(new[] { "Darkraise.IO" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The fax target instruments only Darkraise.IO, where the decoder lives; CcittFaxTargetTests pins the rest.
            if (id == "ccitt-fax")
            {
                Assert.Equal(new[] { "Darkraise.IO" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The raw targets instrument the raw decoder, and raw-dng the codecs it calls too; RawDngTargetTests and
            // RawLosslessJpegTargetTests pin the rest.
            if (id is "raw-dng" or "raw-lossless-jpeg")
            {
                string[] codecs = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];
                Assert.Equal(["Darkraise.Imaging.Formats.Raw", .. id == "raw-dng" ? codecs : []], prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The targets of the makers' raw files instrument the raw decoder and its containers; RawVendorTargetsTests pins
            // the rest.
            if (id.StartsWith("raw-", StringComparison.Ordinal))
            {
                Assert.Equal(["Darkraise.Imaging.Formats.Raw", "Darkraise.IO"], prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The model reader targets instrument the model module; GltfReadTargetTests, ObjReadTargetTests and
            // FbxReadTargetTests pin the rest.
            if (id is "gltf-read" or "obj-read" or "fbx-read")
            {
                Assert.Equal(new[] { "Darkraise.Models" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The document format targets instrument the readers, and dcp-read the containers too; FormatReadTargetTests pins
            // the rest.
            if (id is "psd-read" or "dfp-read" or "dcp-read")
            {
                Assert.Equal(["Darkraise.Imaging.Formats", .. id == "dcp-read" ? new[] { "Darkraise.IO" } : []], prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The figure target instruments the four modules of the figure tools; FigureReadTargetTests pins the rest.
            if (id is "figure-read")
            {
                Assert.Equal(
                    new[]
                    {
                        "Darkraise.Models.Building",
                        "Darkraise.Models.Comparing",
                        "Darkraise.Models.Painting",
                        "Darkraise.Models.Rigging",
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The mesh target instruments the mesh file with its steps and FBX; PolygonMeshReadTargetTests pins the rest.
            if (id is "polygon-mesh-read")
            {
                Assert.Equal(new[] { "Darkraise.Models.Polygons", "Darkraise.Models.Fbx" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The SVG target instruments the SVG module; SvgReadTargetTests pins the rest.
            if (id is "svg-read")
            {
                Assert.Equal(new[] { "Darkraise.Imaging.Svg" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // PdfReadTargetTests, PdfDrawTargetTests and PdfSignatureTargetTests pin the rest of them.
            if (id is "pdf-read" or "pdf-draw" or "pdf-signature")
            {
                Assert.Equal(new[] { "Darkraise.Pdf" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // BookReadTargetTests pins the rest of it.
            if (id is "book-read")
            {
                Assert.Equal(new[] { "Darkraise.Documents" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // BookPagesTargetTests pins the rest of it.
            if (id is "book-pages")
            {
                Assert.Equal(
                    new[]
                    {
                        "Darkraise.Documents.Rendering",
                        "Darkraise.Documents.Conversion",
                        "Darkraise.Layout",
                        "Darkraise.Text.Hyphenation",
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // ArchiveReadTargetTests pins the rest of it.
            if (id is "archive-read")
            {
                Assert.Equal(new[] { "Darkraise.Archives", "Darkraise.Documents.Comics" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // KindleReadTargetTests pins the rest of it.
            if (id is "kindle-read")
            {
                Assert.Equal(new[] { "Darkraise.Documents.Kindle" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // MarkdownReadTargetTests pins the rest of it.
            if (id is "markdown-read")
            {
                Assert.Equal(new[] { "Darkraise.Documents.Markdown", "Darkraise.Text.Html.Sanitizing" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // AudioTagsTargetTests pins the rest of it.
            if (id is "audio-tags")
            {
                Assert.Equal(new[] { "Darkraise.Audio" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // OcrReadTargetTests pins the rest of it.
            if (id is "ocr-read")
            {
                Assert.Equal(new[] { "Darkraise.Ocr" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // SoundDecodeTargetTests pins the rest of it.
            if (id is "sound-decode")
            {
                Assert.Equal(new[] { "Darkraise.Audio" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // VideoDecodeTargetTests pins the rest of it.
            if (id is "video-decode")
            {
                Assert.Equal(
                    new[] { "Darkraise.Video", "Darkraise.Imaging.Codecs.Avif.Av1", "Darkraise.Imaging.Codecs.Heic.Hevc" },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // MediaReadTargetTests pins the rest of it.
            if (id is "media-read")
            {
                Assert.Equal(new[] { "Darkraise.Media" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // OfficeReadTargetTests pins the rest of it.
            if (id is "office-read")
            {
                Assert.Equal(new[] { "Darkraise.Documents.Office" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // DjvuReadTargetTests pins the rest of it.
            if (id is "djvu-read")
            {
                Assert.Equal(new[] { "Darkraise.Documents.Djvu" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // SvgDrawTargetTests pins the rest of it.
            if (id is "svg-draw")
            {
                Assert.Equal(new[] { "Darkraise.Graphics.Svg" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The Unity target instruments the asset module; UnityMetaTargetTests pins the rest.
            if (id is "unity-meta")
            {
                Assert.Equal(new[] { "Darkraise.Assets" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The audio decoder targets instrument the audio module, and Vorbis the container it comes in too;
            // AudioDecodeTargetTests pins the rest.
            if (id is "wav-decode" or "vorbis-decode")
            {
                string[] expected = id == "wav-decode" ? ["Darkraise.Audio"] : ["Darkraise.Audio", "Darkraise.Media"];
                Assert.Equal(expected, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The data driver targets instrument the driver module.
            if (id.StartsWith("data-", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { "Darkraise.Data.Drivers" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The Remote targets instrument the Remote module; RemoteFuzzTargetTests pins the rest of them.
            if (id.StartsWith("remote-", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { "Darkraise.Remote" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // Each Net target instruments the namespace of its parser.
            if (id.StartsWith("net-", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { id == "net-sse" ? "Darkraise.Net.Sse" : "Darkraise.Net.JsonRpc" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The chat target instruments the clients and the reader of their event streams; LlmStreamTargetTests pins the rest.
            if (id == "llm-stream")
            {
                Assert.Equal(new[] { "Darkraise.Llm", "Darkraise.Net.Sse" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The inference targets instrument the engine and what else reads their inputs; InferenceFuzzTargetTests pins the rest.
            if (id.StartsWith("inference-", StringComparison.Ordinal))
            {
                Assert.Equal(
                    id == "inference-files"
                        ? new[] { "Darkraise.Inference", "Darkraise.IO.MappedFile" }
                        : new[]
                        {
                            "Darkraise.Inference",
                            "Darkraise.Documents.Epub.EpubText",
                            "Darkraise.Documents.Epub.EpubPassage",
                        },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The metadata targets instrument the metadata module, and the readers its containers share in Darkraise.IO.
            if (id is "metadata-read" or "metadata-rewrite" or "xmp" or "jxl-header")
            {
                Assert.Equal(
                    id switch
                    {
                        "metadata-read" or "metadata-rewrite" => new[]
                        {
                            "Darkraise.Imaging.Metadata",
                            "Darkraise.Imaging.Codecs.JpegXl",
                            "Darkraise.IO",
                        },
                        "jxl-header" => new[] { "Darkraise.Imaging.Metadata", "Darkraise.Imaging.Codecs.JpegXl" },
                        _ => new[] { "Darkraise.Imaging.Metadata" },
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The serving target instruments Serving and the modules it drives; ServingTargetTests pins the rest of it.
            if (id == "serving")
            {
                Assert.Equal(
                    new[]
                    {
                        "Darkraise.Imaging.Serving",
                        "Darkraise.Imaging.Codecs",
                        "Darkraise.Imaging.Pixels",
                        "Darkraise.Imaging.Resampling",
                        "Darkraise.Imaging.Color",
                        "Darkraise.Imaging.Metadata",
                        "Darkraise.Imaging.Primitives",
                        "Darkraise.IO",
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The colour target instruments the colour module; IccProfileTargetTests pins the rest of it.
            if (id == "icc-profile")
            {
                Assert.Equal(new[] { "Darkraise.Imaging.Color" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The font targets instrument the font module; FontTargetTests pins the rest of them.
            if (id != "font-subset" && id.StartsWith("font-", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { "Darkraise.Text.Fonts" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The bitstream targets instrument their codec and the HEIF layer; Av1FrameTargetTests and HevcStreamTargetTests
            // pin the rest of them.
            if (id is "av1-frame" or "hevc-stream")
            {
                Assert.Equal(
                    new[]
                    {
                        id == "av1-frame" ? "Darkraise.Imaging.Codecs.Avif" : "Darkraise.Imaging.Codecs.Heic",
                        "Darkraise.Imaging.Codecs.Heif",
                        "Darkraise.IO",
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The text targets instrument the shaping and Unicode modules; TextTargetTests pins the rest of them.
            if (id.StartsWith("text-", StringComparison.Ordinal))
            {
                Assert.Equal(new[] { "Darkraise.Text.Shaping", "Darkraise.Text.Unicode" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The game format targets instrument their game module, and the decompressors the inflate helper too.
            if (id.StartsWith("games-", StringComparison.Ordinal))
            {
                Assert.Equal(
                    id.StartsWith("games-ktex-", StringComparison.Ordinal)
                        ? new[] { "Darkraise.Games.DontStarve" }
                        : new[] { "Darkraise.Games.SpaceRanger", "Darkraise.Helpers.InflateBuffer" },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // CanvasTargetTests pins the rest of it.
            if (id == "graphics-canvas")
            {
                Assert.Equal(new[] { "Darkraise.Graphics" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // FontSubsetTargetTests pins the rest of it.
            if (id == "font-subset")
            {
                Assert.Equal(new[] { "Darkraise.Text.Fonts.Subsetting" }, prefixes);
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // GlyphsTargetTests pins the rest of it.
            if (id == "graphics-glyphs")
            {
                Assert.Equal(
                    new[] { "Darkraise.Graphics.Text", "Darkraise.Text.Fonts.Bitmaps", "Darkraise.Text.Fonts.Color" },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            // The web targets instrument the HTML parser, the CSS module, layout and the script front end;
            // HtmlParseTargetTests, CssParseTargetTests, WebLayoutTargetTests and JsParseTargetTests pin the rest.
            if (id is "html-parse" or "css-parse" or "web-layout" or "js-parse")
            {
                Assert.Equal(
                    id switch
                    {
                        "html-parse" => new[] { "Darkraise.Text.Html" },
                        "css-parse" => new[] { "Darkraise.Css" },
                        "js-parse" => new[] { "Darkraise.Scripting" },
                        _ => new[] { "Darkraise.Layout", "Darkraise.Css" },
                    },
                    prefixes
                );
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            Assert.Equal(new[] { "Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO" }, prefixes);

            // JpegDecodeTargetTests, GifDecodeTargetTests, WebPDecodeTargetTests, SimpleDecodeTargetTests and
            // DdsDecodeTargetTests, AvifEncodeTargetTests and the JPEG XL, AVIF, HEIC, TIFF, JBIG2 and JPEG 2000 target
            // tests pin the rest of those targets.
            if (
                id
                is "jpeg-decode"
                    or "gif-decode"
                    or "webp-decode"
                    or "bmp-decode"
                    or "ico-decode"
                    or "tga-decode"
                    or "pnm-decode"
                    or "qoi-decode"
                    or "dds-decode"
                    or "avif-encode"
                    or "jxl-decode"
                    or "jxl-jbrd"
                    or "jxl-encode"
                    or "avif-decode"
                    or "heic-decode"
                    or "heic-encode"
                    or "tiff-decode"
                    or "jbig2-decode"
                    or "jpeg2000-decode"
            )
            {
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                continue;
            }

            long[][] budgetObjects =
            [
                .. item.EnumerateObject()
                    .Where(p => p.Value.ValueKind == JsonValueKind.Object)
                    .Select(p => p.Value.EnumerateObject().Select(f => f.Value.GetInt64()).ToArray()),
            ];
            long[] budget = Assert.Single(budgetObjects);
            Assert.Equal(4, budget.Length);
            if (id == "png-decode")
            {
                Assert.Equal(new[] { 33_554_432L, 134_217_728L, 805_306_368L, 805_306_368L }, budget.Order().ToArray());
                Assert.Equal("png-decode.dict", item.GetProperty("dictionary").GetString());
                Assert.False(item.GetProperty("selfTest").GetBoolean());
                Assert.Contains("src/Darkraise/Imaging/Codecs/Png", sources);
                Assert.Contains("src/Darkraise/Imaging/Pixels/PixelConverter.cs", sources);
                Assert.Contains("src/Darkraise/IO/ByteSource.cs", sources);
                Assert.DoesNotContain("src/Darkraise/Imaging/Pixels", sources);
                Assert.DoesNotContain("src/Darkraise/IO", sources);
            }
            else
            {
                Assert.Equal(new[] { MiB, MiB, MiB, 16 * MiB }, budget.Order().ToArray());
                Assert.Equal(JsonValueKind.Null, item.GetProperty("dictionary").ValueKind);
                Assert.True(item.GetProperty("selfTest").GetBoolean());
            }
        }
    }

    // ---------------------------------------------------------------- A2

    [Fact]
    public void a2_every_committed_corpus_file_replays_as_pass()
    {
        string corpus = VerificationAssets.Path("fuzz/png-decode/corpus");
        string[] files = [.. Directory.EnumerateFiles(corpus).Order(StringComparer.Ordinal)];
        Assert.NotEmpty(files);

        using var oracle = new FuzzOracle();
        var failures = new List<string>();
        foreach (string file in files)
        {
            FuzzVerdict verdict = oracle.Evaluate(PngDecode, File.ReadAllBytes(file), FuzzOracle.TheoryDeadline);
            if (verdict.Kind != FuzzKind.Pass)
                failures.Add($"{Path.GetFileName(file)}: {verdict.Kind} {verdict.Message}");
        }
        Assert.Empty(failures);
    }

    // ---------------------------------------------------------------- A3

    // The oracle must classify these exact runtime types, reserved ones included.
#pragma warning disable CA2201
    private static (string Name, Func<Exception> Make)[] TypedFormatErrors() =>
        [
            ("malformed", () => new MalformedFileException("bad chunk")),
            ("limit", () => new LimitExceededException("too wide")),
            ("unsupported", () => new UnsupportedFormatException("no such format")),
            ("unavailable", () => new CodecUnavailableException("no backend")),
            ("raw", () => new RawDecodeException("raw failure")),
        ];

    private static (string Name, Func<Exception> Make)[] OtherErrors(CancellationToken foreign) =>
        [
            ("codec fault", () => new CodecFaultException("png", new IndexOutOfRangeException())),
            ("index", () => new IndexOutOfRangeException()),
            ("io", () => new IOException("disk")),
            ("out of memory", () => new OutOfMemoryException()),
            ("invalid operation", () => new InvalidOperationException("state")),
            ("null reference", () => new NullReferenceException()),
            ("argument", () => new ArgumentException("arg")),
            ("foreign cancellation", () => new OperationCanceledException(foreign)),
        ];
#pragma warning restore CA2201

    [Fact]
    public void a3_typed_format_errors_pass()
    {
        foreach (var (name, make) in TypedFormatErrors())
        {
            Exception expected = make();
            FuzzVerdict verdict = Evaluate(Target((_, _) => throw make()));

            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind} {verdict.Message}");
            Assert.Equal(expected.GetType().FullName, verdict.ExceptionType);
        }
    }

    [Fact]
    public void a3_every_other_exception_is_a_crash_with_type_and_stack()
    {
        using var foreign = new CancellationTokenSource();
        foreign.Cancel();

        foreach (var (name, make) in OtherErrors(foreign.Token))
        {
            Exception expected = make();
            FuzzVerdict verdict = Evaluate(Target((_, _) => throw make()));

            Assert.True(verdict.Kind == FuzzKind.Crash, $"{name}: {verdict.Kind} {verdict.Message}");
            Assert.Equal(expected.GetType().FullName, verdict.ExceptionType);
            Assert.False(string.IsNullOrWhiteSpace(verdict.StackTrace), name);
        }
    }

    [Fact]
    public void a3_a_malformed_png_is_pass_through_the_real_target()
    {
        byte[] file = Rgba8(4, 4);
        byte[] truncated = file[..(file.Length / 2)];

        var (verdict, _) = EvaluatePng(WithSelector(3, truncated));

        Assert.Equal(FuzzKind.Pass, verdict.Kind);
    }

    // ---------------------------------------------------------------- A4

    public static TheoryData<string> Figures => new() { "MaxRequest", "IdentifyBudget", "BufferBudget", "HeapCeiling" };

    private static (FuzzBudgets Budgets, Action<ReadOnlyMemory<byte>, FuzzContext> Run) Over(string figure) =>
        figure switch
        {
            "MaxRequest" => (Budgets(maxRequest: MiB), (_, _) => Request(2 * MiB)),
            "IdentifyBudget" => (
                Budgets(identify: MiB),
                (_, _) =>
                {
                    for (int i = 0; i < 4; i++)
                        Request(512 * KiB);
                }
            ),
            "BufferBudget" => (
                Budgets(buffer: 4 * MiB),
                (_, context) =>
                {
                    context.MarkIdentifyDone();
                    for (int i = 0; i < 10; i++)
                        Request(512 * KiB);
                }
            ),
            "HeapCeiling" => (Budgets(heap: 64 * MiB), (_, _) => GC.KeepAlive(new byte[128 * MiB])),
            _ => throw new ArgumentOutOfRangeException(nameof(figure)),
        };

    [Theory]
    [MemberData(nameof(Figures))]
    public void a4_each_figure_over_its_limit_is_overcap_and_names_it(string figure)
    {
        var (budgets, run) = Over(figure);

        FuzzVerdict returned = Evaluate(Target(run, budgets));
        FuzzVerdict thrown = Evaluate(
            Target(
                (input, context) =>
                {
                    run(input, context);
                    throw new MalformedFileException("typed failure after the overrun");
                },
                budgets
            )
        );

        foreach (FuzzVerdict verdict in new[] { returned, thrown })
        {
            Assert.Equal(FuzzKind.Overcap, verdict.Kind);
            Assert.Contains(figure, verdict.Message ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    public void a4_figures_are_strict_and_identify_requests_count_only_before_the_mark()
    {
        FuzzVerdict atMax = Evaluate(Target((_, _) => Request(MiB), Budgets(maxRequest: MiB)));
        Assert.Equal(FuzzKind.Pass, atMax.Kind);

        FuzzVerdict atBuffer = Evaluate(
            Target(
                (_, _) =>
                {
                    for (int i = 0; i < 4; i++)
                        Request(MiB);
                },
                Budgets(buffer: 4 * MiB)
            )
        );
        Assert.Equal(FuzzKind.Pass, atBuffer.Kind);

        FuzzVerdict afterMark = Evaluate(
            Target(
                (_, context) =>
                {
                    context.MarkIdentifyDone();
                    for (int i = 0; i < 10; i++)
                        Request(512 * KiB);
                },
                Budgets(identify: MiB)
            )
        );
        Assert.Equal(FuzzKind.Pass, afterMark.Kind);
    }

    [Fact]
    public void a4_request_verdicts_are_the_same_on_a_cold_and_a_warm_pool()
    {
        FuzzTarget target = Target(
            (_, context) =>
            {
                Request(512 * KiB);
                context.MarkIdentifyDone();
                Request(2 * MiB);
            },
            Budgets(maxRequest: MiB)
        );
        byte[] input = [1, 2, 3];

        FuzzVerdict cold = Evaluate(target);

        using var oracle = new FuzzOracle();
        for (int i = 0; i < 25; i++)
        {
            FuzzVerdict warm = oracle.Evaluate(target, input, FuzzOracle.TheoryDeadline);
            Assert.Equal(cold.Kind, warm.Kind);
            Assert.Equal(cold.MaxRequestBytes, warm.MaxRequestBytes);
            Assert.Equal(cold.IdentifyBytes, warm.IdentifyBytes);
            Assert.Equal(cold.BufferBytes, warm.BufferBytes);
        }
        Assert.Equal(FuzzKind.Overcap, cold.Kind);
        Assert.Equal(2 * MiB, cold.MaxRequestBytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void a4_the_combined_peak_inputs_pass_cold_and_warm(bool interlaced)
    {
        byte[] input = WithSelector(3, PeakFile(interlaced));
        Assert.True(input.Length <= 1_048_576, $"{input.Length} bytes of input");

        using var oracle = new FuzzOracle();
        FuzzVerdict cold = oracle.Evaluate(PngDecode, input, FuzzOracle.TheoryDeadline);
        ContractSink? sink = oracle.LastSink;
        FuzzVerdict warm = oracle.Evaluate(PngDecode, input, FuzzOracle.TheoryDeadline);

        Assert.True(cold.Kind == FuzzKind.Pass, $"{cold.Kind}: {cold.Message}");
        Assert.True(warm.Kind == FuzzKind.Pass, $"{warm.Kind}: {warm.Message}");
        Assert.NotNull(sink);
        Assert.True(sink.BeginSeen, "the codec never started the decode");
        Assert.Equal(256, sink.RowsSeen[0]);
        Assert.Equal(cold.MaxRequestBytes, warm.MaxRequestBytes);
        Assert.Equal(cold.IdentifyBytes, warm.IdentifyBytes);
        Assert.Equal(cold.BufferBytes, warm.BufferBytes);
    }

    // 16,384 x 256 RGBA 16-bit at the pixel cap, iCCP and XMP each inflating to 8 MiB (together the
    // 16 MiB metadata cap); rows repeat a 4,096-byte pattern so the image data stays far under the 1 MiB input ceiling.
    private static byte[] PeakFile(bool interlaced)
    {
        const int width = 16_384;
        const int height = 256;
        var pattern = new byte[4096];
        uint state = 2463534242;
        for (int i = 0; i < pattern.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            pattern[i] = (byte)state;
        }

        (int X0, int Y0, int Dx, int Dy)[] passes = interlaced
            ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
            : [(0, 0, 1, 1)];
        using var raw = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in passes)
        {
            int rowBytes = ((width - x0 + dx - 1) / dx) * 8;
            int rows = (height - y0 + dy - 1) / dy;
            for (int y = 0; y < rows; y++)
            {
                raw.WriteByte(0);
                for (int offset = 0; offset < rowBytes; offset += pattern.Length)
                    raw.Write(pattern, 0, Math.Min(pattern.Length, rowBytes - offset));
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw.ToArray());

        return PngFixture.File(
            PngFixture.Ihdr(width, height, 16, 6, interlaced),
            PngFixture.Iccp(new byte[8 * MiB]),
            PngFixture.ItxtXmp(new byte[8 * MiB], compressed: true),
            PngFixture.Chunk("IDAT", compressed.ToArray()),
            PngFixture.Iend()
        );
    }

    // ---------------------------------------------------------------- A5

    private static ImageHeader Header(PixelFormat format, int width, int height) =>
        new(new SizeI(width, height), format, 1, null, new RectI(0, 0, width, height));

    private static FuzzVerdict Drive(Action<ContractSink> act, out ContractSink? sink)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(
            Target((_, context) => act(context.UseSink(false))),
            new byte[] { 1 },
            FuzzOracle.TheoryDeadline
        );
        sink = oracle.LastSink;
        return verdict;
    }

    public static TheoryData<string> Violations =>
        new()
        {
            "rows before Begin",
            "Begin twice",
            "Begin with a format other than the chosen one",
            "a format outside available",
            "a row past the plane height",
            "a plane past the format's count",
            "a gap",
            "a repeated row",
            "a stride below the row size",
            "a span shorter than the declared rows",
        };

    [Theory]
    [MemberData(nameof(Violations))]
    public void a5_every_violation_is_contract(string violation)
    {
        PixelFormat rgba = PixelFormat.Rgba8;
        ImageHeader header = Header(rgba, 8, 8);

        FuzzVerdict verdict = Drive(
            sink =>
            {
                switch (violation)
                {
                    case "rows before Begin":
                        sink.WriteRows(0, 0, 1, new byte[32], 32);
                        break;
                    case "Begin twice":
                        sink.Begin(header);
                        sink.Begin(header);
                        break;
                    case "Begin with a format other than the chosen one":
                        sink.ChooseFormat(rgba, [rgba, PixelFormat.Bgra8]);
                        sink.Begin(Header(PixelFormat.Bgra8, 8, 8));
                        break;
                    case "a format outside available":
                        sink.ChooseFormat(rgba, [PixelFormat.Bgra8]);
                        break;
                    case "a row past the plane height":
                        sink.Begin(header);
                        sink.WriteRows(0, 6, 4, new byte[4 * 32], 32);
                        break;
                    case "a plane past the format's count":
                        sink.Begin(header);
                        sink.WriteRows(1, 0, 1, new byte[32], 32);
                        break;
                    case "a gap":
                        sink.Begin(header);
                        sink.WriteRows(0, 0, 2, new byte[64], 32);
                        sink.WriteRows(0, 3, 1, new byte[32], 32);
                        break;
                    case "a repeated row":
                        sink.Begin(header);
                        sink.WriteRows(0, 0, 2, new byte[64], 32);
                        sink.WriteRows(0, 1, 1, new byte[32], 32);
                        break;
                    case "a stride below the row size":
                        sink.Begin(header);
                        sink.WriteRows(0, 0, 1, new byte[64], 31);
                        break;
                    case "a span shorter than the declared rows":
                        sink.Begin(header);
                        sink.WriteRows(0, 0, 2, new byte[40], 32);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(violation));
                }
            },
            out ContractSink? used
        );

        Assert.Equal(FuzzKind.Contract, verdict.Kind);
        Assert.NotNull(used);
        Assert.False(string.IsNullOrEmpty(used.Violation));
    }

    [Theory]
    [InlineData(16, 16, 16, 8, 8)]
    [InlineData(15, 15, 15, 8, 8)]
    public void a5_a_planar_420_decode_that_writes_each_planes_true_size_is_not_contract(
        int width,
        int height,
        int lumaRowBytes,
        int chromaRows,
        int chromaRowBytes
    )
    {
        FuzzVerdict verdict = Drive(
            sink =>
            {
                sink.Begin(Header(PixelFormat.YCbCr420Planar8, width, height));
                sink.WriteRows(0, 0, height / 2, new byte[(height / 2) * lumaRowBytes], lumaRowBytes);
                sink.WriteRows(
                    0,
                    height / 2,
                    height - (height / 2),
                    new byte[(height - (height / 2)) * lumaRowBytes],
                    lumaRowBytes
                );
                sink.WriteRows(1, 0, chromaRows, new byte[chromaRows * chromaRowBytes], chromaRowBytes);
                sink.WriteRows(2, 0, chromaRows, new byte[chromaRows * chromaRowBytes], chromaRowBytes);
            },
            out ContractSink? used
        );

        Assert.Null(used?.Violation);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
    }

    [Fact]
    public void a5_a_wider_stride_and_exact_span_is_not_contract()
    {
        FuzzVerdict verdict = Drive(
            sink =>
            {
                sink.Begin(Header(PixelFormat.Rgba8, 8, 8));
                sink.WriteRows(0, 0, 8, new byte[(7 * 40) + 32], 40);
            },
            out ContractSink? used
        );

        Assert.Null(used?.Violation);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
    }

    [Fact]
    public void a5_a_mode_0_decode_through_the_contract_sink_is_not_contract()
    {
        var (verdict, sink) = EvaluatePng(WithSelector(0, Rgba8(8, 8)));

        Assert.NotNull(sink);
        Assert.True(sink.BeginSeen);
        Assert.Null(sink.Violation);
        Assert.Equal(PixelFormat.Rgba8, sink.Header?.Format);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
    }

    // ---------------------------------------------------------------- A6

    [Fact(Timeout = 60_000)]
    public async Task a6_a_run_past_its_deadline_is_hang_with_no_stack()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var oracle = new FuzzOracle();
        TimeSpan deadline = TimeSpan.FromMilliseconds(200);
        try
        {
            FuzzTarget spin = Target(
                (_, _) =>
                {
                    while (!_release)
                        Thread.SpinWait(100);
                }
            );
            FuzzVerdict spun = await Task.Run(() => oracle.Evaluate(spin, new byte[] { 1 }, deadline), token);

            Assert.Equal(FuzzKind.Hang, spun.Kind);
            Assert.Null(spun.StackTrace);
            Assert.False(string.IsNullOrWhiteSpace(spun.Message));
        }
        finally
        {
            _release = true;
        }
    }

    [Fact(Timeout = 60_000)]
    public async Task a6_the_deadline_tokens_cancellation_is_hang_not_crash()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var oracle = new FuzzOracle();
        FuzzTarget polling = Target(
            (_, context) =>
            {
                while (true)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(1);
                }
            }
        );

        FuzzVerdict verdict = await Task.Run(
            () => oracle.Evaluate(polling, new byte[] { 1 }, TimeSpan.FromMilliseconds(200)),
            token
        );

        Assert.Equal(FuzzKind.Hang, verdict.Kind);
        Assert.Null(verdict.StackTrace);
        Assert.False(string.IsNullOrWhiteSpace(verdict.Message));
    }

    // ---------------------------------------------------------------- A7

    [Fact]
    public void a7_mode_1_reaches_the_bgra_unpack_and_mode_2_the_region_decode()
    {
        byte[] rgba = Rgba8(4, 4);
        foreach (byte selector in new byte[] { 1, 4 })
        {
            var (bgraVerdict, bgra) = EvaluatePng(WithSelector(selector, rgba));
            Assert.Equal(FuzzKind.Pass, bgraVerdict.Kind);
            Assert.NotNull(bgra);
            Assert.Equal(PixelFormat.Bgra8, bgra.ChosenFormat);
            Assert.True(bgra.BeginSeen);
            Assert.Equal(4, bgra.RowsSeen[0]);
        }

        byte[] tall = Rgba8(8, 1024);
        var (_, whole) = EvaluatePng(WithSelector(0, tall));
        Assert.Equal(1024, whole?.RowsSeen[0]);
        var (verdict, region) = EvaluatePng(WithSelector(2, tall));
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.NotNull(region);
        Assert.InRange(region.RowsSeen[0], 1, 1023);
        var (_, repairedRegion) = EvaluatePng(WithSelector(5, tall));
        Assert.NotNull(repairedRegion);
        Assert.InRange(repairedRegion.RowsSeen[0], 1, 1023);
    }

    private static byte[] Palette4x4() =>
        PngFixture.Encode(
            4,
            4,
            8,
            3,
            false,
            [.. Enumerable.Range(0, 16).Select(i => i % 4)],
            palette: [255, 0, 0, 0, 255, 0, 0, 0, 255, 9, 9, 9]
        );

    private static int FrameAt(byte[] file, string type)
    {
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = (file[pos] << 24) | (file[pos + 1] << 16) | (file[pos + 2] << 8) | file[pos + 3];
            if (System.Text.Encoding.ASCII.GetString(file, pos + 4, 4) == type)
                return pos;
            pos += 12 + length;
        }
        throw new InvalidOperationException($"no {type} frame");
    }

    [Theory]
    [InlineData("IHDR")]
    [InlineData("PLTE")]
    [InlineData("IDAT")]
    public void a7_a_stale_crc_reaches_the_row_loop_only_with_repair_on(string chunk)
    {
        byte[] file = chunk == "PLTE" ? Palette4x4() : Rgba8(4, 4);
        int frame = FrameAt(file, chunk);
        int length = (file[frame] << 24) | (file[frame + 1] << 16) | (file[frame + 2] << 8) | file[frame + 3];
        switch (chunk)
        {
            case "IHDR":
                file[frame + 8 + 7] = 3; // height 4 -> 3
                break;
            case "PLTE":
                file[frame + 8] ^= 0x40;
                break;
            default:
                file[frame + 8 + (length / 2)] ^= 0x5A;
                break;
        }

        var (repairedVerdict, repaired) = EvaluatePng(WithSelector(3, file));
        Assert.NotNull(repaired);
        Assert.True(repaired.BeginSeen, "repair on: the codec never reached its row loop");
        Assert.Equal(FuzzKind.Pass, repairedVerdict.Kind);

        var (refusedVerdict, refused) = EvaluatePng(WithSelector(0, file));
        Assert.NotNull(refused);
        Assert.False(refused.BeginSeen, "repair off: the stale CRC was not refused");
        Assert.Equal(FuzzKind.Pass, refusedVerdict.Kind);
    }

    [Fact]
    public void a7_repair_returns_a_valid_png_byte_identical()
    {
        foreach (byte[] file in new[] { Rgba8(4, 4), Rgba8(33, 17), Palette4x4() })
            Assert.Equal(file, PngCrcRepair.Repair(file));
    }

    [Fact]
    public void a7_repair_rewrites_stale_crcs_and_leaves_what_the_reader_would_not_read()
    {
        byte[] valid = Rgba8(4, 4);

        byte[] stale = (byte[])valid.Clone();
        stale[8 + 8 + 13] ^= 0xFF;
        Assert.Equal(valid, PngCrcRepair.Repair(stale));

        byte[] truncated = (byte[])stale.Clone();
        truncated = truncated[..^3];
        byte[] repairedTruncated = PngCrcRepair.Repair(truncated);
        Assert.Equal(truncated.Length, repairedTruncated.Length);
        Assert.Equal(valid[..(valid.Length - 12)], repairedTruncated[..(valid.Length - 12)]);
        Assert.Equal(truncated[^9..], repairedTruncated[^9..]);

        byte[] huge = [.. valid, 0xFF, 0xFF, 0xFF, 0xFF, (byte)'t', (byte)'E', (byte)'X', (byte)'t', 1, 2, 3, 4, 5, 6, 7, 8];
        Assert.Equal(huge, PngCrcRepair.Repair(huge));

        byte[] staleThenHuge = (byte[])huge.Clone();
        staleThenHuge[8 + 8 + 13] ^= 0xFF;
        byte[] repairedHuge = PngCrcRepair.Repair(staleThenHuge);
        Assert.Equal(huge, repairedHuge);
    }

    [Fact]
    public void a7_repair_leaves_an_input_shorter_than_20_bytes_unchanged_and_never_throws()
    {
        for (int length = 0; length < 20; length++)
        {
            byte[] fromSignature = [.. PngFixture.Signature, .. Enumerable.Repeat((byte)0xA5, 20)];
            byte[] input = fromSignature[..length];
            Assert.Equal(input, PngCrcRepair.Repair(input));

            byte[] zeros = new byte[length];
            Assert.Equal(zeros, PngCrcRepair.Repair(zeros));
        }

        byte[] valid = Rgba8(5, 5);
        for (int length = 0; length <= valid.Length; length++)
            Assert.Equal(length, PngCrcRepair.Repair(valid.AsSpan(0, length)).Length);

        uint state = 88172645;
        for (int round = 0; round < 3000; round++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            var junk = new byte[(int)(state % 200)];
            for (int i = 0; i < junk.Length; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                junk[i] = (byte)(state % 5 == 0 ? 0xFF : state);
            }
            Assert.Equal(junk.Length, PngCrcRepair.Repair(junk).Length);
        }
    }

    // ---------------------------------------------------------------- A8

    private static string TempFile(byte[] content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"fuzz-acceptance-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, content);
        return path;
    }

    [Theory]
    [InlineData("png-decode", 0, "pass")]
    [InlineData("self-test-crash", 1, "crash")]
    [InlineData("self-test-overcap", 1, "overcap")]
    [InlineData("self-test-contract", 1, "contract")]
    public void a8_replay_prints_one_verdict_line_and_exits_by_kind(string target, int exitCode, string kind)
    {
        string path = TempFile(target == "png-decode" ? WithSelector(3, Rgba8(4, 4)) : [1]);
        try
        {
            var (exit, stdout, _) = Cli(["replay", target, path]);

            Assert.Equal(exitCode, exit);
            string line = Assert.Single(
                stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            );
            using JsonDocument verdict = JsonDocument.Parse(line);
            Assert.Equal(kind, verdict.RootElement.GetProperty("kind").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void a8_bad_usage_and_unknown_targets_exit_2()
    {
        string path = TempFile([1]);
        string missing = Path.Combine(Path.GetTempPath(), $"fuzz-acceptance-missing-{Guid.NewGuid():N}.bin");
        try
        {
            string[][] bad =
            [
                [],
                ["bogus"],
                ["replay"],
                ["replay", "png-decode"],
                ["replay", "nope", path],
                ["replay", "png-decode", missing],
                ["run"],
                ["run=nope"],
                ["run", "nope"],
            ];
            foreach (string[] args in bad)
            {
                Assert.Equal(2, Cli(args, _ => { }).Exit);
                Assert.Equal(2, Cli(args).Exit);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void a8_both_run_forms_select_the_campaign_mode()
    {
        var calls = new List<string>();

        Assert.Equal(0, Cli(["run=png-decode"], calls.Add).Exit);
        Assert.Equal(0, Cli(["run", "png-decode"], calls.Add).Exit);
        Assert.Equal(0, Cli(["run=self-test-crash"], calls.Add).Exit);

        Assert.Equal(new[] { "png-decode", "png-decode", "self-test-crash" }, calls);
    }

    // ---------------------------------------------------------------- A9

    [Fact]
    public void a9_the_replay_theory_has_one_row_per_committed_input_and_runs_on_every_push()
    {
        int committed = FuzzTargets
            .All.Where(t => !t.SelfTest)
            .Sum(t =>
                new[] { "corpus", "repros" }.Sum(part =>
                    Directory
                        .EnumerateFiles(VerificationAssets.Path($"fuzz/{t.Id}/{part}"))
                        .Count(f => !Path.GetFileName(f).StartsWith('.'))
                )
            );
        Assert.True(committed > 0);

        var rows = FuzzReplayTests.CommittedInputs().ToList();

        Assert.Equal(committed, rows.Count);
        Assert.All(rows, row => Assert.Null(row.Skip));
        Assert.All(rows, row => Assert.False(FuzzTargets.Find(row.Data.Split('/')[0])!.SelfTest, row.Data));
        Assert.Contains(
            typeof(FuzzReplayTests).GetCustomAttributes(typeof(TraitAttribute), false).Cast<TraitAttribute>(),
            t => t.Name == "Category" && t.Value == "Fuzz"
        );
        string workflow = File.ReadAllText(
            Path.Combine(VerificationAssets.LocateRoot(), "..", "..", "..", ".github", "workflows", "portable-tests.yml")
        );
        Assert.DoesNotContain("--filter-not-trait \"Category=Fuzz\"", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void a9_a_committed_input_that_does_not_pass_fails_its_row()
    {
        string store = Path.Combine(Path.GetTempPath(), $"fuzz-store-{Guid.NewGuid():N}");
        string repros = Path.Combine(store, "self-test-crash", "repros");
        FuzzTarget crash = FuzzTargets.Find("self-test-crash") ?? throw new InvalidOperationException("no self-test-crash");
        FuzzTarget bare = FuzzTargets.All.First(t => t.SelfTest && t.Id != crash.Id);
        Directory.CreateDirectory(repros);
        try
        {
            File.WriteAllBytes(Path.Combine(repros, "empty"), []);
            File.WriteAllBytes(Path.Combine(repros, "crash-input"), [1, 2, 3]);

            List<TheoryDataRow<string>> rows = [.. FuzzReplayTests.CommittedInputs(store, [crash, bare])];

            Assert.Equal(
                ["self-test-crash/repros/crash-input", "self-test-crash/repros/empty", bare.Id],
                rows.Select(row => row.Data)
            );
            Assert.Equal([null, null, "no committed inputs"], rows.Select(row => row.Skip));
            FuzzReplayTests.Replay(store, "self-test-crash/repros/empty");
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => FuzzReplayTests.Replay(store, "self-test-crash/repros/crash-input"));
        }
        finally
        {
            Directory.Delete(store, recursive: true);
        }
        Assert.False(Directory.Exists(VerificationAssets.Path("fuzz/self-test-crash")));
    }

    // ---------------------------------------------------------------- A19

    [Fact]
    public void a19_the_register_holds_the_png_decode_asset_with_every_field()
    {
        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.png-decode");

        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal(new[] { "R3", "R11" }, asset.RequirementIds);
        Assert.Equal("fuzz/README.md", asset.OwningDoc);
        Assert.Equal("fuzz/png-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/README.md")));
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/png-decode/png-decode.dict")));
        Assert.True(Directory.Exists(VerificationAssets.Path("fuzz/png-decode/corpus")));
        Assert.True(Directory.Exists(VerificationAssets.Path("fuzz/png-decode/repros")));
    }

    [Theory]
    [InlineData("complete", null)]
    [InlineData("no directory", "directory")]
    [InlineData("no corpus", "corpus/")]
    [InlineData("no repros", "repros/")]
    [InlineData("no dictionary", "dictionary")]
    [InlineData("not registered", "register asset")]
    [InlineData("missing source", "source path")]
    [InlineData("corpus over 8 MiB", "8 MiB")]
    [InlineData("corpus at 8 MiB", null)]
    public void a19_the_store_guard_fails_for_each_missing_part(string row, string? fragment)
    {
        string root = Path.Combine(Path.GetTempPath(), $"fuzz-acceptance-store-{Guid.NewGuid():N}");
        try
        {
            string repository = Path.Combine(root, "repo");
            string storeRoot = Path.Combine(root, "fuzz");
            string store = Path.Combine(storeRoot, "t");
            Directory.CreateDirectory(Path.Combine(repository, "src", "dir"));
            File.WriteAllText(Path.Combine(repository, "src", "a.cs"), "");
            Directory.CreateDirectory(Path.Combine(store, "corpus"));
            Directory.CreateDirectory(Path.Combine(store, "repros"));
            File.WriteAllBytes(Path.Combine(store, "corpus", "seed"), [1]);
            File.WriteAllText(Path.Combine(store, "t.dict"), "\"IHDR\"\n");
            string[] registered = ["fuzz.t"];
            string[] sources = ["src/a.cs", "src/dir"];

            switch (row)
            {
                case "no directory":
                    Directory.Delete(store, recursive: true);
                    break;
                case "no corpus":
                    Directory.Delete(Path.Combine(store, "corpus"), recursive: true);
                    break;
                case "no repros":
                    Directory.Delete(Path.Combine(store, "repros"));
                    break;
                case "no dictionary":
                    File.Delete(Path.Combine(store, "t.dict"));
                    break;
                case "not registered":
                    registered = ["fuzz.other"];
                    break;
                case "missing source":
                    sources = ["src/a.cs", "src/gone.cs"];
                    break;
                case "corpus over 8 MiB":
                    File.WriteAllBytes(Path.Combine(store, "corpus", "seed"), new byte[(8 * MiB) + 1]);
                    break;
                case "corpus at 8 MiB":
                    File.WriteAllBytes(Path.Combine(store, "corpus", "seed"), new byte[8 * MiB]);
                    break;
            }
            var target = new FuzzTarget("t", [], sources, new FuzzBudgets(1, 1, 1, 1), "t.dict", false, (_, _) => { });

            IReadOnlyList<string> problems = FuzzStoreTests.CheckStore(storeRoot, repository, registered, target);

            if (fragment is null)
            {
                Assert.Empty(problems);
                return;
            }
            string problem = Assert.Single(problems);
            Assert.Contains(fragment, problem, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
