// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/parser/text.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Syntax;
using Darkraise.Graphics.Svg.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Unicode;

namespace Darkraise.Graphics.Svg.Scene;

internal sealed partial class SvgConverter
{
    private const int RegularWeight = 400;

    private readonly Dictionary<(SvgFont Font, ushort Glyph), SvgGroup?> _glyphs = [];
    private readonly Dictionary<(SvgFont Font, int Start), SvgTree> _glyphTrees = [];
    private readonly Shared<SvgPathLine> _lines = new();
    private readonly Dictionary<string, string> _families = [];

    private void AddText(SvgNode node, State state, SvgGroup parent)
    {
        SvgCharacter[] characters = _options.IsGlyph ? [] : GetCharacters(node, state);
        if (characters.Length == 0)
            return;
        bool isVertical = node.FindValue("writing-mode") is "tb" or "tb-rl" or "vertical-rl" or "vertical-lr";
        var chunks = new ChunkBuilder(characters);
        AddSpans(node, state, parent, chunks);
        var layout = new SvgTextLayout(
            _fonts,
            _work,
            GetGlyph,
            characters,
            isVertical,
            node.FindValue("text-rendering") == "optimizeSpeed",
            parent.RootTransform
        );
        if (layout.Make(chunks.Chunks) is { } group)
            parent.Children.Add(group);
    }

    // Those of elements that are not displayed do not count (SVG 2, section 11.1).
    private int CountCharacters(SvgNode node)
    {
        if (!node.IsText)
        {
            _work.Charge(node.Children.Count);
            return node.Children.Where(child => child.IsText || IsShown(child)).Sum(CountCharacters);
        }

        _work.Charge(node.Text.Length);
        int count = 0;
        foreach (char c in node.Text)
            count += char.IsLowSurrogate(c) ? 0 : 1;
        return count;
    }

    // The places and turns that the text and the elements in it give to single characters.
    private SvgCharacter[] GetCharacters(SvgNode text, State state)
    {
        var characters = new SvgCharacter[CountCharacters(text)];
        _work.AddText(characters.Length);
        double turn = 0;
        Visit(text, 0);
        return characters;

        int Visit(SvgNode node, int first)
        {
            if (node.IsText)
                return first + CountCharacters(node);
            int count = CountCharacters(node);
            if (node.Name is "text" or "tspan")
            {
                Set(node, "x", first, count, (ref SvgCharacter character, double value) => character.X = value);
                Set(node, "y", first, count, (ref SvgCharacter character, double value) => character.Y = value);
                Set(node, "dx", first, count, (ref SvgCharacter character, double value) => character.MoveX = value);
                Set(node, "dy", first, count, (ref SvgCharacter character, double value) => character.MoveY = value);
            }

            if (GetNumbers(node, "rotate") is { } turns)
            {
                _work.Charge(count);
                for (int i = 0; i < count; i++)
                {
                    // The last turn holds for the rest.
                    turn = i < turns.Count ? turns[i] : turn;
                    characters[first + i].Turn = turn;
                }
            }

            foreach (SvgNode child in node.Children)
            {
                if (child.IsText || IsShown(child))
                    first = Visit(child, first);
            }

            return first;
        }

        void Set(SvgNode node, string attribute, int first, int count, Setter set)
        {
            if (node.Get(attribute) is not { } text)
                return;
            _work.ChargeReading(text);
            if (node.GetLengths(attribute) is not { } lengths)
                return;
            for (int i = 0; i < Math.Min(lengths.Count, count); i++)
                set(ref characters[first + i], ToUser(lengths[i], node, attribute, state));
        }
    }

    private delegate void Setter(ref SvgCharacter character, double value);

    private void AddSpans(SvgNode outer, State state, SvgGroup parent, ChunkBuilder chunks)
    {
        foreach (SvgNode node in outer.Children)
        {
            if (node.IsText)
            {
                if (GetSpan(outer, state, parent) is { } span)
                    chunks.Add(node.Text, span, GetAnchor(outer));
                else
                    chunks.Skip(CountCharacters(node));
                continue;
            }

            if (!IsShown(node))
                continue;

            if (node.Name != "textPath")
            {
                AddSpans(node, state, parent, chunks);
                continue;
            }

            if (outer.Name != "text" || GetPathLine(node, state) is not { } line)
            {
                chunks.Skip(CountCharacters(node));
                continue;
            }

            chunks.Start(line.Line, line.Offset);
            AddSpans(node, state, parent, chunks);
            chunks.Start(null, 0);
        }
    }

