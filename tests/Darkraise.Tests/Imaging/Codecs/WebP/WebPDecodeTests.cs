using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;
using PixelBuffer = Darkraise.Imaging.Testing.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// Decodes through WebPCodec. Hand-built frames are solid VP8L images; each delivered frame is read as a grid of one
// letter per pixel, rows separated by spaces: G green, R red, B blue, M magenta (the ANIM background), '.' transparent
// (0, 0, 0, 0), b the half-transparent blue (100, 50, 255, 200) as stored, and its BlendPixelNonPremult results over
// red x (133, 39, 199, 255), over green y (78, 94, 199, 255) and over transparent t (99, 49, 254, 200). For b (alpha
// 200) over an opaque colour: dst_factor_a = (255 * 56) >> 8 = 55, blend_a = 255, scale = 2^24 / 255 = 65793, and each
// channel is ((100|50|255) * 200 + dst * 55) * 65793 >> 24: red 34025 -> 133, 10000 -> 39, 51000 -> 199. Over
// transparent: blend_a = 200, scale = 83886, so 100 -> 99, 50 -> 49, 255 -> 254.
public sealed class WebPDecodeTests
{
    private static readonly IImageCodec Codec = new WebPCodec();

    private static readonly (byte R, byte G, byte B, byte A) Green = (0, 255, 0, 255);
    private static readonly (byte R, byte G, byte B, byte A) Red = (255, 0, 0, 255);
    private static readonly (byte R, byte G, byte B, byte A) Blue = (0, 0, 255, 255);
    private static readonly (byte R, byte G, byte B, byte A) HalfBlue = (100, 50, 255, 200);

    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static byte[] CorpusFile(string id) => File.ReadAllBytes(Corpus($"cases/{id}.webp"));

    // ---- building and reading -------------------------------------------------------------------------------------

    // A VP8L image of one colour: no transform, no colour cache, one group of five lone-symbol codes (no pixel bits).
    internal static byte[] Solid(int width, int height, (byte R, byte G, byte B, byte A) c) =>
        new Vp8LTestStream()
            .Header(width, height, alpha: c.A != 255)
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .TrivialGroup(green: c.G, red: c.R, blue: c.B, alpha: c.A)
            .ToArray();

    // A VP8L image whose green code has two symbols of length 2 (an incomplete set): invalid.
    private static byte[] InvalidCode(int width, int height) =>
        new Vp8LTestStream().Header(width, height).Bit(false).Bit(false).Bit(false).NormalCode(280, (0, 2), (1, 2)).ToArray();

    // An animated VP8X file whose ANIM background is opaque magenta, looping forever; metadata flags as given.
    private static WebPStreamBuilder Animation(int width, int height, byte extraFlags = 0) =>
        new WebPStreamBuilder()
            .Vp8X(width, height, animation: true, alpha: true, extraFlags: extraFlags)
            .Chunk("ANIM", [255, 0, 255, 255, 0, 0]);

    private static string Grid(Cap cap)
    {
        Assert.Equal(PixelFormat.Rgba8, cap.Header!.Format);
        var rows = new List<string>();
        for (int y = 0; y < cap.Height; y++)
        {
            var row = new char[cap.Width];
            for (int x = 0; x < cap.Width; x++)
            {
                ReadOnlySpan<byte> p = cap.Pixels.AsSpan((y * cap.Stride) + (x * 4), 4);
                row[x] = (p[0], p[1], p[2], p[3]) switch
                {
                    (0, 255, 0, 255) => 'G',
                    (255, 0, 0, 255) => 'R',
                    (0, 0, 255, 255) => 'B',
                    (255, 0, 255, 255) => 'M',
                    (0, 0, 0, 0) => '.',
                    (100, 50, 255, 200) => 'b',
                    (133, 39, 199, 255) => 'x',
                    (78, 94, 199, 255) => 'y',
                    (99, 49, 254, 200) => 't',
                    _ => '?',
                };
            }
            rows.Add(new string(row));
        }
        return string.Join(' ', rows);
    }

    // A width x height grid of one letter with squares of other letters drawn over it.
    private static string Canvas(int width, int height, char fill, params (int X, int Y, int W, int H, char C)[] squares)
    {
        char[][] rows = [.. Enumerable.Range(0, height).Select(_ => Enumerable.Repeat(fill, width).ToArray())];
        foreach ((int x, int y, int w, int h, char c) in squares)
            for (int r = y; r < y + h; r++)
            for (int k = x; k < x + w; k++)
                rows[r][k] = c;
        return string.Join(' ', rows.Select(r => new string(r)));
    }

