using System.Security.Cryptography;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class JpegColorTests
{
    private static readonly RgbLayout[] Layouts = [RgbLayout.Rgb, RgbLayout.Rgba, RgbLayout.Bgra];

    private static readonly Dictionary<string, string> Goldens = new()
    {
        ["YCbCrToRgb-8"] = "4bb4880f43a6f87aa14ddec4f4c405cad4326de3431c26f8194fffe16f590b97",
        ["YCbCrToGray-8"] = "253fdfc88f79adc1a98f4b723ca99bfcd2ce0a3758c0596cc571386405295f2a",
        ["GrayToRgb-8"] = "07217ead760812be3f45478349565b383683e7586df93e4de4cb4b21c4f3f41c",
        ["YcckToCmyk-8"] = "5eea242cc0cd52b32c44ed2128c101c9b8d1feff64c21ccb5f41dc78e0553088",
        ["RgbToYCbCr-8"] = "ef906550450d53f91269480fea62fb132756e4dd44fbb2834c8bb437efa3df6c",
        ["RgbToGray-8"] = "3aae08e0a8a60a1eb43749b871d496eec400db512f8dbfd7650d7e785f0c302f",
        ["YCbCrToRgb-12"] = "287e3af5f6c72b2084aec9f90b8e44f34ba03f0e52886bc802d0aa245644d8af",
        ["YCbCrToGray-12"] = "837d3ab10e2d232f1a5e640c32db45439d82a4ff1d07cb72d3178ee38391a918",
        ["GrayToRgb-12"] = "213e74fddf4587d928cf4cc0800eaa7a3c6d8df5313a9887c04feebd0b572ec6",
        ["YcckToCmyk-12"] = "22ce317c819b3875860b9bede5dedb002c949b48bd9d9797e278c6e702f887fd",
        ["RgbToYCbCr-12"] = "49e611f684e3139ccae45306b6cd3708e1e29612185f74e69d0a593c1f6558be",
        ["RgbToGray-12"] = "1fad8eed8120394f1d11f183e698ab6756c479f9e0e3fed086bc6938a4e6f79a",
        ["YCbCrToGray-16"] = "75c52dc0a3637ff470a29c6bf2ac04fd1888bafcc31dae759fbd59c216e2d252",
        ["GrayToRgb-16"] = "c97a0e41a4b9ef395442304f200220f7bb937b0a51dbaf2759edb804384610c1",
    };

    [Theory]
    [InlineData("YCbCrToRgb", 8)]
    [InlineData("YCbCrToGray", 8)]
    [InlineData("GrayToRgb", 8)]
    [InlineData("YcckToCmyk", 8)]
    [InlineData("RgbToYCbCr", 8)]
    [InlineData("RgbToGray", 8)]
    [InlineData("YCbCrToRgb", 12)]
    [InlineData("YCbCrToGray", 12)]
    [InlineData("GrayToRgb", 12)]
    [InlineData("YcckToCmyk", 12)]
    [InlineData("RgbToYCbCr", 12)]
    [InlineData("RgbToGray", 12)]
    [InlineData("YCbCrToRgb", 16)]
    [InlineData("YCbCrToGray", 16)]
    [InlineData("GrayToRgb", 16)]
    [InlineData("YcckToCmyk", 16)]
    [InlineData("RgbToYCbCr", 16)]
    [InlineData("RgbToGray", 16)]
    public void Conversions_are_within_one_of_the_double_reference(string method, int bits)
    {
        int max = (1 << bits) - 1;
        var random = new Random(10);
        if (!Goldens.ContainsKey($"{method}-{bits}"))
        {
            // libjpeg-turbo's 16-bit build has no YCbCr, YCCK or RGB-to-gray conversion.
            int[][] planes = [.. Enumerable.Range(0, InputCount(method)).Select(_ => new int[4])];
            Assert.Throws<ArgumentOutOfRangeException>(() => Run(method, bits, RgbLayout.Rgb, 1, planes));
            return;
        }

        for (int row = 0; row < 500; row++)
        {
            int width = random.Next(1, 68);
            RgbLayout layout = Layouts[random.Next(Layouts.Length)];
            int[][] inputs =
            [
                .. Enumerable
                    .Range(0, InputCount(method))
                    .Select(_ =>
                        Enumerable.Range(0, width * InputStride(method, layout)).Select(_ => random.Next(0, max + 1)).ToArray()
                    ),
            ];
            int[] actual = Run(method, bits, layout, width, inputs);
            (double[] expected, bool[] exact) = Reference(method, bits, layout, width, inputs);
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < actual.Length; i++)
            {
                double target = Math.Clamp(Math.Round(expected[i]), 0, max);
                Assert.True(
                    exact[i] ? actual[i] == target : Math.Abs(actual[i] - target) <= 1,
                    $"{method} {layout} sample {i}: {actual[i]} against {expected[i]}"
                );
            }
        }
    }

    [Fact]
    public void Goldens_pin_the_port()
    {
        var captures = new List<string>();
        var hashes = new Dictionary<string, string>();
        foreach (string name in Goldens.Keys)
        {
            string method = name[..name.IndexOf('-')];
            int bits = int.Parse(name[(name.IndexOf('-') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            var bytes = new List<byte>();
            foreach (RgbLayout layout in Layouts)
            {
                (int width, int[][] inputs) = GoldenRow(method, bits, layout);
                foreach (int sample in Run(method, bits, layout, width, inputs))
                {
                    bytes.Add((byte)sample);
                    if (bits > 8)
                        bytes.Add((byte)(sample >> 8));
                }
            }
            hashes[name] = Convert.ToHexString(SHA256.HashData(bytes.ToArray())).ToLowerInvariant();
            captures.Add($"capture {name} {hashes[name]}");
        }
        if (Goldens.Values.Any(value => value.Length == 0))
            Assert.Fail(string.Join('\n', captures));
        foreach ((string name, string golden) in Goldens)
            Assert.Equal(golden, hashes[name]);
    }

    private static int InputCount(string method) =>
        method switch
        {
            "YCbCrToRgb" => 3,
            "YcckToCmyk" => 4,
            _ => 1,
        };

    private static int InputStride(string method, RgbLayout layout) =>
        method is "RgbToYCbCr" or "RgbToGray" ? PixelSize(layout) : 1;

    private static int PixelSize(RgbLayout layout) => layout == RgbLayout.Rgb ? 3 : 4;

    // The R, G, B and alpha offsets within a pixel; alpha -1 when the layout has none.
    private static (int R, int G, int B, int A) Offsets(RgbLayout layout) =>
        layout switch
        {
            RgbLayout.Rgb => (0, 1, 2, -1),
            RgbLayout.Rgba => (0, 1, 2, 3),
            _ => (2, 1, 0, 3),
        };

    // Each value of 0, 1, center - 1, center, center + 1, max - 1 and max against every other, so every clamp edge
    // of the YCbCr conversions is reached.
    private static (int Width, int[][] Inputs) GoldenRow(string method, int bits, RgbLayout layout)
    {
        int max = (1 << bits) - 1,
            center = (max + 1) / 2;
        int[] grid = [0, 1, center - 1, center, center + 1, max - 1, max];
        int width = grid.Length * grid.Length * grid.Length;
        int stride = InputStride(method, layout);
        int[][] inputs = [.. Enumerable.Range(0, InputCount(method)).Select(_ => new int[width * stride])];
        (int r, int g, int b, int a) = Offsets(layout);
        for (int p = 0; p < width; p++)
        {
            int first = grid[p / 49],
                second = grid[p / 7 % 7],
                third = grid[p % 7];
            if (stride == 1)
            {
                if (InputCount(method) == 1)
                {
                    inputs[0][p] = new[] { first, second, third }[p % 3];
                    continue;
                }
                inputs[0][p] = first;
                inputs[1][p] = second;
                inputs[2][p] = third;
                if (InputCount(method) > 3)
                    inputs[3][p] = grid[(p + 3) % 7];
                continue;
            }
            inputs[0][(p * stride) + r] = first;
            inputs[0][(p * stride) + g] = second;
            inputs[0][(p * stride) + b] = third;
            if (a >= 0)
                inputs[0][(p * stride) + a] = max;
        }
        return (width, inputs);
    }

    // The T.81/JFIF formulas in doubles: full-range BT.601 YCbCr, gray as Y, YCCK as inverted YCbCr to RGB plus K.
    // exact marks the samples that are copied or constant.
    private static (double[] Expected, bool[] Exact) Reference(
        string method,
        int bits,
        RgbLayout layout,
        int width,
        int[][] inputs
    )
    {
        int max = (1 << bits) - 1;
        double center = (max + 1) / 2;
        (int r, int g, int b, int a) = Offsets(layout);
        int pixel = PixelSize(layout);
        var expected = new List<double>();
        var exact = new List<bool>();
        void Add(double value, bool isExact)
        {
            expected.Add(value);
            exact.Add(isExact);
        }

        switch (method)
        {
            case "YCbCrToRgb":
            case "YcckToCmyk":
                for (int p = 0; p < width; p++)
                {
                    double y = inputs[0][p],
                        cb = inputs[1][p] - center,
                        cr = inputs[2][p] - center;
                    double[] rgb = [y + (1.402 * cr), y - (0.34414 * cb) - (0.71414 * cr), y + (1.772 * cb)];
                    if (method == "YcckToCmyk")
                    {
                        foreach (double value in rgb)
                            Add(max - Math.Clamp(Math.Round(value), 0, max), false);
                        Add(inputs[3][p], true);
                        continue;
                    }
                    var samples = new double[pixel];
                    var exactSamples = new bool[pixel];
                    samples[r] = rgb[0];
                    samples[g] = rgb[1];
                    samples[b] = rgb[2];
                    if (a >= 0)
                        (samples[a], exactSamples[a]) = (max, true);
                    for (int k = 0; k < pixel; k++)
                        Add(samples[k], exactSamples[k]);
                }
                break;
            case "YCbCrToGray":
                foreach (int y in inputs[0])
                    Add(y, true);
                break;
            case "GrayToRgb":
                foreach (int y in inputs[0])
                    for (int k = 0; k < pixel; k++)
                        Add(k == a ? max : y, true);
                break;
            default:
                var planes = new List<double>[] { [], [], [] };
                for (int p = 0; p < width; p++)
                {
                    double red = inputs[0][(p * pixel) + r],
                        green = inputs[0][(p * pixel) + g],
                        blue = inputs[0][(p * pixel) + b];
                    planes[0].Add((0.299 * red) + (0.587 * green) + (0.114 * blue));
                    planes[1].Add((-0.16874 * red) - (0.33126 * green) + (0.5 * blue) + center);
                    planes[2].Add((0.5 * red) - (0.41869 * green) - (0.08131 * blue) + center);
                }
                foreach (List<double> plane in method == "RgbToGray" ? planes[..1] : planes)
                foreach (double value in plane)
                    Add(value, false);
                break;
        }
        return ([.. expected], [.. exact]);
    }

    // Runs the method at the depth over width pixels: the scalar entry for the kernels with vector paths, the plain
    // entry otherwise. RgbToYCbCr returns its three planes one after another.
    private static int[] Run(string method, int bits, RgbLayout layout, int width, int[][] inputs)
    {
        int length = method switch
        {
            "YCbCrToRgb" or "GrayToRgb" => width * PixelSize(layout),
            "YcckToCmyk" => width * 4,
            "RgbToYCbCr" => width * 3,
            _ => width,
        };
        if (bits == 8)
        {
            byte[][] input = [.. inputs.Select(plane => plane.Select(value => (byte)value).ToArray())];
            var output = new byte[length];
            switch (method)
            {
                case "YCbCrToRgb":
                    JpegColor.YCbCrToRgbScalar(input[0], input[1], input[2], output, width, layout);
                    break;
                case "YCbCrToGray":
                    JpegColor.YCbCrToGray(input[0], output, width);
                    break;
                case "GrayToRgb":
                    JpegColor.GrayToRgb(input[0], output, width, layout);
                    break;
                case "YcckToCmyk":
                    JpegColor.YcckToCmyk(input[0], input[1], input[2], input[3], output, width);
                    break;
                case "RgbToYCbCr":
                    JpegColor.RgbToYCbCrScalar(
                        input[0],
                        width,
                        layout,
                        output.AsSpan(0, width),
                        output.AsSpan(width, width),
                        output.AsSpan(2 * width, width)
                    );
                    break;
                default:
                    JpegColor.RgbToGray(input[0], width, layout, output);
                    break;
            }
            return [.. output.Select(value => (int)value)];
        }

        ushort[][] wide = [.. inputs.Select(plane => plane.Select(value => (ushort)value).ToArray())];
        var wideOutput = new ushort[length];
        switch (method)
        {
            case "YCbCrToRgb":
                JpegColor.YCbCrToRgb(wide[0], wide[1], wide[2], wideOutput, width, layout, bits);
                break;
            case "YCbCrToGray":
                JpegColor.YCbCrToGray(wide[0], wideOutput, width, bits);
                break;
            case "GrayToRgb":
                JpegColor.GrayToRgb(wide[0], wideOutput, width, layout, bits);
                break;
            case "YcckToCmyk":
                JpegColor.YcckToCmyk(wide[0], wide[1], wide[2], wide[3], wideOutput, width, bits);
                break;
            case "RgbToYCbCr":
                JpegColor.RgbToYCbCr(
                    wide[0],
                    width,
                    layout,
                    wideOutput.AsSpan(0, width),
                    wideOutput.AsSpan(width, width),
                    wideOutput.AsSpan(2 * width, width),
                    bits
                );
                break;
            default:
                JpegColor.RgbToGray(wide[0], width, layout, wideOutput, bits);
                break;
        }
        return [.. wideOutput.Select(value => (int)value)];
    }
}
