using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class ServingConformanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool WritesReferences => Environment.GetEnvironmentVariable("DARKRAISE_WRITE_SERVING_REFERENCES") == "1";

    public static IEnumerable<TheoryDataRow<string>> Cases() => ServingCorpus.Cases.Select(c => new TheoryDataRow<string>(c.Id));

    public static IEnumerable<TheoryDataRow<string>> OrientationCases() =>
        ServingCorpus.Cases.Where(c => c.Corners is not null).Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void Serve_equals_composition(string id)
    {
        ServingCase row = ServingCorpus.Case(id);
        string[] references = [.. Enumerable.Range(0, row.Outputs.Count).Select(row.Reference)];
        ServingCorpus.SkipOrFail(WritesReferences ? [row.Source] : [row.Source, .. references]);
        byte[] file = File.ReadAllBytes(ServingCorpus.Path(row.Source));
        var destinations = row.Outputs.Select(_ => new MemoryStream()).ToArray();

        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            row.Request(destinations),
            CodecRegistry.CreateDefault(),
            Ct
        );

        if (row.DecodedSize is { } decodedSize)
            Assert.Equal(decodedSize, result.DecodedSize);
        for (int index = 0; index < row.Outputs.Count; index++)
        {
            ServeOutput output = row.Output(index, Stream.Null);
            byte[] composed = ServingComposition.Compose(file, row.Hint, output, result.DecodedSize, Ct);
            byte[] served = destinations[index].ToArray();
            Assert.True(
                composed.AsSpan().SequenceEqual(served),
                $"{id} output {index}: Serving wrote {served.Length} bytes that differ from the composition's {composed.Length}"
            );
            string reference = ServingCorpus.Path(references[index]);
            if (WritesReferences)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(reference)!);
                File.WriteAllBytes(reference, composed);
                continue;
            }
            Assert.True(
                File.ReadAllBytes(reference).AsSpan().SequenceEqual(composed),
                $"{id} output {index}: the composition differs from {references[index]}"
            );
        }
    }

    [Theory]
    [MemberData(nameof(OrientationCases))]
    public void Upright_corners(string id)
    {
        ServingCase row = ServingCorpus.Case(id);
        ServingCorpus.SkipOrFail(row.Source);
        byte[] file = File.ReadAllBytes(ServingCorpus.Path(row.Source));
        var destination = new MemoryStream();

        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            row.Request([destination]),
            CodecRegistry.CreateDefault(),
            Ct
        );

        Assert.Equal(row.Orientation, result.Source.Orientation);
        using var sink = new BufferSink();
        ImageInfo served = CodecRegistry
            .CreateDefault()
            .Decode(ByteSource.FromMemory(destination.ToArray()), new DecodeRequest(), sink, null, Ct);
        Assert.Equal(1, served.Orientation);
        using PixelBuffer image = sink.TakeBuffer();
        SizeI upright = row.UprightSize!.Value;
        long skew = Math.Abs(((long)image.Width * upright.Height) - ((long)image.Height * upright.Width));
        Assert.True(
            skew < Math.Max(upright.Width, upright.Height),
            $"{id}: {image.Width}x{image.Height} does not have the upright aspect ratio of {upright.Width}x{upright.Height}"
        );

        int channels = image.Format.BytesPerPixel(0);
        Assert.Equal(ColorModel.Rgb, image.Format.ColorModel);
        (int X, int Y)[] corners = [(0, 0), (image.Width - 1, 0), (0, image.Height - 1), (image.Width - 1, image.Height - 1)];
        for (int corner = 0; corner < corners.Length; corner++)
        {
            ReadOnlySpan<byte> pixel = image.GetRow(0, corners[corner].Y).Slice(corners[corner].X * channels, 3);
            byte[] want = row.Corners![corner];
            int difference = Math.Max(
                Math.Abs(pixel[0] - want[0]),
                Math.Max(Math.Abs(pixel[1] - want[1]), Math.Abs(pixel[2] - want[2]))
            );
            Assert.True(
                difference <= row.CornerTolerance,
                $"{id}: corner {corner} is ({pixel[0]}, {pixel[1]}, {pixel[2]}), the upright source's ({want[0]}, {want[1]}, {want[2]}), {difference} apart"
            );
        }
    }
}