    private (SvgPathLine Line, double Offset)? GetPathLine(SvgNode node, State state)
    {
        if (_tree.Linked(node) is not { } shape)
            return null;
        if (!_lines.TryGet(shape, state, out SvgPathLine? line))
        {
            _work.Charge(shape.Length);
            State own = state.ForShared();
            if (GetPath(shape, own) is not { } path)
                return null;
            path = path.Transform(GetTransform(shape, "transform", own));
            _work.Charge(path.Points.Length * 128L);
            _work.AddNumbers(path.Verbs.Length * (long)SvgPathLine.CurveSize);
            line = new SvgPathLine(path);
            _lines.Add(shape, own, line);
        }

        SvgLength offset = node.GetLength("startOffset") ?? default;
        return (
            line,
            offset.Unit == SvgUnit.Percent ? line.Length * offset.Number / 100 : ToUser(offset, node, "startOffset", state)
        );
    }

    private static SvgTextAnchor GetAnchor(SvgNode node) =>
        node.FindValue("text-anchor") switch
        {
            "middle" => SvgTextAnchor.Middle,
            "end" => SvgTextAnchor.End,
            _ => SvgTextAnchor.Start,
        };

    // How the text right inside an element looks, or null when it does not show.
    private SvgTextSpan? GetSpan(SvgNode node, State state, SvgGroup parent)
    {
        _work.Charge(node.InheritedLength);
        double size = GetFontSize(node);
        if (!(size > 0 && double.IsFinite(size)))
            return null;
        (SvgFill? fill, SvgStroke? stroke) = Settle(GetFill(node, true, state), GetStroke(node, true, state), parent);
        double letterSpacing = FindLength(node, "letter-spacing", state, 0);
        string? baseline = node.Get("alignment-baseline");
        if (baseline is null or "auto" or "baseline")
        {
            baseline = node.FindValue("dominant-baseline");
            if (baseline == "no-change")
                baseline = node.Parent?.FindValue("dominant-baseline");
        }

        double? length = node.GetLength("textLength") is { } given ? ToUser(given, node, "textLength", state) : null;
        return new SvgTextSpan
        {
            Fill = fill,
            Stroke = stroke,
            IsStrokeFirst = SvgPaintOrder.Parse(node.FindValue("paint-order")).IsStrokeFirst,
            IsVisible = (node.FindValue("visibility") ?? "visible") is not ("hidden" or "collapse"),
            Font = new SvgTextFont(
                GetFamilies(node),
                new FontRequest(GetWeight(node), GetWidth(node), node.FindValue("font-style") is "italic" or "oblique"),
                node.Ancestors.Select(outer => outer.Get("lang")).FirstOrDefault(IsLanguage),
                node.FindValue("font-variant") == "small-caps",
                node.FindValue("font-kerning") != "none" && FindLength(node, "kerning", state, -1) != 0,
                letterSpacing == 0
            ),
            Size = size,
            LetterSpacing = letterSpacing,
            WordSpacing = FindLength(node, "word-spacing", state, 0),
            Length = length >= 0 ? length : null,
            StretchesGlyphs = node.FindValue("lengthAdjust") == "spacingAndGlyphs",
            Baseline = baseline,
            Shifts = GetShifts(node, state),
            Underline = GetDecoration("underline"),
            Overline = GetDecoration("overline"),
            LineThrough = GetDecoration("line-through"),
        };

        // A line has the colours of the element that asks for it.
        SvgDecoration? GetDecoration(string line)
        {
            bool isAsked = false;
            SvgNode? owner = null;
            foreach (SvgNode outer in node.Ancestors)
            {
                bool asks = outer.Get("text-decoration")?.Split(' ').Contains(line) == true;
                isAsked |= asks;
                if (asks || outer.Name == "text")
                    owner ??= outer;
            }

            if (!isAsked || owner is null)
                return null;
            (SvgFill? lineFill, SvgStroke? lineStroke) = Settle(
                GetFill(owner, true, state),
                GetStroke(owner, true, state),
                parent
            );
            return new SvgDecoration(lineFill, lineStroke);
        }

        static bool IsLanguage(string? tag) => tag is { Length: > 0 and <= 64 };
    }

    private List<(double, string?)> GetShifts(SvgNode node, State state)
    {
        var shifts = new List<(double, string?)>();
        foreach (SvgNode outer in node.Ancestors.TakeWhile(outer => outer.Name != "text"))
        {
            if (outer.Get("baseline-shift") is not { } text)
                continue;
            _work.AddNumbers(2);
            if (SvgLength.Parse(text) is not { } length)
                shifts.Add((0, text));
            else if (length.Unit == SvgUnit.Percent)
                shifts.Add((GetFontSize(outer) * length.Number / 100, null));
            else
                shifts.Add((ToUser(length, outer, "baseline-shift", state), null));
        }

        return shifts;
    }

