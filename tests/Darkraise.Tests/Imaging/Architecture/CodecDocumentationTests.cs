using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Architecture;

public sealed class CodecDocumentationTests
{
    private const BindingFlags PublicDeclared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Assembly Core = typeof(ImagingException).Assembly;

    [Fact]
    public void EveryPublicMember_IsDocumented()
    {
        string xmlPath = Path.ChangeExtension(Core.Location, ".xml");
        var documented = XDocument
            .Load(xmlPath)
            .Descendants("member")
            .Where(member => member.Element("summary") is not null || member.Element("inheritdoc") is not null)
            .Select(member => (string)member.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        string[] ids = [.. Core.GetExportedTypes().Where(InModule).SelectMany(DocIds)];
        Assert.Contains("T:Darkraise.Imaging.Codecs.CodecRegistry", ids);

        string[] missing = [.. ids.Where(id => !documented.Contains(id)).Order(StringComparer.Ordinal)];

        Assert.True(missing.Length == 0, $"{missing.Length} undocumented:\n{string.Join("\n", missing)}");
    }

    [Theory]
    [InlineData("## Codecs", "codecs")]
    [InlineData("## JPEG", "jpeg")]
    [InlineData("## PNG", "png")]
    [InlineData("## GIF", "gif")]
    [InlineData("## WebP", "webp")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string marker)
    {
        string[] readme = File.ReadAllLines(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        Assert.True(start >= 0, $"this file has no README:{marker} sample");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeCodecsSample()
    {
        byte[] bytes = PngFixture.Encode(5, 4, 8, 6, false, PngFixture.Samples(5, 4, 8, 6));
        // README:codecs
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8);

        using var stream = new MemoryStream();
        registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());

        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(stream.ToArray()), target: PixelFormat.Rgba8);
        // README:end

        Assert.Equal(PixelFormat.Rgba8, decoded.Format);
        Assert.Equal((buffer.Width, buffer.Height), (decoded.Width, decoded.Height));
        for (int y = 0; y < buffer.Height; y++)
            Assert.True(
                buffer.GetRow(0, y)[..(buffer.Width * 4)].SequenceEqual(decoded.GetRow(0, y)[..(decoded.Width * 4)]),
                $"row {y} differs"
            );
    }