// One case of conformance/serving/cases.json: a source and the outputs it is served to.
internal sealed record ServingCase(
    string Id,
    string Source,
    IReadOnlyList<JsonObject> Outputs,
    SizeI? DecodedSize,
    int? Orientation,
    SizeI? UprightSize,
    int CornerTolerance,
    IReadOnlyList<byte[]>? Corners
)
{
    // The extension hint the memory probe derives from the file name; the tests pass the same.
    public string Hint => System.IO.Path.GetExtension(Source);

    public string Reference(int index) => $"references/{Id}-{index}.{(string)Outputs[index]["format"]!}";

    public ServeRequest Request(IReadOnlyList<Stream> destinations, long? budget = null)
    {
        var request = new ServeRequest
        {
            Outputs = [.. destinations.Select((destination, index) => Output(index, destination))],
            ExtensionHint = Hint,
        };
        return budget is { } bytes ? request with { MemoryBudget = bytes } : request;
    }

    public ServeOutput Output(int index, Stream destination)
    {
        JsonObject output = Outputs[index];
        JsonArray size = output["size"]!.AsArray();
        return new ServeOutput
        {
            Destination = destination,
            FormatId = (string)output["format"]!,
            Size = new SizeI((int)size[0]!, (int)size[1]!),
            Mode = Enum.Parse<ResizeMode>((string)output["mode"]!, ignoreCase: true),
            AllowUpscale = (bool?)output["allowUpscale"] ?? false,
            LinearLight = (bool?)output["linearLight"] ?? false,
            Animate = (bool?)output["animate"] ?? false,
            Metadata = Enum.Parse<MetadataScope>((string?)output["metadata"] ?? "none", ignoreCase: true),
            Profile = (string?)output["profile"] switch
            {
                null => null,
                "display-p3" => ColorProfile.DisplayP3,
                string other => throw new InvalidDataException($"{Id}: unknown profile '{other}'"),
            },
        };
    }
}

// The serving corpus (conformance/serving): cases.json in git, the sources and references in LFS.
internal static class ServingCorpus
{
    private const string AssetId = "conformance.serving";

    private static readonly Lazy<IReadOnlyList<ServingCase>> s_cases = new(Load);

    public static IReadOnlyList<ServingCase> Cases => s_cases.Value;

    public static ServingCase Case(string id) => Cases.Single(c => c.Id == id);

    public static string Path(string relative) =>
        VerificationAssets.Path(System.IO.Path.Combine("conformance", "serving", relative));

    // Skips a row whose gate is not selected or whose files are not fetched, and fails it when its gate was asked for.
    public static void SkipOrFail(params string[] files)
    {
        AssetGate gate = VerificationAssets.Locate().Register.ById(AssetId).Gate;
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            Assert.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        foreach (string file in files)
        {
            string path = Path(file);
            string? missing =
                !File.Exists(path) ? $"corpus not generated: {file}"
                : IsPointer(path) ? $"LFS object not fetched: {file}"
                : null;
            if (missing is null)
                continue;
            if (gates is ConformanceGates.Only)
                Assert.Fail(missing);
            Assert.Skip(missing);
        }
    }

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[24];
        using FileStream stream = File.OpenRead(path);
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head[..read].StartsWith("version https://git-lfs"u8);
    }

    private static List<ServingCase> Load()
    {
        string path = Path("cases.json");
        if (!File.Exists(path))
            return [];
        JsonNode root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path} is empty");
        if ((int?)root["schemaVersion"] != 1)
            throw new InvalidDataException($"{path}: schemaVersion is not 1");
        var cases = new List<ServingCase>();
        foreach (JsonNode? node in root["cases"]!.AsArray())
        {
            JsonObject row = node!.AsObject();
            string id = (string)row["id"]!;
            JsonObject? corners = row["corners"]?.AsObject();
            cases.Add(
                new ServingCase(
                    id,
                    (string)row["source"]!,
                    [.. row["outputs"]!.AsArray().Select(o => o!.AsObject())],
                    Size(row["decodedSize"]),
                    (int?)row["orientation"],
                    Size(row["uprightSize"]),
                    (int?)corners?["tolerance"] ?? 0,
                    corners is null
                        ? null
                        : [.. corners["colours"]!.AsArray().Select(c => c!.AsArray().Select(v => (byte)(int)v!).ToArray())]
                )
            );
        }
        return cases;

        static SizeI? Size(JsonNode? node) => node is JsonArray size ? new SizeI((int)size[0]!, (int)size[1]!) : null;
    }
}

