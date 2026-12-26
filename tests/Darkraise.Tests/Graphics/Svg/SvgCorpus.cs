using System.IO.Compression;
using System.Text.Json;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Text.FontCollections;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Graphics.Svg;

/// <summary>resvg's tests as conformance/svg keeps them (the README's "SVG").</summary>
internal sealed class SvgCorpus
{
    internal const string Asset = "conformance.svg";

    private static readonly Lazy<SvgCorpus> Loaded = new(() => new SvgCorpus());

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    private SvgCorpus()
    {
        using ZipArchive archive = ZipFile.OpenRead(Path("cases/resvg.zip"));
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            byte[] bytes = new byte[entry.Length];
            using Stream stream = entry.Open();
            stream.ReadExactly(bytes);
            _files.Add(entry.FullName, bytes);
        }

        var fonts = new FontCollectionBuilder();
        foreach (string name in _files.Keys.Where(IsFont).Order(StringComparer.Ordinal))
            fonts.Add(_files[name]);
        Rasterizer = new SvgRasterizer(new SvgOptions { Fonts = fonts.Build(), FontFamily = "Noto Sans" });
        Names =
        [
            .. _files
                .Keys.Where(name =>
                    name.StartsWith("tests/", StringComparison.Ordinal) && name.EndsWith(".svg", StringComparison.Ordinal)
                )
                .Select(name => name["tests/".Length..^".svg".Length])
                .Order(StringComparer.Ordinal),
        ];
    }

    internal static SvgCorpus Instance => Loaded.Value;

    /// <summary>The number of documents in each folder.</summary>
    internal static IReadOnlyDictionary<string, int> Folders { get; } = Read<Dictionary<string, int>>("folders");

    /// <summary>The documents held to a picture of our own, with the reason's name.</summary>
    internal static IReadOnlyDictionary<string, string> Approved { get; } = Read<Dictionary<string, string>>("approved");

    internal static IReadOnlyDictionary<string, string> Reasons { get; } = Read<Dictionary<string, string>>("reasons");

    /// <summary>A rasterizer with the corpus's fonts alone.</summary>
    internal SvgRasterizer Rasterizer { get; }

    internal IReadOnlyList<string> Names { get; }

    internal static string Path(string file) => VerificationAssets.Path($"conformance/svg/{file}");

    internal byte[] GetDocument(string name) => _files[$"tests/{name}.svg"];

    /// <summary>resvg's picture.</summary>
    internal PixelBuffer GetReference(string name) => Decode(_files[$"tests/{name}.png"]);

    internal PixelBuffer GetApproved(string name) => Decode(_files[$"approved/{name}.png"]);

    internal bool HasApproved(string name) => _files.ContainsKey($"approved/{name}.png");

    private static PixelBuffer Decode(byte[] png) =>
        CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(png), target: SvgPictures.Straight);

    private static bool IsFont(string name) =>
        name.StartsWith("fonts/", StringComparison.Ordinal) && name[^4..] is ".ttf" or ".otf";

    private static T Read<T>(string property)
    {
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllBytes(Path("cases.json")));
        return cases.RootElement.GetProperty(property).Deserialize<T>()!;
    }
}