    [Fact]
    public void ReadmeJpegSample()
    {
        byte[] jpeg = GradientJpeg(320, 240);
        // README:jpeg
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var sink = new BufferSink();
        var request = new DecodeRequest { TargetSize = new SizeI(40, 30) };
        ImageInfo info = registry.Decode(ByteSource.FromMemory(jpeg), request, sink);
        using PixelBuffer preview = sink.TakeBuffer();
        string[] notes = [.. info.Warnings.Select(warning => $"{warning.Code}: {warning.Message}")];

        using var stream = new MemoryStream();
        var options = new JpegEncoderOptions { Quality = 85, Progressive = true };
        registry.Encode("jpeg", [new EncodeFrame(preview)], stream, options);
        // README:end

        Assert.Equal((320, 240), (info.Width, info.Height));
        Assert.Equal((40, 30), (preview.Width, preview.Height));
        Assert.Empty(notes);
        byte[] encoded = stream.ToArray();
        Assert.True(encoded.AsSpan().IndexOf([(byte)0xFF, (byte)0xC2]) > 0, "the encode is not progressive");
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(encoded));
        Assert.Equal((40, 30), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void ReadmePngSample()
    {
        byte[] apng = ThreeFrameApng();
        // README:png
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(apng), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var stream = new MemoryStream();
        var options = new PngEncoderOptions { LoopCount = info.Animation?.LoopCount ?? 0 };
        EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
        registry.Encode("png", firstTwo, stream, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        ImageInfo written = registry.Identify(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(2, written.FrameCount);
        Assert.Equal(new[] { delays[0], delays[1] }, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    [Fact]
    public void ReadmeGifSample()
    {
        byte[] gif = ThreeFrameGif();
        // README:gif
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(gif), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var stream = new MemoryStream();
        var options = new GifEncoderOptions
        {
            Quantizer = PaletteQuantizer.Wu,
            Dither = PaletteDither.Ordered,
            LoopCount = info.Animation?.LoopCount ?? 1,
        };
        EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
        registry.Encode("gif", firstTwo, stream, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        ImageInfo written = registry.Identify(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(2, written.FrameCount);
        Assert.Equal(new[] { delays[0], delays[1] }, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    [Fact]
    public void ReadmeWebPSample()
    {
        byte[] webp = ThreeFrameWebP();
        // README:webp
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(webp), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var still = new MemoryStream();
        registry.Encode("webp", [new EncodeFrame(frames[0])], still, new WebPEncoderOptions { Lossless = true });

        using var animation = new MemoryStream();
        var options = new WebPEncoderOptions { Quality = 80, LoopCount = info.Animation?.LoopCount ?? 0 };
        EncodeFrame[] all = [.. delays.Select((delay, i) => new EncodeFrame(frames[i], delay))];
        registry.Encode("webp", all, animation, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        using PixelBuffer decodedStill = registry.DecodeToBuffer(
            ByteSource.FromMemory(still.ToArray()),
            target: PixelFormat.Rgba8
        );
        for (int y = 0; y < decodedStill.Height; y++)
            Assert.True(
                decodedStill.GetRow(0, y).SequenceEqual(frames[0].GetRow(0, y)),
                $"row {y} of the lossless still differs"
            );
        ImageInfo written = registry.Identify(ByteSource.FromMemory(animation.ToArray()));
        Assert.Equal(3, written.FrameCount);
        Assert.Equal(delays, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    private static byte[] ThreeFrameWebP()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i + 40));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("webp", frames, output, new WebPEncoderOptions { Lossless = true, LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    private static byte[] ThreeFrameGif()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i + 40));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("gif", frames, output, new GifEncoderOptions { LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    private static byte[] ThreeFrameApng()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", frames, output, new PngEncoderOptions { LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    // The README's frame sink: one BufferSink per frame, whose buffer the indexer takes on first use.
    private sealed class FrameBuffers : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];
        private readonly Dictionary<int, PixelBuffer> _taken = [];

        public PixelBuffer this[int index] =>
            _taken.TryGetValue(index, out PixelBuffer? buffer) ? buffer : _taken[index] = _sinks[index].TakeBuffer();

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public void Dispose()
        {
            foreach (PixelBuffer buffer in _taken.Values)
                buffer.Dispose();
            foreach (BufferSink sink in _sinks)
                sink.Dispose();
        }
    }

    private static byte[] GradientJpeg(int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]) = ((byte)x, (byte)y, (byte)(x + y));
        }
        using var output = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(buffer)], output, new JpegEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }

    private static bool InModule(Type type) =>
        type.Namespace is "Darkraise.IO" or "Darkraise.Imaging.Pixels" or "Darkraise.Imaging.Codecs"
        || type.Namespace?.StartsWith("Darkraise.Imaging.Codecs.", StringComparison.Ordinal) == true;

    // Compiler-synthesised record members (Equals, GetHashCode, Deconstruct, operators, <Clone>$) carry no source to
    // document and are left out; property and event accessors are documented through their property or event.
    private static IEnumerable<string> DocIds(Type type)
    {
        string typeId = TypeName(type);
        yield return "T:" + typeId;
        if (type.IsSubclassOf(typeof(Delegate)))
            yield break;
        var accessors = new HashSet<MethodInfo>();
        foreach (PropertyInfo property in type.GetProperties(PublicDeclared))
        {
            accessors.UnionWith(property.GetAccessors(nonPublic: true));
            if (!Synthesised(property))
                yield return $"P:{typeId}.{property.Name}{Parameters(property.GetIndexParameters())}";
        }
        foreach (EventInfo @event in type.GetEvents(PublicDeclared))
        {
            accessors.UnionWith([@event.AddMethod!, @event.RemoveMethod!]);
            yield return $"E:{typeId}.{@event.Name}";
        }
        foreach (FieldInfo field in type.GetFields(PublicDeclared))
            if (!field.IsSpecialName)
                yield return $"F:{typeId}.{field.Name}";
        foreach (
            ConstructorInfo constructor in type.GetConstructors(
                BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance
            )
        )
            if (!Synthesised(constructor))
                yield return $"M:{typeId}.#ctor{Parameters(constructor.GetParameters())}";
        foreach (MethodInfo method in type.GetMethods(PublicDeclared))
        {
            if (accessors.Contains(method) || Synthesised(method))
                continue;
            string arity = method.IsGenericMethodDefinition ? $"``{method.GetGenericArguments().Length}" : "";
            string conversion = method.Name is "op_Implicit" or "op_Explicit" ? "~" + TypeRef(method.ReturnType) : "";
            yield return $"M:{typeId}.{method.Name}{arity}{Parameters(method.GetParameters())}{conversion}";
        }
    }

    private static bool Synthesised(MemberInfo member) => member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static string Parameters(ParameterInfo[] parameters) =>
        parameters.Length == 0 ? "" : $"({string.Join(",", parameters.Select(parameter => TypeRef(parameter.ParameterType)))})";

    private static string TypeName(Type type) => (type.FullName ?? type.Name).Replace('+', '.');

    private static string TypeRef(Type type)
    {
        if (type.IsByRef)
            return TypeRef(type.GetElementType()!) + "@";
        if (type.IsPointer)
            return TypeRef(type.GetElementType()!) + "*";
        if (type.IsArray)
            return TypeRef(type.GetElementType()!)
                + (type.GetArrayRank() == 1 ? "[]" : $"[{string.Join(",", Enumerable.Repeat("0:", type.GetArrayRank()))}]");
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is null ? "`" : "``") + type.GenericParameterPosition;
        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string name = TypeName(definition);
            name = name[..name.IndexOf('`', StringComparison.Ordinal)];
            return $"{name}{{{string.Join(",", type.GetGenericArguments().Select(TypeRef))}}}";
        }
        return TypeName(type);
    }

    // Not [CallerFilePath]: a CI build (ContinuousIntegrationBuild) maps source paths to "/_/".
    private static string ThisFile() =>
        Path.Combine(RepositoryRoot(), "tests", "Darkraise.Tests", "Imaging", "Architecture", "CodecDocumentationTests.cs");

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