// The serve computed by hand, in the pipeline's order: the codec's decode at the scale Serving decoded at, the resize
// in stored orientation (Cover's centred region), the colour step on the resized pixels, the orientation on the whole
// buffer, then the output's encoder with Serving's options; an animated output is the push path fed whole frames.
internal static class ServingComposition
{
    public static byte[] Compose(byte[] file, string? hint, ServeOutput output, SizeI decodedSize, CancellationToken ct)
    {
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo info = codecs.Identify(source, DecodeLimits.Default, hint, ct);
        int orientation = info.Orientation;
        bool transposed = orientation is >= 5 and <= 8;
        var stored = new SizeI(info.Width, info.Height);
        SizeI target = Target(transposed ? Swap(stored) : stored, output);
        SizeI preOrientation = transposed ? Swap(target) : target;
        bool animated = output.Animate && info.Animation is not null;
        IImageCodec encoder =
            codecs.Find(output.FormatId, CodecCapabilities.Encode | (output.Animate ? CodecCapabilities.MultiFrameEncode : 0))
            ?? throw new InvalidOperationException($"no codec encodes {output.FormatId}");
        var decode = new DecodeRequest { TargetSize = decodedSize == stored ? null : decodedSize };
        using var encoded = new MemoryStream();

        if (!animated)
        {
            using var sink = new BufferSink();
            ImageInfo decoded = codecs.Decode(source, decode, sink, hint, ct);
            using PixelBuffer whole = sink.TakeBuffer();
            Assert.Equal(decodedSize, new SizeI(whole.Width, whole.Height));
            using PixelBuffer frame = Frame(whole, output, preOrientation, orientation, ct);
            EncodeStill(codecs, encoder, output, Blocks(decoded), frame, encoded, ct);
            return encoded.ToArray();
        }

        int maxFrames = new ServeRequest { Outputs = [output] }.MaxOutputFrames;
        using var frames = new ComposedFrames(codecs, encoder, output, Blocks(info), info.Animation!.LoopCount, encoded, ct)
        {
            PreOrientation = preOrientation,
            Orientation = orientation,
            DecodedSize = decodedSize,
            MaxFrames = maxFrames,
        };
        codecs.DecodeFrames(source, decode, frames, hint, ct);
        frames.Finish();
        return encoded.ToArray();
    }

    private static ImageMetadata Blocks(ImageInfo info) => new(info.IccProfile, info.Exif, info.Xmp, info.Iptc);

    private static void EncodeStill(
        CodecRegistry codecs,
        IImageCodec encoder,
        ServeOutput output,
        ImageMetadata blocks,
        PixelBuffer frame,
        Stream encoded,
        CancellationToken ct
    )
    {
        (ImageMetadata kept, _) = OutputEncoder.Metadata(blocks, output.Metadata, encoder);
        PixelBuffer prepared = OutputEncoder.Prepare(frame, encoder, output);
        try
        {
            codecs.Encode(output.FormatId, [new EncodeFrame(prepared)], encoded, OutputEncoder.Options(output, kept, null), ct);
        }
        finally
        {
            if (!ReferenceEquals(prepared, frame))
                prepared.Dispose();
        }
    }

    // Fit: the largest size of the source's aspect ratio inside the box, never above the source without upscaling;
    // Cover: the box, each side capped at the source's without upscaling; Exact: the box.
    private static SizeI Target(SizeI oriented, ServeOutput output)
    {
        SizeI box = output.Size;
        switch (output.Mode)
        {
            case ResizeMode.Exact:
                return box;
            case ResizeMode.Cover:
                return output.AllowUpscale
                    ? box
                    : new SizeI(Math.Min(box.Width, oriented.Width), Math.Min(box.Height, oriented.Height));
        }

        bool widthBound = (long)box.Width * oriented.Height <= (long)box.Height * oriented.Width;
        int side = widthBound ? box.Width : box.Height;
        int sourceSide = widthBound ? oriented.Width : oriented.Height;
        if (!output.AllowUpscale && side >= sourceSide)
            return oriented;
        return widthBound
            ? new SizeI(box.Width, Math.Max(1, Round((long)box.Width * oriented.Height, oriented.Width)))
            : new SizeI(Math.Max(1, Round((long)box.Height * oriented.Width, oriented.Height)), box.Height);
    }

    // The resized, colour-converted and upright pixels of one decoded frame.
    private static PixelBuffer Frame(
        PixelBuffer whole,
        ServeOutput output,
        SizeI preOrientation,
        int orientation,
        CancellationToken ct
    )
    {
        PixelFormat format = whole.Format;
        RectI? region =
            output.Mode == ResizeMode.Cover ? CoverRegion(new SizeI(whole.Width, whole.Height), preOrientation) : null;
        var options = new ResampleOptions
        {
            Filter = output.Filter,
            LinearLight = output.LinearLight && format.ColorModel is ColorModel.Gray or ColorModel.Rgb,
            SourceRegion = region,
        };
        using PixelBuffer resized = Resampler.Resize(whole, preOrientation, options, ct);
        bool staysGray = format.ColorModel == ColorModel.Gray && whole.IccProfile is null && output.Profile is null;
        if (staysGray)
            return Orient(resized, orientation);
        resized.IccProfile = whole.IccProfile;
        using PixelBuffer converted = ColorConverter.Convert(resized, output.Profile ?? ColorProfile.SRgb, cancellationToken: ct);
        return Orient(converted, orientation);
    }