    private static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return Codec.Identify(source, DecodeLimits.Default, Ct);
    }

    // libwebp's frames of a corpus case as Rgba8, from its 16-bit PAM references.
    private static List<byte[]> References(string id)
    {
        var frames = new List<byte[]>();
        for (int k = 0; File.Exists(Corpus($"references/{id}-{k}.pam")); k++)
        {
            PixelBuffer reference = PamFile.Read(Corpus($"references/{id}-{k}.pam"));
            byte[] rgba = new byte[4 * reference.Width * reference.Height];
            for (int y = 0; y < reference.Height; y++)
            for (int x = 0; x < reference.Width; x++)
            for (int c = 0; c < 4; c++)
                rgba[4 * (y * reference.Width + x) + c] = (byte)(reference.SampleAt(x, y, c) >> 8);
            frames.Add(rgba);
        }
        return frames;
    }

    private static void AssertPixels(string id, byte[] expected, Cap actual)
    {
        Assert.Equal(PixelFormat.Rgba8, actual.Header!.Format);
        Assert.Equal(expected.Length, actual.Pixels.Length);
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] != actual.Pixels[i])
                Assert.Fail(
                    $"{id} frame {actual.Index}: pixel ({i / 4 % actual.Width}, {i / 4 / actual.Width}) channel {i % 4} is {actual.Pixels[i]}, libwebp {expected[i]}"
                );
    }

    private static void AssertMatchesCorpus(string id, byte[] file)
    {
        List<byte[]> expected = References(id);
        Assert.NotEmpty(expected);
        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);
        Assert.Equal(expected.Count, info.FrameCount);
        Assert.Equal(expected.Count, frames.Count);
        for (int k = 0; k < frames.Count; k++)
            AssertPixels(id, expected[k], frames[k]);
    }

    private static void AssertOneWarning(ImageInfo info, string code)
    {
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(code, warning.Code);
    }

    // Identify, Decode of frame 0 and DecodeFrames agree on the frame count, the animation and the warnings.
    private static void AssertSameStructure(byte[] file, ImageInfo decodeFrames)
    {
        ImageInfo identified = Identify(file);
        (ImageInfo first, _) = DecodeOne(Codec, file);
        foreach (ImageInfo info in new[] { first, decodeFrames })
        {
            Assert.Equal(identified.FrameCount, info.FrameCount);
            Assert.Equal(identified.Animation is null, info.Animation is null);
            Assert.Equal(identified.Warnings, info.Warnings);
        }
    }

    private static JsonElement RecordRow(string row)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "tools", "conformance", "webp_ruling17.json")))
            dir = Path.GetDirectoryName(dir);
        string path = Path.Combine(
            dir ?? throw new DirectoryNotFoundException("no tools/conformance above the tests"),
            "tools",
            "conformance",
            "webp_ruling17.json"
        );
        using JsonDocument record = JsonDocument.Parse(File.ReadAllText(path));
        return record.RootElement.GetProperty(row).Clone();
    }

    // ---- compositing (A4) -----------------------------------------------------------------------------------------

    // Pairs: frame 0 green over the 6x2 canvas, frame 1 red at (0,0) 4x2 disposing as named, frame 2 the half blue at
    // (2,0) 4x2 (reaching the right edge) blending as named. With frame 1 disposed, anim_decode.c blends frame 2 only
    // where it lies outside frame 1's rectangle (FindBlendRangeAtRow): columns 2-3 keep b as stored, not t.
    // Edges: frame 0 green over 6x6, frame 1 red 2x2 at an edge, blended and disposed, frame 2 the half blue at (2,2).
    public static TheoryData<string> CompositingCases() =>
        ["blend0-dispose0", "blend1-dispose0", "blend0-dispose1", "blend1-dispose1", "left", "right", "top", "bottom"];

    [Theory]
    [MemberData(nameof(CompositingCases))]
    public void Blend_and_dispose_pairs(string name)
    {
        string[] expected;
        byte[] file;
        if (name.StartsWith("blend", StringComparison.Ordinal))
        {
            bool blend = name[5] == '1';
            bool dispose = name[^1] == '1';
            file = Animation(6, 2)
                .Frame(0, 0, 6, 2, Green, blend: false)
                .Frame(0, 0, 4, 2, Red, dispose: dispose)
                .Frame(2, 0, 4, 2, HalfBlue, blend: blend)
                .Build();
            string third = (blend, dispose) switch
            {
                (false, false) => "RRbbbb",
                (true, false) => "RRxxyy",
                (false, true) => "..bbbb",
                (true, true) => "..bbyy",
            };
            expected = ["GGGGGG GGGGGG", "RRRRGG RRRRGG", $"{third} {third}"];
        }
        else
        {
            (int x, int y) = name switch
            {
                "left" => (0, 2),
                "right" => (4, 2),
                "top" => (2, 0),
                _ => (2, 4),
            };
            file = Animation(6, 6)
                .Frame(0, 0, 6, 6, Green, blend: false)
                .Frame(x, y, 2, 2, Red, dispose: true)
                .Frame(2, 2, 2, 2, HalfBlue)
                .Build();
            expected =
            [
                Canvas(6, 6, 'G'),
                Canvas(6, 6, 'G', (x, y, 2, 2, 'R')),
                Canvas(6, 6, 'G', (x, y, 2, 2, '.'), (2, 2, 2, 2, 'y')),
            ];
        }

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(3, info.FrameCount);
        Assert.Empty(info.Warnings);
        Assert.Equal(expected, frames.Select(Grid));
        for (int k = 0; k < 3; k++)
            Assert.Equal(expected[k], Grid(DecodeOne(Codec, file, k).Frame));
    }

    // ---- recovery (A5, A6) ----------------------------------------------------------------------------------------

    // Frames of the four-frame animation: green, red at (0,0) 2x2, blue at (2,0) 2x2, the half blue at (0,0) 2x2.
    private static WebPStreamBuilder FourFrames() =>
        Animation(4, 2)
            .Frame(0, 0, 4, 2, Green, blend: false)
            .Frame(0, 0, 2, 2, Red)
            .Frame(2, 0, 2, 2, Blue)
            .Frame(0, 0, 2, 2, HalfBlue);

    [Fact]
    public void Cut_still_and_animation()
    {
        // A lossy still (VP8X, ICCP, ALPH, VP8) cut half way into its VP8 data: libwebp's WebPIDecGetRGB rows.
        const string still = "r17-l-still-vp8-half";
        byte[] stillFile = CorpusFile(still);
        int lastY = RecordRow("l").GetProperty("lastY").GetProperty(still).GetInt32();
        (ImageInfo stillInfo, List<Cap> stillFrames) = DecodeAll(Codec, stillFile);
        Cap only = Assert.Single(stillFrames);
        AssertPixels(still, References(still)[0], only);
        Assert.True(lastY > 0 && lastY < only.Height);
        Assert.All(only.Pixels.AsSpan(lastY * only.Stride).ToArray(), b => Assert.Equal(0, b));
        AssertOneWarning(stillInfo, WebPChunkWalker.TruncatedCode);
        AssertSameStructure(stillFile, stillInfo);

        // The animation cut inside frame 3's VP8L data keeps frames 0-2.
        WebPStreamBuilder builder = FourFrames();
        WebPStreamBuilder.BuiltChunk lastImage = builder.Find("VP8L", 3);
        byte[] cut = builder.Build(lastImage.Data + 6);
        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, cut);
        Assert.Equal(3, info.FrameCount);
        Assert.NotNull(info.Animation);
        Assert.Equal(new[] { "GGGG GGGG", "RRGG RRGG", "RRBB RRBB" }, frames.Select(Grid));
        AssertOneWarning(info, WebPChunkWalker.TruncatedCode);
        AssertSameStructure(cut, info);
    }

    [Fact]
    public void Corrupt_later_frame_is_counted()
    {
        WebPStreamBuilder builder = Animation(4, 2)
            .Frame(0, 0, 4, 2, Green, blend: false)
            .Frame(0, 0, 2, 2, Red, dispose: true)
            .BeginAnmf(2, 0, 2, 2, 100)
            .Chunk("VP8L", InvalidCode(2, 2))
            .EndAnmf()
            .Frame(2, 0, 2, 2, Blue);
        byte[] file = builder.Build();
        long anmf = builder.Find("ANMF", 2).Header;

        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);

        Assert.Equal(4, info.FrameCount);
        Assert.Equal(new[] { "GGGG GGGG", "RRGG RRGG", "..GG ..GG", "..BB ..BB" }, frames.Select(Grid));
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal("webp.corrupt-frame-data", warning.Code);
        Assert.StartsWith($"frame 2, ANMF chunk at byte {anmf}: ", warning.Message, StringComparison.Ordinal);
        Assert.Contains("Huffman code set is incomplete", warning.Message, StringComparison.Ordinal);

        // Only a decode that decoded frame 2 reports it.
        Assert.Empty(Identify(file).Warnings);
        Assert.Empty(DecodeOne(Codec, file, 1).Info.Warnings);
        (ImageInfo two, Cap frame2) = DecodeOne(Codec, file, 2);
        Assert.Equal("..GG ..GG", Grid(frame2));
        Assert.Equal(warning, Assert.Single(two.Warnings));
        Assert.Equal("..BB ..BB", Grid(DecodeOne(Codec, file, 3).Frame));
    }

    // A method-1 ALPH payload (no filter, no pre-processing) whose VP8L stream gives alpha 200 at one bit a pixel and
    // ends after `bytes` bytes. Its codes take 38 bits (three absent flags, a two-symbol green code of 19 bits, four
    // lone-symbol codes of 4), so the pixel data runs out at pixel 8 * bytes - 38.
    private static byte[] AlphaRunningOut(int bytes)
    {
        Vp8LTestStream stream = new Vp8LTestStream()
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .SimpleCode(200, 201)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0);
        while (stream.BitCount < 8 * bytes)
            stream.Bit(false);
        return [0x01, .. stream.ToArray()];
    }

    private static WebPFrameRecord FrameZero(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return WebPChunkWalker.Walk(source, DecodeLimits.Default, Ct).Frames[0];
    }

    // The file with its ALPH chunk's payload replaced, the RIFF size moved by the difference.
    private static byte[] WithAlph(byte[] file, byte[] alph)
    {
        WebPFrameRecord frame = FrameZero(file);
        int header = (int)frame.AlphaOffset - 8;
        int oldEnd = (int)frame.AlphaOffset + frame.AlphaSize + (frame.AlphaSize & 1);
        byte[] chunk = new WebPStreamBuilder().Chunk("ALPH", alph).Build()[12..];
        byte[] result = [.. file[..header], .. chunk, .. file[oldEnd..]];
        uint riff = (uint)(BitConverter.ToUInt32(file, 4) + chunk.Length - (oldEnd - header));
        BitConverter.TryWriteBytes(result.AsSpan(4), riff);
        return result;
    }

    [Fact]
    public void Cut_frame_with_failing_alph()
    {
        // 32x48, cut where libwebp emits 8 YUV rows (7 RGBA rows). libwebp decodes ALPH only as far as the VP8 row
        // loop asks, so a stream running out at pixel 322 (row 10) keeps the rows; one running out at pixel 26 (row 0)
        // fails the frame, as does a reserved bit in the ALPH header.
        const string probe = "r17-l-still-vp8-half";
        byte[] file = CorpusFile(probe);
        int lastY = RecordRow("l").GetProperty("lastY").GetProperty(probe).GetInt32();

        byte[] late = WithAlph(file, AlphaRunningOut(45));
        (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, late);
        byte[] expected = References(probe)[0];
        for (int i = 0; i < expected.Length; i += 4)
            expected[i + 3] = i / 4 / 32 < lastY ? (byte)200 : (byte)0;
        AssertPixels("late alpha failure", expected, Assert.Single(frames));
        AssertOneWarning(info, WebPChunkWalker.TruncatedCode);

        byte[] early = AlphaRunningOut(8);
        Assert.Throws<MalformedFileException>(() => DecodeAll(Codec, WithAlph(file, early)));
        byte[] reserved = AlphaRunningOut(45);
        reserved[0] |= 0xc0;
        Assert.Throws<MalformedFileException>(() => DecodeAll(Codec, WithAlph(file, reserved)));

        // Frame 0 of an animation holding the same ALPH and cut VP8 data.
        WebPFrameRecord still = FrameZero(file);
        uint declared = BitConverter.ToUInt32(file, (int)still.ImageOffset - 4);
        uint anmfSize = (uint)(16 + 8 + early.Length + (early.Length & 1) + 8 + declared + (declared & 1));
        byte[] animation = Animation(32, 48)
            .RiffSize((uint)(4 + (Animation(32, 48).Build().Length - 12) + 8 + anmfSize))
            .BeginAnmf(0, 0, 32, 48, 100)
            .Chunk("ALPH", early)
            .Chunk("VP8 ", file.AsSpan((int)still.ImageOffset), pad: false, declaredSize: declared)
            .EndAnmf(anmfSize)
            .Build();
        Assert.True(FrameZero(animation).CutOff);
        Assert.Throws<MalformedFileException>(() => DecodeAll(Codec, animation));
    }

    // ---- refusals and frame 0 (A7) --------------------------------------------------------------------------------

    // An animation whose frame 0 is a VP8L chunk holding only the first bytes of a corpus still's payload, declaring
    // the still's size: the input ends inside frame 0's image data.
    private static byte[] AnimationCutInFrameZero(string stillId, out (int Width, int Height) size)
    {
        byte[] still = CorpusFile(stillId);
        using IByteSource source = ByteSource.FromMemory(still);
        WebPFile walked = WebPChunkWalker.Walk(source, DecodeLimits.Default, Ct);
        WebPFrameRecord frame = walked.Frames[0];
        Assert.True(frame.CutOff && frame.Lossless);
        uint declared = BitConverter.ToUInt32(still, (int)frame.ImageOffset - 4);
        size = (frame.Width, frame.Height);
        uint anmfSize = 16 + 8 + declared + (declared & 1);
        uint riffSize = (uint)(4 + (Animation(frame.Width, frame.Height).Build().Length - 12) + 8 + anmfSize);
        return Animation(frame.Width, frame.Height)
            .RiffSize(riffSize)
            .BeginAnmf(0, 0, frame.Width, frame.Height, 100)
            .Chunk("VP8L", still.AsSpan((int)frame.ImageOffset, frame.ImageSize), pad: false, declaredSize: declared)
            .EndAnmf(anmfSize)
            .Build();
    }

    public static TheoryData<string> Sevens() =>
        [
            "r17-m-vp8l-invalid-code",
            "r17-m-vp8l-short",
            "r17-m-vp8-short",
            "r17-m-vp8-partition0-overrun",
            "not-riff",
            "not-webp",
            "r17-l-still-vp8x",
            "no-image",
            "frame0-header-cut",
            "frame0-corrupt",
            "r17-o-header-bad",
            "r17-o-short-payload",
            "r17-o-sub-overrun",
            "r17-c-unknown-anmf-before",
            "vp8-inter",
            "vp8-version4",
            "vp8l-version1",
            "r17-o-no-bitstream",
            "r17-o-size-differs",
            "r17-n-still-overrun",
            "frame0-data-cut",
            "vp8l-below-eighth",
        ];

    [Theory]
    [MemberData(nameof(Sevens))]
    public void Refusals_and_frame_zero(string name)
    {
        switch (name)
        {
            case "r17-o-no-bitstream":
            {
                // Three ANMF chunks, the second with no bitstream: two frames, no warning.
                byte[] file = CorpusFile(name);
                AssertMatchesCorpus(name, file);
                (ImageInfo info, _) = DecodeAll(Codec, file);
                Assert.Equal(2, info.FrameCount);
                Assert.Empty(info.Warnings);
                return;
            }
            case "r17-o-size-differs" or "r17-n-still-overrun":
            {
                byte[] file = CorpusFile(name);
                AssertMatchesCorpus(name, file);
                Assert.Empty(DecodeAll(Codec, file).Info.Warnings);
                return;
            }
            case "frame0-data-cut":
            {
                const string probe = "r17-l-still-vp8l-half";
                byte[] file = AnimationCutInFrameZero(probe, out _);
                (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, file);
                Assert.Equal(1, info.FrameCount);
                Assert.NotNull(info.Animation);
                AssertOneWarning(info, WebPChunkWalker.TruncatedCode);
                AssertPixels(name, References(probe)[0], Assert.Single(frames));
                return;
            }
        }

        (byte[] refused, Type expected) = name switch
        {
            "not-riff" => ("JUNK\x04\0\0\0WEBP"u8.ToArray(), typeof(MalformedFileException)),
            "not-webp" => (Replace(new WebPStreamBuilder().Vp8L(4, 4).Build(), 8, "WEBX"u8), typeof(MalformedFileException)),
            "no-image" => (new WebPStreamBuilder().Vp8X(4, 4).Unknown().Build(), typeof(MalformedFileException)),
            "frame0-header-cut" => (
                Animation(4, 2).Frame(0, 0, 4, 2, Green).Build(Animation(4, 2).Build().Length + 8 + 16 + 8 + 3),
                typeof(MalformedFileException)
            ),
            "frame0-corrupt" => (
                Animation(2, 2)
                    .BeginAnmf(0, 0, 2, 2, 100)
                    .Chunk("VP8L", InvalidCode(2, 2))
                    .EndAnmf()
                    .Frame(0, 0, 2, 2, Red)
                    .Build(),
                typeof(MalformedFileException)
            ),
            "vp8-inter" => (
                Still("VP8 ", WebPStreamBuilder.Vp8Payload(4, 4, interFrame: true)),
                typeof(UnsupportedFormatException)
            ),
            "vp8-version4" => (Still("VP8 ", WebPStreamBuilder.Vp8Payload(4, 4, version: 4)), typeof(UnsupportedFormatException)),
            "vp8l-below-eighth" => (BelowAnEighth(), typeof(MalformedFileException)),
            "vp8l-version1" => (
                Still("VP8L", WebPStreamBuilder.Vp8LPayload(4, 4, version: 1)),
                typeof(UnsupportedFormatException)
            ),
            _ => (CorpusFile(name), typeof(MalformedFileException)),
        };

        Assert.IsType(expected, Record.Exception(() => DecodeOne(Codec, refused)));
        Assert.IsType(expected, Record.Exception(() => DecodeAll(Codec, refused)));
    }

    // A VP8L still whose whole (decodable) bitstream is under an eighth of the size its cut chunk declares: libwebp's
    // incremental decoder waits for more data (idec_dec.c DecodeVP8LHeader) and gives no picture.
    private static byte[] BelowAnEighth()
    {
        byte[] payload = Solid(4, 4, Red);
        uint declared = (uint)(8 * payload.Length + 8);
        return new WebPStreamBuilder()
            .RiffSize(4 + 8 + declared)
            .Chunk("VP8L", payload, pad: false, declaredSize: declared)
            .Build();
    }

    private static byte[] Still(string fourCc, byte[] payload) => new WebPStreamBuilder().Chunk(fourCc, payload).Build();

    private static byte[] Replace(byte[] file, int at, ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(file.AsSpan(at));
        return file;
    }

    // ---- frame selection, region and format (A11) -----------------------------------------------------------------

    private sealed class BgraSink(Cap cap) : IFormatChoosingSink
    {
        private readonly CapSink _inner = new(cap);

        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
        {
            Assert.Equal(PixelFormat.Rgba8, native);
            Assert.Contains(PixelFormat.Bgra8, available);
            return PixelFormat.Bgra8;
        }

        public void Begin(ImageHeader header) => _inner.Begin(header);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            _inner.WriteRows(plane, y, rowCount, rows, stride);
    }

    [Fact]
    public void Frame_selection_and_region()
    {
        byte[] file = FourFrames().Build();
        string[] all = ["GGGG GGGG", "RRGG RRGG", "RRBB RRBB", "xxBB xxBB"];
        Assert.Equal(all, DecodeAll(Codec, file).Frames.Select(Grid));

        // From frame 2 on.
        (_, List<Cap> fromTwo) = DecodeAll(Codec, file, new DecodeRequest { Frame = 2 });
        Assert.Equal(new[] { 2, 3 }, fromTwo.Select(f => f.Index));
        Assert.Equal(all[2..], fromTwo.Select(Grid));
        Assert.All(fromTwo, f => Assert.Equal(TimeSpan.FromMilliseconds(100), f.Delay));

        // A sink that stops at frame 3 gets frame 2 only.
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var stopping = new FrameCollector { StopAt = 3 };
            Codec.DecodeFrames(source, new DecodeRequest { Frame = 2 }, stopping, Ct);
            Assert.Equal("RRBB RRBB", Grid(Assert.Single(stopping.Frames)));
            Assert.Equal(new[] { "begin 2", "rows 2 0+2", "begin 3" }, stopping.Log);
        }

        // A region crops every frame.
        (_, List<Cap> cropped) = DecodeAll(Codec, file, new DecodeRequest { Region = new RectI(1, 1, 2, 1) });
        Assert.All(cropped, f => Assert.Equal(new RectI(1, 1, 2, 1), f.Header!.Extent));
        Assert.Equal(new[] { "GG", "RG", "RB", "xB" }, cropped.Select(Grid));

        // A still: one frame, no animation, delay zero.
        byte[] still = Still("VP8L", Solid(3, 2, Red));
        (ImageInfo stillInfo, List<Cap> stillFrames) = DecodeAll(Codec, still);
        Assert.Equal(1, stillInfo.FrameCount);
        Assert.Null(stillInfo.Animation);
        Assert.Equal(TimeSpan.Zero, Assert.Single(stillFrames).Delay);
        Assert.Equal("RRR RRR", Grid(stillFrames[0]));

        // Bgra8 through IFormatChoosingSink: the Rgba8 rows with red and blue swapped.
        for (int k = 0; k < 4; k++)
        {
            Cap rgba = DecodeOne(Codec, file, k).Frame;
            var bgra = new Cap { Index = k };
            using IByteSource source = ByteSource.FromMemory(file);
            Codec.Decode(source, new DecodeRequest { Frame = k }, new BgraSink(bgra), Ct);
            Assert.Equal(PixelFormat.Bgra8, bgra.Header!.Format);
            byte[] swapped = [.. rgba.Pixels];
            for (int i = 0; i < swapped.Length; i += 4)
                (swapped[i], swapped[i + 2]) = (swapped[i + 2], swapped[i]);
            Assert.Equal(swapped, bgra.Pixels);
        }
    }

    // ---- truncation points (A35) ----------------------------------------------------------------------------------

    // Row (l): every probe libwebp answered (the stills: its rows or its refusal), and the animation cuts it refuses
    // (excluded), rebuilt by hand: cut inside frame 2's ANMF header, between frames 1 and 2, inside frame 0's, 1's and
    // 2's image data, and inside an XMP chunk after the last frame.
    public static TheoryData<string> TruncationPoints()
    {
        var data = new TheoryData<string>();
        foreach (JsonElement probe in RecordRow("l").GetProperty("probes").EnumerateArray())
            if (probe.GetString()!.StartsWith("r17-l-still-", StringComparison.Ordinal))
                data.Add(probe.GetString()!);
        foreach (string cut in new[] { "anmf-header", "between", "frame0-data", "frame1-data", "frame2-data", "meta" })
            data.Add($"anim-{cut}");
        return data;
    }

    [Theory]
    [MemberData(nameof(TruncationPoints))]
    public void Truncation_points_end_to_end(string id)
    {
        if (id.StartsWith("r17-", StringComparison.Ordinal))
        {
            byte[] still = CorpusFile(id);
            JsonElement outcome = RecordRow("l").GetProperty("outcomes").GetProperty(id);
            if (outcome.GetProperty("exit").GetInt32() != 0)
            {
                Assert.Throws<MalformedFileException>(() => Identify(still));
                Assert.Throws<MalformedFileException>(() => DecodeOne(Codec, still));
                Assert.Throws<MalformedFileException>(() => DecodeAll(Codec, still));
                return;
            }

            (ImageInfo info, List<Cap> frames) = DecodeAll(Codec, still);
            Assert.Equal(outcome.GetProperty("frames").GetInt32(), info.FrameCount);
            AssertPixels(id, References(id)[0], Assert.Single(frames));
            AssertOneWarning(info, WebPChunkWalker.TruncatedCode);
            AssertSameStructure(still, info);
            Assert.Equal(Identify(still).IccProfile, info.IccProfile);
            return;
        }

        byte[] file;
        string[] expected;
        if (id == "anim-frame0-data")
        {
            file = AnimationCutInFrameZero("r17-l-still-vp8l-half", out _);
            expected = [];
        }
        else
        {
            const byte Xmp = 0x04;
            WebPStreamBuilder builder = Animation(4, 2, extraFlags: Xmp)
                .Frame(0, 0, 4, 2, Green, blend: false)
                .Frame(0, 0, 2, 2, Red)
                .Frame(2, 0, 2, 2, Blue)
                .Chunk("XMP ", new byte[40]);
            WebPStreamBuilder.BuiltChunk anmf2 = builder.Find("ANMF", 2);
            (long cutAt, int kept) = id switch
            {
                "anim-anmf-header" => (anmf2.Data + 7, 2),
                "anim-between" => (anmf2.Header, 2),
                "anim-frame1-data" => (builder.Find("VP8L", 1).Data + 6, 1),
                "anim-frame2-data" => (builder.Find("VP8L", 2).Data + 6, 2),
                _ => (builder.Find("XMP ").Data + 20, 3),
            };
            file = builder.Build(cutAt);
            expected = new[] { "GGGG GGGG", "RRGG RRGG", "RRBB RRBB" }[..kept];
        }

        (ImageInfo animInfo, List<Cap> animFrames) = DecodeAll(Codec, file);
        Assert.NotNull(animInfo.Animation);
        AssertOneWarning(animInfo, WebPChunkWalker.TruncatedCode);
        AssertSameStructure(file, animInfo);
        Assert.Null(animInfo.Xmp);
        if (expected.Length > 0)
        {
            Assert.Equal(expected.Length, animInfo.FrameCount);
            Assert.Equal(expected, animFrames.Select(Grid));
        }
        else
        {
            Assert.Equal(1, animInfo.FrameCount);
            AssertPixels(id, References("r17-l-still-vp8l-half")[0], Assert.Single(animFrames));
        }
    }

    // The pooled canvas and a caller's buffer come with the bytes of an earlier picture.
    [Theory]
    [MemberData(nameof(TruncationPoints))]
    public void A_cut_still_shows_nothing_of_the_memory_it_decodes_into(string id)
    {
        if (!id.StartsWith("r17-", StringComparison.Ordinal) || RecordRow("l").GetProperty("outcomes").GetProperty(id).GetProperty("exit").GetInt32() != 0)
            return;
        byte[] still = CorpusFile(id);
        ImageInfo info = Identify(still);
        int bytes = info.Width * info.Height * 4;
        var held = new List<byte[]>();
        for (int i = 0; i < 64; i++)
        {
            byte[] dirty = CodecBuffers.Rent(bytes);
            dirty.AsSpan().Fill(0xA5);
            held.Add(dirty);
        }
        held.ForEach(CodecBuffers.Return);

        (_, List<Cap> frames) = DecodeAll(Codec, still);

        AssertPixels(id, References(id)[0], Assert.Single(frames));
    }

    // ---- limits (A8's decode clauses) -----------------------------------------------------------------------------

    private static byte[] ManyFrames(int count, int width, int height)
    {
        WebPStreamBuilder builder = Animation(width, height);
        for (int k = 0; k < count; k++)
            builder.Frame(0, 0, width, height, k % 2 == 0 ? Green : Red, blend: false);
        return builder.Build();
    }

    private static bool Decodes(byte[] file, int frame, long limit)
    {
        try
        {
            DecodeOne(Codec, file, frame, new DecodeLimits { MaxDecompressedBytes = limit });
            return true;
        }
        catch (LimitExceededException)
        {
            return false;
        }
    }

    // The smallest MaxDecompressedBytes under which frame 0 decodes.
    private static long SmallestLimit(byte[] file)
    {
        long low = 0;
        long high = 64L << 20;
        while (low + 1 < high)
        {
            long mid = (low + high) / 2;
            if (Decodes(file, 0, mid))
                high = mid;
            else
                low = mid;
        }
        return high;
    }

    [Fact]
    public void Decode_buffers_charged()
    {
        // The smallest limit frame 0 of a 16x16 animation decodes under: its canvas, its rectangle and its working
        // buffers. Each later frame adds its rectangle (1,024 bytes) for good; its working buffers end with it.
        const int Rect = 16 * 16 * 4;
        byte[] file = ManyFrames(20, 16, 16);
        long frameZero = SmallestLimit(file);
        long limit = frameZero + 5 * Rect;
        Assert.True(Decodes(file, 5, limit));
        Assert.False(Decodes(file, 6, limit));
        Assert.True(Decodes(file, 6, limit + Rect));

        // DecodeFrames delivers frames 0-5; frame 6's working buffers (at least its rectangle, so its rectangle alone
        // still fits) are refused by its decoder before they exist, and the frame receives no row.
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var collector = new FrameCollector();
            Assert.Throws<LimitExceededException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest { Limits = new() { MaxDecompressedBytes = limit } }, collector, Ct)
            );
            Assert.Equal(7, collector.Frames.Count);
            Assert.All(collector.Frames.Take(6), f => Assert.Equal(16, f.Rows));
            Assert.Equal(0, collector.Frames[6].Rows);
        }

        // A 256x256 frame after a 1x1 one: its rectangle alone passes what is left, so it is refused before its
        // decoder exists or the sink sees it.
        byte[] growing = Animation(256, 256).Frame(0, 0, 1, 1, Red).Frame(0, 0, 256, 256, Green, blend: false).Build();
        long first = SmallestLimit(growing);
        using (IByteSource source = ByteSource.FromMemory(growing))
        {
            var collector = new FrameCollector();
            WebPCodec.BitstreamDecodersCreated = 0;
            Assert.Throws<LimitExceededException>(() =>
                Codec.DecodeFrames(
                    source,
                    new DecodeRequest { Limits = new() { MaxDecompressedBytes = first + 1024 } },
                    collector,
                    Ct
                )
            );
            Assert.Single(collector.Frames);
            Assert.Equal(1, WebPCodec.BitstreamDecodersCreated);
        }

        // The canvas alone past the limit: refused before any canvas-sized allocation.
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            Assert.False(Decodes(file, 0, 16 * 16 * 4 - 1));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.DoesNotContain(requested, bytes => bytes >= Rect);

        // Frame 0 of 500 frames whose rectangles together pass the limit.
        byte[] five = ManyFrames(500, 16, 16);
        Assert.True(Decodes(five, 0, frameZero + 10 * Rect));
        using (IByteSource source = ByteSource.FromMemory(five))
            Assert.Throws<LimitExceededException>(() =>
                Codec.DecodeFrames(
                    source,
                    new DecodeRequest { Limits = new() { MaxDecompressedBytes = frameZero + 10 * Rect } },
                    new NullFrames(),
                    Ct
                )
            );
    }

    [Fact]
    public void Full_canvas_frames_under_default_limits()
    {
        // 100 lossless 1920x1080 frames: 829,440,000 bytes of rectangles under the 2 GiB default.
        byte[] file = ManyFrames(100, 1920, 1080);
        using IByteSource source = ByteSource.FromMemory(file);
        var counted = new CountingFrames();
        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest(), counted, Ct);
        Assert.Equal(100, info.FrameCount);
        Assert.Equal(100, counted.Frames);
        Assert.Equal(100L * 1080, counted.Rows);
    }

    private sealed class CountingFrames : IFrameSink, IPixelSink
    {
        public int Frames { get; private set; }
        public long Rows { get; private set; }

        public IPixelSink BeginFrame(int index, TimeSpan delay)
        {
            Frames++;
            return this;
        }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => Rows += rowCount;
    }

    [Fact]
    public void Canvas_past_array_max_length()
    {
        // Row (p): libwebp accepts a VP8X canvas side up to 2^24, so a 32,768 x 16,385 canvas is reachable. Its
        // Rgba8 buffer (2,147,614,720 bytes) passes Array.MaxLength (2,147,483,591) whatever the limits say.
        Assert.True(RecordRow("p").GetProperty("maxSide").GetProperty("canvas").GetInt32() > 32_768);
        byte[] file = Animation(32_768, 16_385).Frame(0, 0, 1, 1, Red).Build();
        var unlimited = new DecodeLimits
        {
            MaxWidth = int.MaxValue,
            MaxHeight = int.MaxValue,
            MaxPixels = long.MaxValue,
            MaxDecompressedBytes = long.MaxValue,
        };
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            Assert.Throws<LimitExceededException>(() => DecodeOne(Codec, file, 0, unlimited));
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Throws<LimitExceededException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest { Limits = unlimited }, new NullFrames(), Ct)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.DoesNotContain(requested, bytes => bytes >= Array.MaxLength);
    }

    // ---- cancellation ---------------------------------------------------------------------------------------------

    [Fact]
    public void Composite_cancellation()
    {
        // Frame 1 (2x600, the half blue) blends over frame 0: a Composite check at rows 0, 256 and 512.
        byte[] file = Animation(4, 600).Frame(0, 0, 4, 600, Green, blend: false).Frame(0, 0, 2, 600, HalfBlue).Build();
        var seen = new List<(WebPCheckpoint, long)>();
        WebPCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint is WebPCheckpoint.Frame or WebPCheckpoint.Composite)
                seen.Add((checkpoint, value));
        };
        try
        {
            DecodeAll(Codec, file);
            Assert.Equal(
                new[]
                {
                    (WebPCheckpoint.Frame, 0L),
                    (WebPCheckpoint.Frame, 1L),
                    (WebPCheckpoint.Composite, 0L),
                    (WebPCheckpoint.Composite, 256L),
                    (WebPCheckpoint.Composite, 512L),
                },
                seen
            );

            // Cancelled at the second blend check: the third throws.
            seen.Clear();
            using var cancellation = new CancellationTokenSource();
            WebPCheckpoints.Hook = (checkpoint, value) =>
            {
                seen.Add((checkpoint, value));
                if (checkpoint == WebPCheckpoint.Composite && value == 256)
                    cancellation.Cancel();
            };
            using IByteSource source = ByteSource.FromMemory(file);
            Assert.Throws<OperationCanceledException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), cancellation.Token)
            );
            Assert.Equal((WebPCheckpoint.Composite, 256L), seen[^1]);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }
}

// Adds an ANMF holding a solid VP8L frame, 100 ms long.
internal static class WebPDecodeTestFrames
{
    internal static WebPStreamBuilder Frame(
        this WebPStreamBuilder builder,
        int x,
        int y,
        int width,
        int height,
        (byte R, byte G, byte B, byte A) colour,
        bool blend = true,
        bool dispose = false
    ) =>
        builder
            .BeginAnmf(x, y, width, height, 100, blend, dispose)
            .Chunk("VP8L", WebPDecodeTests.Solid(width, height, colour))
            .EndAnmf();
}
