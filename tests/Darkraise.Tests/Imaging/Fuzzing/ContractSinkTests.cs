using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class ContractSinkTests
{
    private const int Size = 8;
    private const int RowBytes = Size * 4;

    private static readonly string[] Fragments =
    [
        "before Begin",
        "Begin twice",
        "format",
        "ChooseFormat twice",
        "ChooseFormat after Begin",
        "plane",
        "negative row",
        "row count",
        "height",
        "gap",
        "repeat",
        "stride",
        "span",
    ];

    private static ImageHeader Header(PixelFormat format, int width = Size, int height = Size) =>
        new(new SizeI(width, height), format, 1, null, new RectI(0, 0, width, height));

    private static byte[] Rows(int count) => new byte[count * RowBytes];

    [Fact]
    public void Rows_before_begin_is_a_violation()
    {
        var sink = new ContractSink(false);

        sink.WriteRows(0, 0, 1, Rows(1), RowBytes);

        Assert.NotNull(sink.Violation);
        Assert.Contains("before Begin", sink.Violation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Begin twice")]
    [InlineData("plane")]
    [InlineData("negative row")]
    [InlineData("row count")]
    [InlineData("height")]
    [InlineData("gap")]
    [InlineData("repeat")]
    [InlineData("stride")]
    [InlineData("span")]
    [InlineData("format")]
    [InlineData("format outside available")]
    [InlineData("ChooseFormat twice")]
    [InlineData("ChooseFormat after Begin")]
    public void Each_rule_is_a_violation(string rule)
    {
        var sink = new ContractSink(false);
        PixelFormat[] available = [PixelFormat.Rgba8];
        switch (rule)
        {
            case "format":
                sink.ChooseFormat(PixelFormat.Rgba8, available);
                sink.Begin(Header(PixelFormat.Rgb8));
                break;
            case "format outside available":
                sink.ChooseFormat(PixelFormat.Rgb8, available);
                break;
            case "ChooseFormat twice":
                sink.ChooseFormat(PixelFormat.Rgba8, available);
                sink.ChooseFormat(PixelFormat.Rgba8, available);
                break;
            default:
                sink.Begin(Header(PixelFormat.Rgba8));
                BreakAfterBegin(sink, rule, available);
                break;
        }

        string fragment = rule == "format outside available" ? "format" : rule;
        Assert.NotNull(sink.Violation);
        Assert.Contains(fragment, sink.Violation, StringComparison.Ordinal);
        foreach (string other in Fragments.Where(f => f != fragment))
            Assert.DoesNotContain(other, sink.Violation, StringComparison.Ordinal);
    }

    private static void BreakAfterBegin(ContractSink sink, string rule, PixelFormat[] available)
    {
        switch (rule)
        {
            case "Begin twice":
                sink.Begin(Header(PixelFormat.Rgba8));
                break;
            case "plane":
                sink.WriteRows(1, 0, 1, Rows(1), RowBytes);
                break;
            case "negative row":
                sink.WriteRows(0, -1, 1, Rows(1), RowBytes);
                break;
            case "row count":
                sink.WriteRows(0, 0, 0, Rows(1), RowBytes);
                break;
            case "height":
                sink.WriteRows(0, 0, Size + 1, Rows(Size + 1), RowBytes);
                break;
            case "gap":
                sink.WriteRows(0, 2, 1, Rows(1), RowBytes);
                break;
            case "repeat":
                sink.WriteRows(0, 0, 2, Rows(2), RowBytes);
                sink.WriteRows(0, 1, 1, Rows(1), RowBytes);
                break;
            case "stride":
                sink.WriteRows(0, 0, 1, new byte[RowBytes], RowBytes - 1);
                break;
            case "span":
                sink.WriteRows(0, 0, 4, new byte[(3 * RowBytes) + RowBytes - 1], RowBytes);
                break;
            case "ChooseFormat after Begin":
                sink.ChooseFormat(PixelFormat.Rgba8, available);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(rule), rule, null);
        }
    }

    [Fact]
    public void A_correct_planar_420_decode_passes()
    {
        PixelFormat format = PixelFormat.YCbCr420Planar8;
        var sink = new ContractSink(false);
        sink.Begin(Header(format, 9, 7));

        foreach (int plane in new[] { 1, 0, 2 })
        {
            int stride = format.MinStride(plane, 9);
            int rows = format.PlaneSize(plane, 9, 7).Height;
            sink.WriteRows(plane, 0, rows, new byte[rows * stride], stride);
        }

        Assert.Null(sink.Violation);
        Assert.True(sink.BeginSeen);
    }

    [Fact]
    public void Choose_format_picks_bgra_only_when_asked()
    {
        PixelFormat[] available = [PixelFormat.Rgba8, PixelFormat.Bgra8];

        Assert.Equal(PixelFormat.Bgra8, new ContractSink(true).ChooseFormat(PixelFormat.Rgba8, available));
        Assert.Equal(PixelFormat.Rgba8, new ContractSink(false).ChooseFormat(PixelFormat.Rgba8, available));
        Assert.Equal(PixelFormat.Rgb8, new ContractSink(true).ChooseFormat(PixelFormat.Rgb8, [PixelFormat.Rgb8]));
    }
}