    // Section 3's centred crop: for decoded W×H and target w×h, H·w/h by H when W·h > H·w, else W by W·h/w.
    private static RectI CoverRegion(SizeI decoded, SizeI target)
    {
        long w = decoded.Width;
        long h = decoded.Height;
        (int width, int height) =
            w * target.Height > h * target.Width
                ? (Math.Max(1, Round(h * target.Width, target.Height)), decoded.Height)
                : (decoded.Width, Math.Max(1, Round(w * target.Height, target.Width)));
        return new RectI((decoded.Width - width) / 2, (decoded.Height - height) / 2, width, height);
    }

    private static int Round(long numerator, long denominator) =>
        (int)Math.Round((decimal)numerator / denominator, MidpointRounding.AwayFromZero);

    // Every destination pixel gathered from the stored pixel the EXIF orientation puts there.
    private static PixelBuffer Orient(PixelBuffer stored, int orientation)
    {
        (bool transpose, bool flipX, bool flipY) = ExifOrientationTransform.For(orientation);
        int width = transpose ? stored.Height : stored.Width;
        int height = transpose ? stored.Width : stored.Height;
        int bytes = stored.Format.BytesPerPixel(0);
        PixelBuffer upright = PixelBuffer.Allocate(width, height, stored.Format);
        for (int dy = 0; dy < height; dy++)
        {
            Span<byte> row = upright.GetRow(0, dy);
            for (int dx = 0; dx < width; dx++)
            {
                int gx = flipX ? width - 1 - dx : dx;
                int gy = flipY ? height - 1 - dy : dy;
                (int sx, int sy) = transpose ? (gy, gx) : (gx, gy);
                stored.GetRow(0, sy).Slice(sx * bytes, bytes).CopyTo(row[(dx * bytes)..]);
            }
        }
        return upright;
    }

    private static SizeI Swap(SizeI size) => new(size.Height, size.Width);

    // Composes each frame once the next begins (its rows are then complete) and pushes the one before it, as Serving
    // begins its push encoder at frame 1; a sequence that keeps one frame is encoded as a still.
    private sealed class ComposedFrames(
        CodecRegistry codecs,
        IImageCodec encoder,
        ServeOutput output,
        ImageMetadata blocks,
        int sourceLoopCount,
        Stream encoded,
        CancellationToken ct
    ) : IFrameSink, IDisposable
    {
        private BufferSink? _current;
        private TimeSpan _delay;
        private (PixelBuffer Frame, TimeSpan Delay)? _pending;
        private IPushEncodeSession? _session;

        public required SizeI PreOrientation { get; init; }
        public required int Orientation { get; init; }
        public required SizeI DecodedSize { get; init; }
        public required int MaxFrames { get; init; }

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Complete();
            if (index >= MaxFrames)
                return null;
            _delay = OutputEncoder.Delay(output.FormatId, delay);
            _current = new BufferSink();
            return _current;
        }

        public void Finish()
        {
            Complete();
            (PixelBuffer frame, TimeSpan delay) = _pending ?? throw new InvalidOperationException("no frame was decoded");
            if (_session is null)
            {
                EncodeStill(codecs, encoder, output, blocks, frame, encoded, ct);
                return;
            }
            Push(frame, delay);
            _session.Finish();
        }

        public void Dispose()
        {
            _current?.Dispose();
            _pending?.Frame.Dispose();
            _pending = null;
            _session?.Dispose();
        }

        private void Complete()
        {
            if (_current is null)
                return;
            using PixelBuffer whole = _current.TakeBuffer();
            _current.Dispose();
            _current = null;
            Assert.Equal(DecodedSize, new SizeI(whole.Width, whole.Height));
            PixelBuffer composed = Frame(whole, output, PreOrientation, Orientation, ct);
            if (_pending is { } previous)
            {
                if (_session is null)
                {
                    (ImageMetadata kept, _) = OutputEncoder.Metadata(blocks, output.Metadata, encoder);
                    EncoderOptions options = OutputEncoder.Options(output, kept, output.LoopCount ?? sourceLoopCount);
                    Assert.True(AnimatedOutput.Pushes(encoder, options), $"{output.FormatId} has no push encoder");
                    _session = ((IPushEncodingCodec)encoder).BeginPush(encoded, options, ct);
                }
                Push(previous.Frame, previous.Delay);
            }
            _pending = (composed, _delay);
        }

        private void Push(PixelBuffer frame, TimeSpan delay)
        {
            PixelBuffer prepared = OutputEncoder.Prepare(frame, encoder, output);
            try
            {
                _session!.Add(new EncodeFrame(prepared, delay));
            }
            finally
            {
                if (!ReferenceEquals(prepared, frame))
                    prepared.Dispose();
                frame.Dispose();
                if (_pending?.Frame == frame)
                    _pending = null;
            }
        }
    }
}
