using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;

namespace Darkraise.Imaging.MemoryProbe;

// darkraise-memory-probe: runs one measured operation in a process of its own and prints one JSON line,
// {"peak", "budget", "samples", "outcome", "detail"}; an outcome other than "ok" is data, so the exit code is 0. The
// serve verb's detail is the exception's message when its outcome is not "ok".
internal static class Program
{
    private const long Calibration = 64L * 1024 * 1024;
    private const long ShareSlack = 4 * 1024 * 1024;
    private const long Step = 4096;
    private const int Box = 512;

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine(
                "usage: darkraise-memory-probe calibrate | decode --source FILE [...] | serve --source FILE --request JSON"
            );
            return 2;
        }
        Dictionary<string, string?> options = Options(args.AsSpan(1));
        Result result = args[0] switch
        {
            "calibrate" => Calibrate(),
            "decode" when options.ContainsKey("frames") => DecodeFrames(options),
            "decode" => Decode(options),
            "serve" => Serve(options),
            _ => throw new ArgumentException($"Unknown verb {args[0]}."),
        };
        Console.WriteLine(result.ToJson());
        return 0;
    }

    private static Result Calibrate()
    {
        using var meter = new LiveBytesMeter(Calibration);
        var detail = new Dictionary<string, long>();

        meter.Reset();
        byte[] rented = ArrayPool<byte>.Shared.Rent(1_000_000);
        detail["byteRentPeak"] = meter.Peak;
        ArrayPool<byte>.Shared.Return(rented);
        detail["byteAfterReturn"] = meter.Current();
        detail["byteRentLength"] = rented.Length;

        meter.Reset();
        uint[] words = ArrayPool<uint>.Shared.Rent(250_000);
        detail["uintRentPeak"] = meter.Peak;
        ArrayPool<uint>.Shared.Return(words);
        detail["uintAfterReturn"] = meter.Current();

        meter.Reset();
        HoldPlainArray(Calibration / 32);
        detail["plainPeak"] = meter.Peak;

        string outcome = meter.UnknownPool is null ? "ok" : "UnknownPool";
        detail["unknownPool"] = meter.UnknownPool ?? 0;
        return new Result(
            detail.Values.Max(),
            Calibration,
            meter.Samples,
            outcome,
            JsonSerializer.Serialize(detail, ProbeJson.Default.DictionaryStringInt64)
        );
    }

    // An 8 MiB array held, with no pool or hook call, while `garbage` bytes of small arrays are allocated, then dropped.
    private static void HoldPlainArray(long garbage)
    {
        byte[] held = new byte[8 * 1024 * 1024];
        held[^1] = 1;
        long allocated = 0;
        object? sink = null;
        while (allocated < garbage)
        {
            sink = new byte[256];
            allocated += 256;
        }
        GC.KeepAlive(sink);
        GC.KeepAlive(held);
    }

    private static Result Decode(Dictionary<string, string?> options)
    {
        string path = options["source"] ?? throw new ArgumentException("--source is required.");
        int divisor = options.TryGetValue("divisor", out string? k) ? int.Parse(k!, CultureInfo.InvariantCulture) : 1;
        int units = options.TryGetValue("units-per-byte", out string? u) ? int.Parse(u!, CultureInfo.InvariantCulture) : 1;
        byte[] bytes = File.ReadAllBytes(path);
        using IByteSource source = ByteSource.FromMemory(bytes);
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        ImageInfo info = codecs.Identify(source, extensionHint: Path.GetExtension(path));
        SizeI box = Fit(info.Width, info.Height);
        string hint = Path.GetExtension(path);
        Func<long, bool> accepts = limit => TryDecode(codecs, source, hint, limit, box);

        long required;
        long share;
        if (options.TryGetValue("share", out string? fixedShare))
        {
            share = long.Parse(fixedShare!, CultureInfo.InvariantCulture);
            required = (share - ShareSlack) / divisor * units;
        }
        else
        {
            long? found = Smallest(accepts, (long)info.Width * info.Height * 16 + ShareSlack);
            if (found is null)
                return new Result(0, null, 0, "RefusedAtDefault", null);
            required = found.Value;
            share = divisor * required / units + ShareSlack;
        }

        var detail = new Dictionary<string, long>
        {
            ["required"] = required,
            ["share"] = share,
            ["divisor"] = divisor,
            ["unitsPerByte"] = units,
            ["sourceBytes"] = bytes.Length,
            ["storedWidth"] = info.Width,
            ["storedHeight"] = info.Height,
            ["bytesPerPixel"] = info.PixelFormat.BytesPerPixel(0),
        };
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        using var meter = new LiveBytesMeter(share);
        string outcome = Run(() => Decode(codecs, source, hint, share / divisor * units, box));
        if (meter.UnknownPool is not null)
            outcome = "UnknownPool";
        return new Result(
            meter.Peak,
            share,
            meter.Samples,
            outcome,
            JsonSerializer.Serialize(detail, ProbeJson.Default.DictionaryStringInt64)
        );
    }

    // Serves --source as the request --request names: {"outputs": [{"format", "size", "mode", "animate", "allowUpscale",
    // "linearLight", "metadata", "profile"}], "budget"}, where size is one number (a square box) or [width, height], into
    // Stream.Null destinations; the outputs of conformance/serving/cases.json have this form.
    private static Result Serve(Dictionary<string, string?> options)
    {
        string path = options["source"] ?? throw new ArgumentException("--source is required.");
        string json = options["request"] ?? throw new ArgumentException("--request is required.");
        using IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(path));
        ServeRequest request = ServeRequestFrom(json, Path.GetExtension(path));
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        using var meter = new LiveBytesMeter(request.MemoryBudget);
        string? message = null;
        string outcome = Run(() => ImageServer.Serve(source, request), e => message = e.Message);
        if (meter.UnknownPool is not null)
            outcome = "UnknownPool";
        return new Result(meter.Peak, request.MemoryBudget, meter.Samples, outcome, message);
    }

    private static ServeRequest ServeRequestFrom(string json, string extension)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        var outputs = new List<ServeOutput>();
        foreach (JsonElement output in root.GetProperty("outputs").EnumerateArray())
        {
            JsonElement size = output.GetProperty("size");
            SizeI box =
                size.ValueKind == JsonValueKind.Array
                    ? new SizeI(size[0].GetInt32(), size[1].GetInt32())
                    : new SizeI(size.GetInt32(), size.GetInt32());
            outputs.Add(
                new ServeOutput
                {
                    Destination = Stream.Null,
                    FormatId = output.GetProperty("format").GetString()!,
                    Size = box,
                    Mode = output.TryGetProperty("mode", out JsonElement mode)
                        ? Enum.Parse<ResizeMode>(mode.GetString()!, ignoreCase: true)
                        : ResizeMode.Fit,
                    Animate = output.TryGetProperty("animate", out JsonElement animate) && animate.GetBoolean(),
                    AllowUpscale = output.TryGetProperty("allowUpscale", out JsonElement upscale) && upscale.GetBoolean(),
                    LinearLight = output.TryGetProperty("linearLight", out JsonElement linear) && linear.GetBoolean(),
                    Metadata = output.TryGetProperty("metadata", out JsonElement metadata)
                        ? Enum.Parse<MetadataScope>(metadata.GetString()!, ignoreCase: true)
                        : MetadataScope.None,
                    Profile = output.TryGetProperty("profile", out JsonElement profile)
                        ? profile.GetString() switch
                        {
                            "display-p3" => ColorProfile.DisplayP3,
                            string other => throw new ArgumentException($"Unknown profile '{other}'."),
                            null => null,
                        }
                        : null,
                }
            );
        }

        var request = new ServeRequest { Outputs = outputs, ExtensionHint = extension };
        return root.TryGetProperty("budget", out JsonElement budget)
            ? request with
            {
                MemoryBudget = budget.GetInt64(),
            }
            : request;
    }

    // Reports the frames the decoder began after the sink returned null at --stop-after, and the smallest limit it accepts.
    private static Result DecodeFrames(Dictionary<string, string?> options)
    {
        string path = options["source"] ?? throw new ArgumentException("--source is required.");
        int stopAfter = int.Parse(options["stop-after"] ?? "2147483647", CultureInfo.InvariantCulture);
        using IByteSource source = ByteSource.FromMemory(File.ReadAllBytes(path));
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        long? charged = Smallest(
            limit => Succeeds(() => DecodeFrames(codecs, source, limit, stopAfter)),
            DecodeLimits.Default.MaxDecompressedBytes
        );
        if (charged is null)
            return new Result(0, null, 0, "RefusedAtDefault", null);
        var sink = new CountingFrames(stopAfter);
        string outcome = Run(() => codecs.DecodeFrames(source, new DecodeRequest { Limits = Limit(charged.Value) }, sink));
        var detail = new Dictionary<string, long> { ["framesDecoded"] = sink.FramesDecoded, ["charged"] = charged.Value };
        return new Result(0, null, 0, outcome, JsonSerializer.Serialize(detail, ProbeJson.Default.DictionaryStringInt64));
    }

    private static void DecodeFrames(CodecRegistry codecs, IByteSource source, long limit, int stopAfter) =>
        codecs.DecodeFrames(source, new DecodeRequest { Limits = Limit(limit) }, new CountingFrames(stopAfter));

    private static bool TryDecode(CodecRegistry codecs, IByteSource source, string hint, long limit, SizeI box) =>
        Succeeds(() => Decode(codecs, source, hint, limit, box));

    private static void Decode(CodecRegistry codecs, IByteSource source, string hint, long limit, SizeI box)
    {
        using var resampler = new ResamplingSink(new DiscardSink(), box);
        codecs.Decode(source, new DecodeRequest { Limits = Limit(limit) }, resampler, hint);
    }

    // The smallest multiple of 4 KiB the decode accepts, by bisection below `start` (then below the default limit).
    private static long? Smallest(Func<long, bool> accepts, long start)
    {
        long ceiling = DecodeLimits.Default.MaxDecompressedBytes;
        long hi = Math.Min(Round(start), ceiling);
        if (!accepts(hi))
        {
            hi = ceiling;
            if (!accepts(hi))
                return null;
        }
        long lo = 0;
        while (hi - lo > Step)
        {
            long mid = Round((lo + hi) / 2);
            if (mid <= lo)
                mid = lo + Step;
            if (accepts(mid))
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    private static long Round(long bytes) => (bytes + Step - 1) / Step * Step;

    private static DecodeLimits Limit(long bytes) => DecodeLimits.Default with { MaxDecompressedBytes = bytes };

    private static bool Succeeds(Action decode)
    {
        try
        {
            decode();
            return true;
        }
        catch (ImageLimitExceededException)
        {
            return false;
        }
    }

    private static string Run(Action action, Action<Exception>? failed = null)
    {
        try
        {
            action();
            return "ok";
        }
        catch (Exception e)
        {
            failed?.Invoke(e);
            return e.GetType().Name;
        }
    }

    private static SizeI Fit(int width, int height)
    {
        double scale = Math.Min(1.0, (double)Box / Math.Max(width, height));
        return new SizeI(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    private static Dictionary<string, string?> Options(ReadOnlySpan<string> args)
    {
        var options = new Dictionary<string, string?>();
        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i].StartsWith("--", StringComparison.Ordinal)
                ? args[i][2..]
                : throw new ArgumentException($"Unexpected {args[i]}.");
            bool hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            options[name] = hasValue ? args[++i] : null;
        }
        return options;
    }

    private sealed record Result(long Peak, long? Budget, int Samples, string Outcome, string? Detail)
    {
        public string ToJson()
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("peak", Peak);
                if (Budget is { } budget)
                    writer.WriteNumber("budget", budget);
                else
                    writer.WriteNull("budget");
                writer.WriteNumber("samples", Samples);
                writer.WriteString("outcome", Outcome);
                writer.WriteString("detail", Detail);
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    private sealed class DiscardSink : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    // Counts the frames a decoder begins: those before the first null, and every one it begins after a null.
    private sealed class CountingFrames(int stopAfter) : IFrameSink
    {
        private int _calls;
        private int _afterNull;
        private bool _sawNull;

        public int FramesDecoded => _afterNull > 0 ? _calls : Math.Min(_calls, stopAfter);

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            _calls++;
            if (_sawNull)
                _afterNull++;
            if (index < stopAfter)
                return new DiscardSink();
            _sawNull = true;
            return null;
        }
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, long>))]
internal sealed partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext;
