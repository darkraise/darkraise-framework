using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class PixelConverterSimdTests
{
    private const byte Untouched = 0xCD;
    private const int RowsPerCall = 4;

    private static readonly string[] Colour = ["Rgb", "Rgba", "Bgra", "Argb", "Abgr"];
    private static readonly string[] Layouts = ["Gray", "GrayAlpha", .. Colour];

    public static TheoryData<string, string> Pairs()
    {
        var data = new TheoryData<string, string>();
        foreach (string from in Colour)
        foreach (string to in Colour)
            data.Add(from + "8", to + "8");
        foreach (string gray in new[] { "Gray8", "GrayAlpha8" })
        foreach (string to in Colour)
            data.Add(gray, to + "8");
        foreach (string layout in Layouts)
        {
            data.Add(layout + "8", layout + "16");
            data.Add(layout + "16", layout + "8");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Vector_paths_equal_scalar(string fromName, string toName)
    {
        PixelFormat from = Format(fromName);
        PixelFormat to = Format(toName);
        var random = new Random(14);
        const int maxWidth = 131,
            maxPadding = 7;
        byte[] source = new byte[(from.MinStride(0, maxWidth) + maxPadding) * RowsPerCall];
        byte[][] outputs =
        [
            .. Enumerable.Range(0, 4).Select(_ => new byte[(to.MinStride(0, maxWidth) + maxPadding) * RowsPerCall]),
        ];
        for (int call = 0; call < 100_000 / RowsPerCall; call++)
        {
            int width = random.Next(1, maxWidth + 1);
            int sourceStride = from.MinStride(0, width) + random.Next(maxPadding + 1);
            int destinationStride = to.MinStride(0, width) + random.Next(maxPadding + 1);
            int sourceLength = (sourceStride * (RowsPerCall - 1)) + from.MinStride(0, width);
            int destinationLength = (destinationStride * (RowsPerCall - 1)) + to.MinStride(0, width);
            random.NextBytes(source.AsSpan(0, sourceLength));
            ReadOnlySpan<byte> rows = source.AsSpan(0, sourceLength);
            for (int path = 0; path < 4; path++)
            {
                Span<byte> output = outputs[path].AsSpan(0, destinationLength);
                output.Fill(Untouched);
                switch (path)
                {
                    case 0:
                        PixelConverter.ConvertRowsScalar(
                            from,
                            rows,
                            sourceStride,
                            to,
                            output,
                            destinationStride,
                            width,
                            RowsPerCall
                        );
                        break;
                    case 1:
                        PixelConverter.ConvertRowsV128(
                            from,
                            rows,
                            sourceStride,
                            to,
                            output,
                            destinationStride,
                            width,
                            RowsPerCall
                        );
                        break;
                    case 2:
                        PixelConverter.ConvertRowsV256(
                            from,
                            rows,
                            sourceStride,
                            to,
                            output,
                            destinationStride,
                            width,
                            RowsPerCall
                        );
                        break;
                    default:
                        PixelConverter.ConvertRows(from, rows, sourceStride, to, output, destinationStride, width, RowsPerCall);
                        break;
                }
            }

            ReadOnlySpan<byte> scalar = outputs[0].AsSpan(0, destinationLength);
            for (int row = 0; row < RowsPerCall - 1; row++)
            {
                foreach (
                    byte padding in scalar.Slice(
                        (row * destinationStride) + to.MinStride(0, width),
                        destinationStride - to.MinStride(0, width)
                    )
                )
                    Assert.Equal(Untouched, padding);
            }

            for (int path = 1; path < 4; path++)
            {
                if (!outputs[path].AsSpan(0, destinationLength).SequenceEqual(scalar))
                    Assert.Fail(
                        $"Call {call}: path {path} differs from scalar (width {width}, strides {sourceStride}/{destinationStride})"
                    );
            }
        }
    }

    private static PixelFormat Format(string name)
    {
        SampleType sample = name.EndsWith("16", StringComparison.Ordinal) ? SampleType.UInt16 : SampleType.UInt8;
        string layout = name.TrimEnd('8', '1', '6');
        return layout switch
        {
            "Gray" => new PixelFormat(ColorModel.Gray, sample),
            "GrayAlpha" => new PixelFormat(ColorModel.Gray, sample, AlphaMode.Straight),
            "Rgb" => new PixelFormat(ColorModel.Rgb, sample, channelOrder: ChannelOrder.Rgb),
            "Rgba" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Rgb),
            "Bgra" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Bgr),
            "Argb" => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Rgb, alphaFirst: true),
            _ => new PixelFormat(ColorModel.Rgb, sample, AlphaMode.Straight, ChannelOrder.Bgr, alphaFirst: true),
        };
    }
}
