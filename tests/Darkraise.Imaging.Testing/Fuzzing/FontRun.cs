using Darkraise.IO;
using Darkraise.Text.Fonts;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// What the three font targets share: one font is described and loaded under tight limits, every member of its faces is
/// read, its character maps are listed, and at most <see cref="MaxGlyphs"/> glyphs are outlined at the default and at one
/// other location, and the first of them are hinted for a small size. A run fails when a refusal has another type than the three the module documents, and when what the
/// module promises does not hold: a member of a loaded face throws, a refused glyph sends something, a box is not the one
/// of the points sent, a map lists codes out of order or against its own lookup, or a description differs from the font.
/// </summary>
internal static class FontRun
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger font returns before the parser.</summary>
    public const int MaxFileBytes = 1_048_576;

    public const int MaxDecompressedBytes = 16_777_216;

    public const int MaxGlyphWork = 100_000;

    /// <summary>The most glyphs outlined in a run, over all its faces.</summary>
    public const int MaxGlyphs = 256;

    // A glyph is outlined again for each metric the font does not state.
    private const int MaxMeasured = 32;

    // A glyph's program may take as long as its work limit allows.
    private const int MaxHinted = 16;
    private const double HintedSize = 13;

    private const int MaxFaces = 4;
    private const int MaxMaps = 256;
    private const int MaxListed = 64;

    internal static IReadOnlyList<string> Prefixes { get; } = ["Darkraise.Text.Fonts"];

    // A load asks for a copy of the file, for what it unpacks, and for what it keeps beside the bytes it is charged for;
    // FontTargetTests measures the peak inputs against these.
    internal static FuzzBudgets Budgets { get; } =
        new(
            MaxRequest: MaxDecompressedBytes,
            IdentifyBudget: 5L * MaxDecompressedBytes,
            BufferBudget: 96L * MaxDecompressedBytes,
            HeapCeiling: 128L * MaxDecompressedBytes
        );

    internal static FontLimits Limits =>
        new()
        {
            MaxFileBytes = MaxFileBytes,
            MaxDecompressedBytes = MaxDecompressedBytes,
            MaxGlyphWork = MaxGlyphWork,
        };

    internal static bool IsExpected(Exception error) =>
        error is MalformedFileException or UnsupportedFormatException or LimitExceededException;

    // Every file of the module, and not its folder, whose README would count as code.
    internal static IReadOnlyList<string> Sources(string target) =>
        [
            "src/Darkraise/Text/Fonts/Bitmaps",
            "src/Darkraise/Text/Fonts/Cff",
            "src/Darkraise/Text/Fonts/Color",
            "src/Darkraise/Text/Fonts/Sfnt",
            "src/Darkraise/Text/Fonts/TrueType",
            "src/Darkraise/Text/Fonts/Type1",
            "src/Darkraise/Text/Fonts/Variations",
            "src/Darkraise/Text/Fonts/Woff",
            "src/Darkraise/Text/Fonts/BoundingSink.cs",
            "src/Darkraise/Text/Fonts/CharacterMap.cs",
            "src/Darkraise/Text/Fonts/CharacterMapping.cs",
            "src/Darkraise/Text/Fonts/ExtentBox.cs",
            "src/Darkraise/Text/Fonts/FaceData.cs",
            "src/Darkraise/Text/Fonts/FontAxis.cs",
            "src/Darkraise/Text/Fonts/FontBounds.cs",
            "src/Darkraise/Text/Fonts/FontBytes.cs",
            "src/Darkraise/Text/Fonts/FontFace.cs",
            "src/Darkraise/Text/Fonts/FontFile.cs",
            "src/Darkraise/Text/Fonts/FontFormat.cs",
            "src/Darkraise/Text/Fonts/FontInfo.cs",
            "src/Darkraise/Text/Fonts/FontInstance.cs",
            "src/Darkraise/Text/Fonts/FontLimits.cs",
            "src/Darkraise/Text/Fonts/FontReadOptions.cs",
            "src/Darkraise/Text/Fonts/FontMatrix.cs",
            "src/Darkraise/Text/Fonts/FontMetrics.cs",
            "src/Darkraise/Text/Fonts/FontNamedInstance.cs",
            "src/Darkraise/Text/Fonts/FontNames.cs",
            "src/Darkraise/Text/Fonts/FontReader.cs",
            "src/Darkraise/Text/Fonts/FontStyle.cs",
            "src/Darkraise/Text/Fonts/FontVariation.cs",
            "src/Darkraise/Text/Fonts/FontWarning.cs",
            "src/Darkraise/Text/Fonts/GlyphList.cs",
            "src/Darkraise/Text/Fonts/GlyphWork.cs",
            "src/Darkraise/Text/Fonts/HintedFont.cs",
            "src/Darkraise/Text/Fonts/IGlyphOutlineSink.cs",
            "src/Darkraise/Text/Fonts/InstanceData.cs",
            "src/Darkraise/Text/Fonts/LoadContext.cs",
            "src/Darkraise/Text/Fonts/MetricWork.cs",
            "src/Darkraise/Text/Fonts/OutlineBuffer.cs",
            "src/Darkraise/Text/Fonts/PostScriptDescription.cs",
            "src/Darkraise/IO/AllocationHook.cs",
            "src/Darkraise/IO/ByteSource.cs",
            "src/Darkraise/IO/IByteSource.cs",
            "src/Darkraise/Imaging/FileFormatException.cs",
            "src/Darkraise/IO/LimitExceededException.cs",
            "src/Darkraise/Imaging/ImagingException.cs",
            $"tests/Darkraise.Imaging.Testing/Fuzzing/{target}",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
            "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
        ];

    internal static void Run(ReadOnlyMemory<byte> font, FontFormat? format, FuzzContext context)
    {
        CancellationToken token = context.CancellationToken;
        var options = new FontReadOptions { Format = format, Limits = Limits };
        IReadOnlyList<FontInfo>? described = null;
        FileFormatException? refusal = null;
        using (IByteSource source = ByteSource.FromMemory(font))
        {
            try
            {
                described = FontFile.ReadInfo(source, options, token);
            }
            catch (FileFormatException error)
            {
                refusal = error;
            }
        }

        var loaded = FontFile.Read(font, options, token);
        context.MarkIdentifyDone();
        CheckDescription(loaded, described, refusal);

        int visited = Math.Min(loaded.Faces.Count, MaxFaces);
        int glyphs = MaxGlyphs / visited;
        var listed = new HashSet<int>();
        foreach (FontFace face in loaded.Faces.Take(visited))
        {
            try
            {
                ReadMembers(face, glyphs);
                ReadMaps(face, listed, token);
            }
            catch (FileFormatException error)
            {
                throw new InvalidOperationException("A member of a loaded face refused the font.", error);
            }

            ReadGlyphs(face.DefaultInstance, glyphs, token);
            HintGlyphs(face.DefaultInstance, token);
            if (face.Axes.Count > 0)
            {
                FontInstance varied = face.CreateInstance(Settings(face));
                ReadGlyphs(varied, glyphs, token);
                HintGlyphs(varied, token);
            }
        }
    }

    // A description reads a part of what a load reads, so it may fail on a font that loads only for its own count of the
    // bytes read, which overlapping tables raise.
    private static void CheckDescription(FontFile font, IReadOnlyList<FontInfo>? described, FileFormatException? refusal)
    {
        if (described is null)
        {
            Promise(refusal is LimitExceededException, $"The font loads and its description fails: {refusal?.Message}");
            return;
        }

        Promise(described.Count == font.Faces.Count, "The description has another number of faces.");
        for (int i = 0; i < described.Count; i++)
        {
            (FontInfo info, FontFace face) = (described[i], font.Faces[i]);
            Promise(
                info.Format == face.Format
                    && info.Names.Family == face.Names.Family
                    && info.Names.FullName == face.Names.FullName
                    && info.Style == face.Style
                    && info.Axes.Count == face.Axes.Count,
                "The description differs from the face."
            );
        }
    }

    private static void ReadMembers(FontFace face, int glyphs)
    {
        Promise(face.UnitsPerEm > 0 && face.GlyphCount is >= 0 and <= ushort.MaxValue + 1, "The face has no size.");
        _ = face.Bounds;
        _ = face.FontMatrix;
        _ = face.Names.GetName(1);
        _ = face.Names.GetName(4, 0x0409);
        foreach (FontAxis axis in face.Axes.Take(MaxListed))
        {
            Promise(axis.Minimum <= axis.Default && axis.Default <= axis.Maximum, $"The axis {axis.Tag} is out of order.");
        }

        foreach (FontNamedInstance named in face.NamedInstances.Take(MaxListed))
        {
            _ = named.Variations.Count;
        }

        _ = face.TryGetTable("GSUB", out _);
        FontInstance instance = face.DefaultInstance;
        _ = instance.Metrics;
        foreach (ushort glyph in GlyphIds(face, glyphs))
        {
            string? name = face.GetGlyphName(glyph);
            Promise(name is null || glyph < face.GlyphCount, "A glyph past the last one has a name.");
            float width = instance.GetAdvanceWidth(glyph);
            Promise(float.IsFinite(width), "An advance is not a number.");
            Promise(
                glyph < face.GlyphCount || (width == 0 && instance.GetAdvanceHeight(glyph) is null),
                "A glyph past the last one has metrics."
            );
            _ = instance.GetAdvanceHeight(glyph);
            _ = instance.GetTopSideBearing(glyph);
        }
    }

    // 65,535 maps may share one subtable, whose listing takes 1,114,112 lookups, so a run lists one map of each format.
    private static void ReadMaps(FontFace face, HashSet<int> listed, CancellationToken token)
    {
        if (face.CharacterMap is { } best)
        {
            Promise(face.CharacterMaps.Contains(best), "The best map is none of the face's.");
            List(best);
        }

        foreach (CharacterMap map in face.CharacterMaps.Take(MaxMaps))
        {
            foreach (int code in (int[])[-1, 0, 'A', 0xF041, 0x4E00, 0x1F600, 0x10FFFF, int.MaxValue])
            {
                CheckGlyph(map.TryGetGlyph(code, out ushort glyph), glyph);
                CheckGlyph(map.TryGetGlyph(code, 0xFE00, out ushort variant), variant);
            }

            List(map);
        }

        void List(CharacterMap map)
        {
            if (!listed.Add(map.Format))
            {
                return;
            }

            int last = -1;
            foreach (CharacterMapping mapping in map.EnumerateMappings(token))
            {
                Promise(mapping.Code > last, "A map lists a code twice or out of order.");
                last = mapping.Code;
                CheckGlyph(true, mapping.GlyphId);
                Promise(
                    map.TryGetGlyph(mapping.Code, out ushort glyph) && glyph == mapping.GlyphId,
                    "A map lists another glyph than it finds."
                );
            }
        }

        void CheckGlyph(bool found, ushort glyph) =>
            Promise(found == (glyph != 0) && glyph < Math.Max(1, face.GlyphCount), "A map gives a glyph the face does not have.");
    }

    private static void ReadGlyphs(FontInstance instance, int glyphs, CancellationToken token)
    {
        int measured = 0;
        foreach (ushort glyph in GlyphIds(instance.Face, glyphs))
        {
            token.ThrowIfCancellationRequested();
            var sink = new Sink();
            try
            {
                FontBounds? box = instance.GetOutline(glyph, sink, token);
                sink.Check(box);
                Promise(box is null || glyph < instance.Face.GlyphCount, "A glyph past the last one has an outline.");
            }
            catch (FileFormatException error) when (IsExpected(error))
            {
                Promise(!sink.HasDrawn, "A refused glyph was drawn in part.");
            }

            if (measured++ >= MaxMeasured)
            {
                continue;
            }

            Measure(() => instance.GetLeftSideBearing(glyph));
            Measure(() => instance.GetVerticalOrigin(glyph));
            if (instance != instance.Face.DefaultInstance)
            {
                Measure(() => instance.GetAdvanceWidth(glyph));
                Measure(() => instance.GetAdvanceHeight(glyph));
                Measure(() => instance.GetTopSideBearing(glyph));
            }
        }
    }

    private static void HintGlyphs(FontInstance instance, CancellationToken token)
    {
        HintedFont? hinted = null;
        try
        {
            hinted = instance.Hint(HintedSize, token);
        }
        catch (FileFormatException error) when (IsExpected(error)) { }

        if (hinted is null)
        {
            return;
        }

        foreach (ushort glyph in GlyphIds(instance.Face, MaxHinted))
        {
            var sink = new Sink();
            try
            {
                sink.Check(hinted.GetOutline(glyph, sink, token));
            }
            catch (FileFormatException error) when (IsExpected(error))
            {
                Promise(!sink.HasDrawn, "A refused glyph was drawn in part.");
            }
        }
    }

    private static void Measure(Func<float?> read)
    {
        try
        {
            Promise(read() is not { } value || float.IsFinite(value), "A metric is not a number.");
        }
        catch (FileFormatException error) when (IsExpected(error)) { }
    }

    // The first glyphs, the last one and the one past it.
    private static IEnumerable<ushort> GlyphIds(FontFace face, int count)
    {
        int first = Math.Min(face.GlyphCount, count - 2);
        for (int glyph = 0; glyph < first; glyph++)
        {
            yield return (ushort)glyph;
        }

        for (int glyph = Math.Max(first, face.GlyphCount - 1); glyph <= Math.Min(face.GlyphCount, ushort.MaxValue); glyph++)
        {
            yield return (ushort)glyph;
        }
    }

    // Between the default and one end of each axis, by turns, so that a region applies in part.
    internal static FontVariation[] Settings(FontFace face) =>
        [
            .. face
                .Axes.Take(MaxListed)
                .Select(
                    (axis, i) =>
                        new FontVariation(
                            axis.Tag,
                            axis.Default + (0.75f * ((i % 2 == 0 ? axis.Maximum : axis.Minimum) - axis.Default))
                        )
                ),
        ];

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }

    // Holds an outline to the order the sink promises and to the box the outline came with.
    internal sealed class Sink : IGlyphOutlineSink
    {
        private (float XMin, float YMin, float XMax, float YMax)? _box;
        private bool _isOpen;

        public bool HasDrawn { get; private set; }

        public void MoveTo(float x, float y)
        {
            Promise(!_isOpen, "A contour starts inside another.");
            _isOpen = true;
            HasDrawn = true;
            Include(x, y);
        }

        public void LineTo(float x, float y)
        {
            RequireContour();
            Include(x, y);
        }

        public void QuadraticTo(float controlX, float controlY, float x, float y)
        {
            RequireContour();
            Include(controlX, controlY);
            Include(x, y);
        }

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y)
        {
            RequireContour();
            Include(control1X, control1Y);
            Include(control2X, control2Y);
            Include(x, y);
        }

        public void Close()
        {
            RequireContour();
            _isOpen = false;
        }

        public void Check(FontBounds? box)
        {
            Promise(!_isOpen, "The last contour is not closed.");
            Promise(
                box is { } sent ? _box == (sent.XMin, sent.YMin, sent.XMax, sent.YMax) : _box is null,
                "The box is not the one of the points sent."
            );
        }

        private void RequireContour() => Promise(_isOpen, "An outline draws outside a contour.");

        private void Include(float x, float y)
        {
            Promise(float.IsFinite(x) && float.IsFinite(y), "A point is not a number.");
            _box = _box is { } box
                ? (Math.Min(box.XMin, x), Math.Min(box.YMin, y), Math.Max(box.XMax, x), Math.Max(box.YMax, y))
                : (x, y, x, y);
        }
    }
}
