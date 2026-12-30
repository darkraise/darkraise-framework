using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class Jpeg2000EncoderTests
{
    public static TheoryData<string> Cases => [.. Jpeg2000Assets.Encodes.Keys];

    [Theory]
    [MemberData(nameof(Cases))]
    public void An_encode_gives_the_bytes_of_opj_compress(string id)
    {
        JsonElement entry = Jpeg2000Assets.Encodes[id];
        byte[] file = Encode(
            RawPicture.Load(entry.GetProperty("source").GetString()!),
            Parameters([.. entry.GetProperty("arguments").EnumerateArray().Select(argument => argument.GetString()!)]),
            isFile: entry.GetProperty("container").GetString() == "jp2"
        );

        Assert.Equal(entry.GetProperty("size").GetInt32(), file.Length);
        Assert.Equal(entry.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));
    }

    // The sizes and hashes are those of opj_compress 2.5.4 with these switches and -C darkraise, over encode.json's sources.
    [Theory]
    [InlineData("rgb8", "-p LRCP -TP L -r 20,10,1", 30029, "c219d629079e92be9dfbce65ea60dae89a4835f9faf8cf27d8eeb8a1f383e1fd")]
    [InlineData("rgb8", "-p LRCP -TP R -r 20,1", 30078, "9ef4ea4597d8868859c0aa4799d2c7fbb3ddf11060fe947541c106bd86164683")]
    [InlineData("rgb8", "-p LRCP -TP C", 30070, "cf3b431383209e9a8bbcb9dfa69d955ac6c569cc4cb3ddcfa784b57d003298aa")]
    [InlineData("rgb8", "-p RLCP -TP L -r 20,1", 30078, "66df75222e2a60829b8d6593132bcb217e6ddbf17fac18a53bf73b60d2764777")]
    [InlineData("rgb8", "-p RLCP -TP C -r 20,1", 30409, "36701d3457ef9d3d0381f4876126098f7689365cfc0640752a18822601a6c3c4")]
    [InlineData("rgb8", "-p RPCL -TP R -c [32,32]", 33432, "9fa174433777bc6a42cfe56d49d3fd008178254ba86836907b3951adacee1dbd")]
    [InlineData("rgb8", "-p CPRL -TP C -PLT -t 64,48", 32014, "08e256313149577fa45a23bf17c6724a3f1e8ba4d98b50e16a8661755904351e")]
    [InlineData("rgb8", "-p CPRL -TP C -r 30,10 -I", 3824, "1c53c247c5e317a716e545633150f70d1272725eb8f5900875b263c8f9b417c0")]
    [InlineData("rgb8", "-n 1 -c [32768,32768]", 31445, "5afe685d218179ca3992759d82e2e9e84ee6657d609d472429fc98234317bc6d")]
    [InlineData(
        "rgb8",
        "-n 1 -c [32768,32768] -r 20,10,1",
        31489,
        "2e4fe639609ab34711af905b247dd6303f02dab683978d2f25875a52a3efac1a"
    )]
    [InlineData(
        "rgb16",
        "-p RLCP -TP R -TLM -t 64,48 -r 8 -I",
        10882,
        "d55044f92b29cf8e425f3ea59656d8a3d7d674c2dc90989b65e7ea12361b5e60"
    )]
    public void A_tile_in_parts_gives_the_bytes_of_opj_compress(string source, string arguments, int size, string sha256)
    {
        byte[] file = Encode(RawPicture.Load(source), Parameters(arguments.Split(' ')), isFile: false);

        Assert.Equal((size, sha256), (file.Length, Convert.ToHexStringLower(SHA256.HashData(file))));
    }

    // Tiles one sample wide have no high band across.
    [Fact]
    public void A_tile_with_an_empty_band_gives_the_bytes_of_opj_compress()
    {
        byte[] file = Encode(RawPicture.Load("column"), Parameters(["-n", "2", "-t", "2,45"]), isFile: false);

        Assert.Equal(413, file.Length);
        Assert.Equal(
            "b539ca73ed5559c31284785b2d19482768cdccdeab5917ea86b28bfbb9b9175f",
            Convert.ToHexStringLower(SHA256.HashData(file))
        );
    }

    // Blue where the low-pass filter of two halvings counts a sample up and green where it counts it down, so that the
    // middle of the coarsest band of B - G becomes 255 * 1.625 * 1.625, which takes ten bit-planes. Its exponent is 8.
    [Fact]
    public void A_lossless_RGB_encode_keeps_a_guard_bit_for_the_component_transform()
    {
        const string Taps = "+++++++++++--+++++++--++++++++++";
        byte[] samples = new byte[3 * 32 * 32];
        for (int i = 0; i < 32 * 32; i++)
            samples[(Taps[i % 32] == Taps[i / 32] ? 2 : 1) * 32 * 32 + i] = 255;
        CodestreamComponent[] components = [new(1, 1, 8, false), new(1, 1, 8, false), new(1, 1, 8, false)];
        var picture = new RawPicture(new SizeI(32, 32), components, samples);

        Assert.Equal(0, SparePlanes(new CodestreamParameters { Levels = 2 }));
        Assert.Equal(-1, SparePlanes(new CodestreamParameters { Levels = 2, GuardBits = 2 }));

        // The fewest bit-planes a block has left of those its band states; under 0 the file does not hold its top ones.
        int SparePlanes(CodestreamParameters parameters)
        {
            CodestreamIndex index = CodestreamBytes.Read(Encode(picture, parameters, isFile: false));
            TileLayout layout = TileLayout.Create(index.Header, index.MainCoding, 0, encoding: true, budget: null);
            CodedTile tile = new TileEncoder(components, index.MainCoding, picture.Read).Encode(layout, default);
            return layout
                .Components.SelectMany(component => component.Resolutions)
                .SelectMany(resolution => resolution.Bands)
                .Min(band => band.BitPlanes - tile.Blocks[band.Precincts[0].FirstBlock].BitPlanes);
        }
    }

    // The last tiles are one sample wide or high at an odd place, so that all of that side is high-pass. opj_compress 2.5.4
    // halves the contrast of such samples.
    [Fact]
    public void A_lossy_tile_of_a_single_column_or_row_comes_back_as_well_as_the_others()
    {
        var size = new SizeI(34, 34);
        byte[] samples = [.. Enumerable.Range(0, 34 * 34).Select(i => (byte)(200 + (i / 34 * 3 + i % 34 * 5) % 40))];
        var picture = new RawPicture(size, [new CodestreamComponent(1, 1, 8, false)], samples);

        int[] decoded = Decode(Encode(picture, Parameters(["-I", "-n", "2", "-t", "33,33"]), isFile: false));

        Assert.InRange(decoded.Zip(samples, (sample, original) => Math.Abs(sample - original)).Max(), 0, 1);
    }

    // The first sample of the coarsest band becomes 5, which takes three bit-planes; its exponent is 1. The rounding of the
    // 5/3 wavelet alone adds over 4 of it: with exact arithmetic the band holds at most 0.94.
    [Fact]
    public void A_lossless_encode_keeps_guard_bits_for_the_rounding_of_the_wavelet()
    {
        byte[] bits = Convert.FromHexString(
            "0f7a08ffcbf870d2248022095b7b9dfafd7841ca7be2d7c573e1476195084cad"
                + "7895db6a719c47aee7ac6c82f0fdf32aacaa13b32ec940bbe1ac662fa2b1f7c7"
                + "12191444461fe8160205bdcd0706b9f112575f6f90ff2f5e99ad2aac16090f18"
                + "16e65c2636c448f7b226398877d139ce900f746df730a91d78d300ae7b940a5a"
        );
        byte[] samples = [.. Enumerable.Range(0, 32 * 32).Select(i => (byte)(bits[i / 8] >> (7 - i % 8) & 1))];
        var picture = new RawPicture(new SizeI(32, 32), [new CodestreamComponent(1, 1, 1, false)], samples);

        int[] decoded = Decode(Encode(picture, new CodestreamParameters { Levels = 4 }, isFile: false));

        Assert.Equal(samples.Select(sample => (int)sample), decoded);
    }

    // Two hold 8 bits a sample at any number of levels, three with the component transform; opj_compress takes two.
    [Theory]
    [InlineData(1, 16, 5, 2)]
    [InlineData(1, 8, 5, 2)]
    [InlineData(3, 8, 5, 3)]
    [InlineData(4, 16, 5, 3)]
    [InlineData(1, 2, 0, 2)]
    [InlineData(1, 2, 6, 4)]
    [InlineData(1, 1, 4, 5)]
    [InlineData(3, 1, 4, 5)]
    public void The_guard_bits_of_a_lossless_encode_follow_from_the_depth_and_the_levels(
        int components,
        int precision,
        int levels,
        int expected
    )
    {
        var size = new SizeI(64, 64);
        CodestreamComponent[] all = [.. Enumerable.Repeat(new CodestreamComponent(1, 1, precision, false), components)];
        var picture = new RawPicture(size, all, new byte[components * 2 * 64 * 64]);

        CodestreamIndex index = CodestreamBytes.Read(
            Encode(picture, new CodestreamParameters { Levels = levels }, isFile: false)
        );

        Assert.All(index.MainCoding.Components, component => Assert.Equal(expected, component.GuardBits));
    }

    [Theory]
    [InlineData("16,16,1,8", "-n 6")]
    [InlineData("64,64,1,8", "-n 34")]
    [InlineData("64,64,1,8", "-r 10 -q 30")]
    [InlineData("64,64,1,8", "-r NaN")]
    [InlineData("64,64,1,8", "-q -1")]
    [InlineData("64,64,1,8", "-b 2,64")]
    [InlineData("64,64,1,8", "-b 48,64")]
    [InlineData("64,64,1,8", "-b 1024,8")]
    [InlineData("64,64,1,8", "-b 2048,1")]
    [InlineData("64,64,1,8", "-M 64")]
    [InlineData("64,64,2,8", "-mct 1")]
    [InlineData("64,64,1,8", "-c [48,64]")]
    [InlineData("64,64,1,8", "-c [65536,64]")]
    [InlineData("64,64,1,8", "-c [1,64]")]
    [InlineData("64,64,3,8", "-p RPCL -TP L")]
    [InlineData("64,64,3,8", "-p RPCL -TP C")]
    [InlineData("64,64,3,8", "-p PCRL -TP R")]
    [InlineData("64,64,3,8", "-p CPRL -TP L")]
    [InlineData("64,64,256,8", "-p CPRL -TP C")]
    [InlineData("300,300,1,8", "-n 1 -t 1,1")]
    [InlineData("64,64,1,8", "-t 0,64")]
    [InlineData("30000,30000,1,8", "-n 1")]
    [InlineData("64,64,1,17", "-n 1")]
    public void Parameters_the_format_or_the_encoder_does_not_allow_are_refused_before_a_sample_is_read(
        string shape,
        string arguments
    )
    {
        int[] sides = [.. shape.Split(',').Select(side => int.Parse(side, CultureInfo.InvariantCulture))];

        AssertRefused(
            new SizeI(sides[0], sides[1]),
            [.. Enumerable.Repeat(new CodestreamComponent(1, 1, sides[3], false), sides[2])],
            Parameters(arguments.Split(' '))
        );
    }

    [Fact]
    public void More_than_100_layers_are_refused()
    {
        var parameters = new CodestreamParameters { Ratios = [.. Enumerable.Repeat(2f, 101)] };

        AssertRefused(new SizeI(64, 64), [new CodestreamComponent(1, 1, 8, false)], parameters);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void Guard_bits_the_format_cannot_hold_are_refused(int guardBits)
    {
        var parameters = new CodestreamParameters { GuardBits = guardBits };

        AssertRefused(new SizeI(64, 64), [new CodestreamComponent(1, 1, 8, false)], parameters);
    }

    [Fact]
    public void The_output_is_written_front_to_back_a_tile_at_a_time()
    {
        RawPicture picture = RawPicture.Load("rgb8");
        CodestreamParameters parameters = Parameters(["-t", "131,64"]);
        var output = new ForwardOnlyStream();
        var reads = new List<(int Component, RectI Area, bool IsWritten)>();

        long length = Jpeg2000Encoder.Encode(
            output,
            picture.Size,
            picture.Components,
            (component, area, samples) =>
            {
                reads.Add((component, area, output.Bytes.Length > 0));
                picture.Read(component, area, samples);
            },
            parameters,
            precedingBytes: 0,
            default
        );

        var first = new RectI(0, 0, 131, 64);
        var second = new RectI(0, 64, 131, 33);
        Assert.Equal(
            [(0, first, false), (1, first, false), (2, first, false), (0, second, true), (1, second, true), (2, second, true)],
            reads
        );
        Assert.Equal(length, output.Bytes.Length);
        Assert.Equal(Encode(picture, parameters, isFile: false), output.Bytes.ToArray());
    }

    [Theory]
    [InlineData(nameof(Jpeg2000Checkpoint.Tile))]
    [InlineData(nameof(Jpeg2000Checkpoint.Wavelet))]
    [InlineData(nameof(Jpeg2000Checkpoint.Block))]
    [InlineData(nameof(Jpeg2000Checkpoint.RateTrial))]
    [InlineData(nameof(Jpeg2000Checkpoint.Packet))]
    public void An_encode_stops_at_every_kind_of_checkpoint(string name)
    {
        var expected = Enum.Parse<Jpeg2000Checkpoint>(name);
        RawPicture picture = RawPicture.Load("rgb8");
        using var cancellation = new CancellationTokenSource();
        int after = 0;
        Jpeg2000Checkpoints.Hook = (checkpoint, _) =>
        {
            if (cancellation.IsCancellationRequested)
                after++;
            else if (checkpoint == expected)
                cancellation.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Jpeg2000Encoder.Encode(
                    Stream.Null,
                    picture.Size,
                    picture.Components,
                    picture.Read,
                    Parameters(["-t", "64,48", "-r", "20"]),
                    precedingBytes: 0,
                    cancellation.Token
                )
            );
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }
        Assert.Equal(0, after);
    }

    private static void AssertRefused(SizeI size, IReadOnlyList<CodestreamComponent> components, CodestreamParameters parameters)
    {
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            Jpeg2000Encoder.Encode(
                output,
                size,
                components,
                (_, _, _) => Assert.Fail("A sample was read."),
                parameters,
                precedingBytes: 0,
                default
            )
        );
        Assert.Equal(0, output.Length);
    }

    private static int[] Decode(byte[] codestream) =>
        Jpeg2000Decoder
            .DecodeComponents(
                ByteSource.FromMemory(codestream),
                new ComponentRequest(),
                applyPalette: false,
                DecodeLimits.Default,
                default
            )
            .Components[0]
            .Samples;

    // Without isFile the bare codestream, else a JP2 file with the colour space opj_compress gives a raw picture.
    internal static byte[] Encode(RawPicture picture, CodestreamParameters parameters, bool isFile)
    {
        using var output = new MemoryStream();
        long Write(long precedingBytes) =>
            Jpeg2000Encoder.Encode(output, picture.Size, picture.Components, picture.Read, parameters, precedingBytes, default);
        if (!isFile)
        {
            Assert.Equal(Write(0), output.Length);
            return output.ToArray();
        }

        using var boxes = new MemoryStream();
        var area = new RectI(0, 0, picture.Size.Width, picture.Size.Height);
        var header = new CodestreamHeader(area, area, picture.Components);
        var file = new Jp2File
        {
            IsContainer = true,
            CodestreamOffset = 0,
            CodestreamLength = 0,
            Colour = new Jp2Colour(
                picture.Components.Count switch
                {
                    1 => Jp2ColourSpace.Gray,
                    2 => Jp2ColourSpace.Unspecified,
                    _ => Jp2ColourSpace.Srgb,
                }
            ),
        };
        Jp2Boxes.WriteBefore(boxes, header, file, 0);
        long length = Write(boxes.Length);
        boxes.SetLength(0);
        Jp2Boxes.WriteBefore(boxes, header, file, length);
        return [.. boxes.ToArray(), .. output.ToArray()];
    }

    // opj_compress's switches.
    internal static CodestreamParameters Parameters(IReadOnlyList<string> arguments)
    {
        var parameters = new CodestreamParameters { Comment = "darkraise", GuardBits = 2 };
        for (int i = 0; i < arguments.Count; i++)
            parameters = arguments[i] switch
            {
                "-I" => parameters with { Reversible = false },
                "-SOP" => parameters with { StartMarkers = true },
                "-EPH" => parameters with { EndMarkers = true },
                "-PLT" => parameters with { PacketLengths = true },
                "-TLM" => parameters with { TilePartLengths = true },
                "-r" => parameters with { Ratios = Numbers(arguments[++i]) },
                "-q" => parameters with { Decibels = Numbers(arguments[++i]) },
                "-t" => parameters with { TileSize = Sizes(arguments[++i])[0] },
                "-b" => parameters with
                {
                    BlockWidth = Sizes(arguments[++i])[0].Width,
                    BlockHeight = Sizes(arguments[i])[0].Height,
                },
                "-c" => parameters with { Precincts = Sizes(arguments[++i]) },
                "-n" => parameters with { Levels = int.Parse(arguments[++i], CultureInfo.InvariantCulture) - 1 },
                "-mct" => parameters with { MultiComponentTransform = arguments[++i] == "1" },
                "-M" => parameters with { Style = (BlockStyle)int.Parse(arguments[++i], CultureInfo.InvariantCulture) },
                "-p" => parameters with
                {
                    Progression = arguments[++i] switch
                    {
                        "LRCP" => Jpeg2000Progression.LayerResolution,
                        "RLCP" => Jpeg2000Progression.ResolutionLayer,
                        "RPCL" => Jpeg2000Progression.ResolutionPosition,
                        "PCRL" => Jpeg2000Progression.PositionComponent,
                        _ => Jpeg2000Progression.ComponentPosition,
                    },
                },
                "-TP" => parameters with
                {
                    Split = arguments[++i] switch
                    {
                        "R" => TilePartSplit.Resolution,
                        "L" => TilePartSplit.Layer,
                        _ => TilePartSplit.Component,
                    },
                },
                _ => throw new ArgumentException(arguments[i]),
            };
        return parameters;
    }

    private static float[] Numbers(string list) =>
        [.. list.Split(',').Select(number => float.Parse(number, CultureInfo.InvariantCulture))];

    // "64,48" or "[64,64],[32,32]".
    private static SizeI[] Sizes(string list) =>
        [
            .. list.Trim('[', ']')
                .Split("],[")
                .Select(pair => pair.Split(','))
                .Select(sides => new SizeI(
                    int.Parse(sides[0], CultureInfo.InvariantCulture),
                    int.Parse(sides[1], CultureInfo.InvariantCulture)
                )),
        ];

    private sealed class ForwardOnlyStream : Stream
    {
        internal MemoryStream Bytes { get; } = new();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Bytes.Write(buffer, offset, count);
    }

    // A picture as opj_compress reads a raw file: component after component, 16-bit samples big-endian.
    internal sealed record RawPicture(SizeI Size, IReadOnlyList<CodestreamComponent> Components, byte[] Samples)
    {
        internal static RawPicture Load(string id)
        {
            using var document = JsonDocument.Parse(Jpeg2000Assets.Bytes("jpeg2000-encode/encode.json"));
            JsonElement source = document
                .RootElement.GetProperty("sources")
                .EnumerateArray()
                .Single(entry => entry.GetProperty("id").GetString() == id);
            return new RawPicture(
                new SizeI(source.GetProperty("width").GetInt32(), source.GetProperty("height").GetInt32()),
                [
                    .. Enumerable.Repeat(
                        new CodestreamComponent(1, 1, source.GetProperty("bits").GetInt32(), false),
                        source.GetProperty("components").GetInt32()
                    ),
                ],
                Jpeg2000Assets.Bytes("jpeg2000-encode/" + source.GetProperty("file").GetString())
            );
        }

        internal void Read(int component, RectI area, Span<int> samples)
        {
            int bytes = Components[component].Precision > 8 ? 2 : 1;
            for (int i = 0; i < samples.Length; i++)
            {
                int x = area.X + i % area.Width;
                int y = area.Y + i / area.Width;
                int at = ((component * Size.Height + y) * Size.Width + x) * bytes;
                int sample = bytes == 1 ? Samples[at] : Samples[at] << 8 | Samples[at + 1];
                samples[i] =
                    !Components[component].Signed ? sample
                    : bytes == 1 ? (sbyte)sample
                    : (short)sample;
            }
        }
    }
}
