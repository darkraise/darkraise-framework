using System.Buffers.Binary;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Web.Fonts;

/// <summary>A font file of a page, which is untrusted input: read by our own reader within small limits, and by nothing else.</summary>
internal sealed class PageFontFile
{
    private const uint TrueTypeSignature = 0x00010000;
    private const uint AppleSignature = 0x74727565; // 'true'
    private const uint OpenTypeSignature = 0x4F54544F; // 'OTTO'
    private const uint WoffSignature = 0x774F4646; // 'wOFF'
    private const uint Woff2Signature = 0x774F4632; // 'wOF2'

    private static readonly ShapingLimits Shaping = new() { MaxOperationFactor = 256, MaxMetricWork = 2_000_000 };

    // The looks of a variable font, or sizes of a bold that is made, which are kept at once.
    private const int MaxKept = 64;
    private const int KeptPoints = 1 << 16;

    private readonly Dictionary<string, ShapingFont> _instances = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Variations, GlyphStyle Style), ShapedFont> _fonts = [];

    private PageFontFile(FontFace face, long bytes, ShapingFont plain)
    {
        Face = face;
        Bytes = bytes;
        Plain = plain;
        _instances[""] = plain;
    }

    internal FontFace Face { get; }

    /// <summary>What it holds in memory, about.</summary>
    internal long Bytes { get; }

    /// <summary>The font at the default of every axis, which tells the characters it has.</summary>
    internal ShapingFont Plain { get; }

    /// <summary>Reads a file, off the page's thread.</summary>
    internal static (PageFontFile? File, string? Reason) Read(ReadOnlyMemory<byte> bytes, int mostUnpacked, TimeSpan time)
    {
        if (bytes.Length < sizeof(uint) || !IsKnown(BinaryPrimitives.ReadUInt32BigEndian(bytes.Span)))
            return (null, "It is no TrueType, OpenType, WOFF or WOFF2 font.");
        using var late = new CancellationTokenSource(time);
        try
        {
            var limits = new FontLimits
            {
                MaxFileBytes = Math.Max(1, bytes.Length),
                MaxDecompressedBytes = Math.Max(1, mostUnpacked),
                MaxTables = 128,
                MaxFaces = 1,
                MaxPointsPerGlyph = 20_000,
                MaxGlyphWork = 200_000,
            };
            FontFile file = FontFile.Load(bytes, new FontLoadOptions { Limits = limits }, late.Token);
            FontFace face = file.Faces[0];
            if (!face.HasHorizontalMetrics)
                return (null, "The font does not say how wide its glyphs are.");
            return (new PageFontFile(face, file.Bytes, ShapingFont.Create(face.DefaultInstance, Shaping, late.Token)), null);
        }
        catch (OperationCanceledException)
        {
            return (null, "Reading it took too long.");
        }
        catch (OutOfMemoryException)
        {
            return (null, "The system has no more memory for it.");
        }
        // Whatever a font does to the reader: an exception that leaves background work ends the process.
        catch (Exception e)
        {
            return (null, e is FileFormatException ? e.Message : "The font is damaged.");
        }
    }

    /// <summary>The font at a place on its axes (<see cref="FontTraits.Setting"/>) and in a style.</summary>
    internal ShapedFont Get(string variations, GlyphStyle style)
    {
        if (_fonts.TryGetValue((variations, style), out ShapedFont? known))
            return known;
        if (_fonts.Count >= MaxKept)
        {
            _fonts.Clear();
            _instances.Clear();
            _instances[""] = Plain;
        }
        if (!_instances.TryGetValue(variations, out ShapingFont? shaping))
        {
            FontVariation[] settings =
            [
                .. FontTraits.Read(variations).Select(setting => new FontVariation(setting.Tag, (float)setting.Value)),
            ];
            FontInstance instance = Face.CreateInstance(settings);
            shaping = ReferenceEquals(instance, Plain.Instance) ? Plain : ShapingFont.Create(instance, Shaping);
            _instances[variations] = shaping;
        }
        return _fonts[(variations, style)] = new ShapedFont(shaping, style, KeptPoints);
    }

    /// <summary>The settings among some that the font has an axis for, the last one of each.</summary>
    internal string OnAxes(string settings)
    {
        if (Face.Axes.Count == 0 || settings.Length == 0)
            return "";
        var found = new SortedDictionary<string, float>(StringComparer.Ordinal);
        foreach ((string tag, double value) in FontTraits.Read(settings))
            if (Face.Axes.FirstOrDefault(axis => axis.Tag == tag) is { } axis)
                found[tag] = Math.Clamp((float)value, axis.Minimum, axis.Maximum);
        return string.Concat(found.Select(pair => FontTraits.Setting(pair.Key, pair.Value)));
    }

    internal bool HasAxis(string tag) => Face.Axes.Any(axis => axis.Tag == tag);

    private static bool IsKnown(uint signature) =>
        signature is TrueTypeSignature or AppleSignature or OpenTypeSignature or WoffSignature or Woff2Signature;
}
