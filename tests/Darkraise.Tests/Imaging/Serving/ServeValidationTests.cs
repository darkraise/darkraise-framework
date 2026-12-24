using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Serving;

public sealed class ServeValidationTests
{
    [Theory]
    [InlineData("no-output", null)]
    [InlineData("seventeen-outputs", null)]
    [InlineData("zero-width", 1)]
    [InlineData("read-only-destination", 1)]
    [InlineData("budget-below-one-mib", null)]
    [InlineData("animate-jpeg", 1)]
    [InlineData("animate-ico", 1)]
    [InlineData("animate-png-color-type", 1)]
    [InlineData("animate-png-bit-depth", 1)]
    [InlineData("unknown-format", 1)]
    [InlineData("foreign-options", 1)]
    [InlineData("encoder-metadata", 1)]
    [InlineData("cmyk-profile", 1)]
    [InlineData("gray-profile", 1)]
    [InlineData("input-class-profile", 1)]
    [InlineData("codestream-profile", 1)]
    [InlineData("codestream-metadata", 1)]
    public void Refuses_invalid_requests(string name, int? failingOutput)
    {
        using var source = new UnreadableSource();
        ServeRequest request = Build(name);

        var error = Assert.Throws<ArgumentException>(() => ImageServer.Serve(source, request));

        Assert.Equal("request", error.ParamName);
        if (failingOutput is { } index)
            Assert.Contains($"Output {index}", error.Message, StringComparison.Ordinal);
        Assert.False(source.Touched);
    }

    [Fact]
    public void Accepts_a_valid_request()
    {
        ServeOutput valid = Valid();
        ServeRequest request = new()
        {
            Outputs =
            [
                valid,
                valid with
                {
                    FormatId = "png",
                    Animate = true,
                    Mode = ResizeMode.Cover,
                },
                valid with
                {
                    FormatId = "jpeg",
                    Encoder = new JpegEncoderOptions(),
                    Profile = ColorProfile.DisplayP3,
                },
                valid with
                {
                    FormatId = "gif",
                    Animate = true,
                    Encoder = new EncoderOptions(),
                },
                Codestream(valid),
                Codestream(valid) with
                {
                    Encoder = new Jpeg2000EncoderOptions(),
                    Profile = ColorProfile.DisplayP3,
                    Metadata = MetadataScope.All,
                },
            ],
            MemoryBudget = 1_048_576,
        };

        ServeValidation.Validate(request, CodecRegistry.CreateDefault());
    }

    private static ServeRequest Build(string name)
    {
        ServeOutput valid = Valid();
        return name switch
        {
            "no-output" => new ServeRequest { Outputs = [] },
            "seventeen-outputs" => new ServeRequest { Outputs = Enumerable.Repeat(valid, 17).ToArray() },
            "budget-below-one-mib" => new ServeRequest { Outputs = [valid], MemoryBudget = 1_048_575 },
            _ => new ServeRequest { Outputs = [valid, Bad(name, valid)] },
        };
    }

    private static ServeOutput Bad(string name, ServeOutput valid) =>
        name switch
        {
            "zero-width" => valid with { Size = new SizeI(0, 10) },
            "read-only-destination" => valid with { Destination = new MemoryStream([], writable: false) },
            "animate-jpeg" => valid with { FormatId = "jpeg", Animate = true },
            "animate-ico" => valid with { FormatId = "ico", Animate = true },
            "animate-png-color-type" => valid with
            {
                FormatId = "png",
                Animate = true,
                Encoder = new PngEncoderOptions { ColorType = PngColorType.Rgba },
            },
            "animate-png-bit-depth" => valid with
            {
                FormatId = "png",
                Animate = true,
                Encoder = new PngEncoderOptions { BitDepth = 8 },
            },
            "unknown-format" => valid with { FormatId = "nope" },
            "foreign-options" => valid with { FormatId = "webp", Encoder = new JpegEncoderOptions() },
            "encoder-metadata" => valid with { Encoder = new EncoderOptions { Metadata = new ImageMetadata(Exif: [1]) } },
            "cmyk-profile" => valid with { Profile = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build()) },
            "gray-profile" => valid with { Profile = ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build()) },
            "input-class-profile" => valid with
            {
                Profile = ColorProfile.Parse(IccProfileBuilder.Matrix(4).WithHeader(12, "scnr").Build()),
            },
            "codestream-profile" => Codestream(valid) with { Profile = ColorProfile.DisplayP3 },
            "codestream-metadata" => Codestream(valid) with { Metadata = MetadataScope.All },
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    private static ServeOutput Codestream(ServeOutput output) =>
        output with
        {
            FormatId = "jpeg2000",
            Encoder = new Jpeg2000EncoderOptions { Container = Jpeg2000Container.Codestream },
        };

    private static ServeOutput Valid() =>
        new()
        {
            Destination = Stream.Null,
            FormatId = "webp",
            Size = new SizeI(64, 64),
        };

    private sealed class UnreadableSource : IByteSource
    {
        public bool Touched { get; private set; }

        public long Length
        {
            get
            {
                Touched = true;
                throw new InvalidOperationException("The source was read.");
            }
        }

        public int ReadAt(long offset, Span<byte> destination)
        {
            Touched = true;
            throw new InvalidOperationException("The source was read.");
        }

        public void Dispose() { }
    }
}
