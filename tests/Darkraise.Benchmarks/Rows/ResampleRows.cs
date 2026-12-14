using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.Benchmarks;

// benchmark.resample holds an Rgba8 4000x3000 and an Rgba8 800x600 image as PAM files; each row resizes the one its
// options name, once per pass, against stb_image_resize2.h. The rows run in the self compare mode: the two resamplers
// agree only within the conformance corpus's tolerance, so each side checksums its own output's raw bytes.
internal static class ResampleRows
{
    public const string LanczosDownId = "resample.lanczos3.down";
    public const string BicubicDownLinearId = "resample.bicubic.down.linear";
    public const string MitchellUpId = "resample.mitchell.up";

    public static RowResult Run(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes) =>
        Run(inputs, options, warmup, passes, null);

    internal static RowResult Run(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes, Action<PixelBuffer>? last)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var settings = RowOptions.Parse(options, "filter", "format", "source", "target", "linearLight");
        PixelFormat format = PamInputs.Format(settings.String("format"));
        var resample = new ResampleOptions
        {
            Filter = settings.Enum<ResampleFilter>("filter"),
            LinearLight = settings.Boolean("linearLight"),
        };
        SizeI target = settings.Size("target");
        using PixelBuffer source = PamInputs.Select(inputs, format, settings.Size("source"));
        PixelBuffer? output = null;
        try
        {
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    output?.Dispose();
                    output = Resampler.Resize(source, target, resample);
                }
            );
            last?.Invoke(output!);
            return new RowResult(times, PamInputs.ChecksumOf(output!), null);
        }
        finally
        {
            output?.Dispose();
        }
    }
}

// The options of a resampling or colour row: one JSON object with exactly the names the row reads.
internal sealed class RowOptions
{
    private readonly Dictionary<string, JsonElement> _values;

    private RowOptions(Dictionary<string, JsonElement> values) => _values = values;

    public static RowOptions Parse(string options, params string[] names)
    {
        Dictionary<string, JsonElement> values;
        try
        {
            using JsonDocument document = JsonDocument.Parse(options);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new BenchUsageException("the options must be a JSON object");
            values = document
                .RootElement.EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        }
        catch (JsonException e)
        {
            throw new BenchUsageException("the options are not JSON: " + e.Message);
        }

        if (values.Count != names.Length || names.Any(name => !values.ContainsKey(name)))
            throw new BenchUsageException("the options must name exactly " + string.Join(", ", names));
        return new RowOptions(values);
    }

    public string String(string name) =>
        _values[name].ValueKind == JsonValueKind.String
            ? _values[name].GetString()!
            : throw new BenchUsageException($"option {name} must be a string");

    public bool Boolean(string name) =>
        _values[name].ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new BenchUsageException($"option {name} must be true or false"),
        };

    public T Enum<T>(string name)
        where T : struct, Enum =>
        System.Enum.TryParse(String(name), ignoreCase: false, out T value) && System.Enum.IsDefined(value)
            ? value
            : throw new BenchUsageException($"option {name} names no {typeof(T).Name}: {String(name)}");

    // "<width>x<height>", both positive.
    public SizeI Size(string name)
    {
        string text = String(name);
        string[] parts = text.Split('x');
        if (
            parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height)
            && width > 0
            && height > 0
        )
        {
            return new SizeI(width, height);
        }

        throw new BenchUsageException($"option {name} must be <width>x<height>: {text}");
    }
}

// The PAM images of benchmark.resample and benchmark.colour (P7, one TUPLTYPE, MAXVAL 255 or 65535 with big-endian
// samples, as the PAM format stores them) and the raw-bytes checksum of a row's output.
internal static class PamInputs
{
    public static PixelFormat Format(string name) =>
        name switch
        {
            "Rgba8" => PixelFormat.Rgba8,
            "Rgb8" => PixelFormat.Rgb8,
            "Rgb16" => PixelFormat.Rgb16,
            "Cmyk8" => PixelFormat.Cmyk8,
            _ => throw new BenchUsageException("unsupported format " + name),
        };

    // The one input of the format and size, its samples in host byte order with tight rows.
    public static PixelBuffer Select(IReadOnlyList<byte[]> inputs, PixelFormat format, SizeI size)
    {
        byte[]? found = null;
        int offset = 0;
        foreach (byte[] input in inputs)
        {
            if (Header(input) is not var (headerFormat, width, height, start))
                continue;
            if (headerFormat != format || width != size.Width || height != size.Height)
                continue;
            if (found is not null)
                throw new InvalidDataException($"more than one {format} {size.Width}x{size.Height} input");
            found = input;
            offset = start;
        }

        if (found is null)
            throw new InvalidDataException($"no {format} {size.Width}x{size.Height} input");

        int bytes = size.Width * format.BytesPerPixel(0) * size.Height;
        if (found.Length - offset != bytes)
            throw new InvalidDataException(
                $"the {format} {size.Width}x{size.Height} input holds {found.Length - offset} sample bytes, not {bytes}"
            );
        byte[] samples = found.AsSpan(offset, bytes).ToArray();
        if (format.SampleType == SampleType.UInt16 && BitConverter.IsLittleEndian)
        {
            Span<ushort> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(samples.AsSpan());
            BinaryPrimitives.ReverseEndianness(words, words);
        }

        return PixelBuffer.Wrap(samples, size.Width, size.Height, format, size.Width * format.BytesPerPixel(0));
    }

    // FNV-1a over the rows without padding, in host byte order: what the native side hashes of its own buffer.
    public static string ChecksumOf(PixelBuffer buffer)
    {
        int rowBytes = buffer.Width * buffer.Format.BytesPerPixel(0);
        if (buffer.GetStride(0) == rowBytes)
            return Checksum.OfBytes(buffer.GetPlane(0).Span[..(rowBytes * buffer.Height)]);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return Checksum.OfBytes(bytes);
    }

    private static (PixelFormat Format, int Width, int Height, int Start)? Header(byte[] input)
    {
        ReadOnlySpan<byte> end = "ENDHDR\n"u8;
        if (!input.AsSpan().StartsWith("P7\n"u8))
            return null;
        int stop = input.AsSpan().IndexOf(end);
        if (stop < 0)
            throw new InvalidDataException("a PAM input has no ENDHDR line");

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in Encoding.ASCII.GetString(input, 3, stop - 3).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0)
                fields[line[..space]] = line[(space + 1)..];
        }

        int Number(string name) =>
            fields.TryGetValue(name, out string? text)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value > 0
                ? value
                : throw new InvalidDataException($"a PAM input has no valid {name}");

        PixelFormat format = (fields.GetValueOrDefault("TUPLTYPE"), Number("DEPTH"), Number("MAXVAL")) switch
        {
            ("RGB_ALPHA", 4, 255) => PixelFormat.Rgba8,
            ("RGB", 3, 255) => PixelFormat.Rgb8,
            ("RGB", 3, 65535) => PixelFormat.Rgb16,
            ("CMYK", 4, 255) => PixelFormat.Cmyk8,
            var other => throw new InvalidDataException($"a PAM input has an unsupported layout {other}"),
        };
        return (format, Number("WIDTH"), Number("HEIGHT"), stop + end.Length);
    }
}