    private string GetFamilies(SvgNode node)
    {
        string value = node.FindValue("font-family") ?? "";
        if (_families.TryGetValue(value, out string? known))
            return known;
        _work.ChargeReading(value);
        var families = new List<string>();
        foreach (string part in value.Split(','))
        {
            string family = part.Trim();
            bool isQuoted = family.Length > 2 && family[0] is '\'' or '"' && family[^1] == family[0];
            family = isQuoted
                ? family[1..^1]
                : string.Join(' ', family.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (family.Length > 0)
                families.Add(family);
        }

        return _families[value] = families.Count == 0 ? _options.FontFamily : string.Join('\n', families);
    }

    private static int GetWidth(SvgNode node) =>
        node.FindValue("font-stretch") switch
        {
            "ultra-condensed" => 1,
            "extra-condensed" => 2,
            "condensed" or "narrower" => 3,
            "semi-condensed" => 4,
            "semi-expanded" => 6,
            "expanded" or "wider" => 7,
            "extra-expanded" => 8,
            "ultra-expanded" => 9,
            _ => 5,
        };

    private static int GetWeight(SvgNode node)
    {
        int weight = RegularWeight;
        foreach (SvgNode outer in node.Ancestors.Reverse())
        {
            weight = outer.Get("font-weight") switch
            {
                "normal" => RegularWeight,
                "bold" => 700,
                "bolder" => Math.Min(weight + (weight == RegularWeight ? 300 : 100), 900),
                "lighter" => Math.Max(weight - (weight == RegularWeight ? 200 : 100), 100),
                { } text when SvgNode.ParseNumber(text) is >= 1 and <= 1000 and { } number => (int)number,
                _ => weight,
            };
        }

        return weight;
    }

    // A glyph that a font holds as a document, in the font's units; null for one it does not.
    private SvgGroup? GetGlyph(SvgFont font, ushort glyph)
    {
        if (font.Pictures?.Find(glyph) is not { } document)
            return null;
        if (_glyphs.TryGetValue((font, glyph), out SvgGroup? known))
            return known;
        SvgGroup? scene = null;
        try
        {
            if (!_glyphTrees.TryGetValue((font, document.Start), out SvgTree? tree))
            {
                tree = SvgTreeBuilder.Build(Unpack(document.Data), _work);
                _glyphTrees.Add((font, document.Start), tree);
            }

            if (tree.TryFind($"glyph{glyph}", out SvgNode? node) || (node = document.IsForOne ? tree.Root : null) is not null)
            {
                scene = new SvgGroup();
                SvgOptions options = _options with { IsPicture = true, IsGlyph = true };
                var converter = new SvgConverter(tree, options, _fontStore, _work);
                converter.AddElement(node, new State(new RectD(0, 0, font.UnitsPerEm, font.UnitsPerEm)), scene);
                scene.Measure();
                ResolvePaints(scene, Matrix3x2D.Identity, null, null);
            }
        }
        // The glyph is shown by its outline.
        catch (FileFormatException) when (!_work.IsSpent) { }

        _glyphs.Add((font, glyph), scene);
        return scene;
    }

    /// <summary>Parts a text where a character has a place of its own.</summary>
    private sealed class ChunkBuilder(SvgCharacter[] characters)
    {
        private int _character;
        private bool _isNew = true;
        private SvgPathLine? _line;
        private double _offset;

        internal List<SvgTextChunk> Chunks { get; } = [];

        internal void Skip(int count) => _character += count;

        internal void Start(SvgPathLine? line, double offset) => (_isNew, _line, _offset) = (true, line, offset);

        internal void Add(string text, SvgTextSpan look, SvgTextAnchor anchor)
        {
            SvgTextSpan? span = null;
            for (int i = 0; i < text.Length; )
            {
                Utf16.Read(text, i, out int width);
                if (_isNew || characters[_character].X is not null || characters[_character].Y is not null)
                {
                    Chunks.Add(
                        new SvgTextChunk
                        {
                            FirstCharacter = _character,
                            Anchor = anchor,
                            Line = _line,
                            LineOffset = _offset,
                        }
                    );
                    span = null;
                    _isNew = false;
                }

                SvgTextChunk chunk = Chunks[^1];
                if (span is null)
                {
                    span = look with { Start = chunk.Text.Length };
                    chunk.Spans.Add(span);
                }

                chunk.Text.Append(text, i, width);
                for (int unit = 0; unit < width; unit++)
                    chunk.Numbers.Add(_character);
                span.End = chunk.Text.Length;
                i += width;
                _character++;
            }
        }
    }
}
