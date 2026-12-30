using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Type1;

// A Type1 font: its dictionary, and the glyph programs and subroutines of its encrypted part, decrypted. Programs are
// run when asked for.
internal sealed class Type1Font
{
    private const int MaxGlyphs = 65_535;
    private const int EntriesPerTokenCheck = 1_024;
    private const string Structure = "Type1 font";

    // At least what an entry costs to keep beside its own bytes.
    private const int SubroutineBytes = 48;
    private const int GlyphBytes = 128;

    private const string MissingGlyph = ".notdef";

    // 0 0 hsbw endchar: nothing to draw and no advance.
    private static readonly byte[] EmptyProgram = [139, 139, 13, 14];

    private readonly Dictionary<int, ReadOnlyMemory<byte>> _subroutines = [];
    private readonly Dictionary<string, int> _glyphOfName = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];
    private readonly List<ReadOnlyMemory<byte>> _programs = [];
    private readonly FontLimits _limits;

    private Type1Font(Type1Dictionary dictionary, FontLimits limits)
    {
        Dictionary = dictionary;
        _limits = limits;
    }

    public Type1Dictionary Dictionary { get; }

    // The bytes of no meaning before each program, or -1 for programs that are not encrypted.
    public int ProgramPadding { get; private set; } = 4;

    // The programs of the Subrs array by their numbers, some of which a subset font may leave out.
    public IReadOnlyDictionary<int, ReadOnlyMemory<byte>> Subroutines => _subroutines;

    // The glyphs in the order of the font's CharStrings, but for .notdef, which trades places with the first one.
    public IReadOnlyList<string> GlyphNames => _names;

    public IReadOnlyList<ReadOnlyMemory<byte>> Programs => _programs;

    public int GlyphCount => _programs.Count;

    public static Type1Font Parse(ReadOnlyMemory<byte> file, LoadContext context)
    {
        ReadOnlyMemory<byte> data = Type1Data.Join(file, context);
        var dictionary = Type1Dictionary.Parse(data.Span, context);
        var font = new Type1Font(dictionary, context.Limits);
        font.ReadPrivate(Type1Data.DecryptPrivate(data.Span[dictionary.EncryptedStart..], context), context);
        font.PlaceMissingGlyph();
        return font;
    }

    // The glyph of a code of the Standard Encoding, which an accented letter names its parts by.
    public int FindStandardGlyph(double code) =>
        code is >= 0 and <= 255 && Type1Encoding.Standard[(int)code] is { } name && _glyphOfName.TryGetValue(name, out int glyph)
            ? glyph
            : throw new MalformedFileException($"It is built from the character {code}, which the font does not hold.");

    // The advance and the side bearing each program states. A glyph whose program is damaged has neither.
    public GlyphMetrics[] ReadMetrics(LoadContext context)
    {
        context.Charge(2L * sizeof(float) * GlyphCount, Structure);
        GlyphMetrics[] metrics = AllocationHook.Allocate<GlyphMetrics>(GlyphCount);
        for (int glyph = 0; glyph < metrics.Length; glyph++)
        {
            CheckToken(glyph, context);
            var work = new GlyphWork(context.Limits, context.CancellationToken);
            try
            {
                metrics[glyph] = Type1Program.ReadMetrics(this, glyph, work);
            }
            catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException) { }

            // A small font can hold many glyphs that each call subroutines up to the limit of one glyph.
            context.Charge(work.Done, Structure);
        }

        return metrics;
    }

    public FontBounds? Send(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken, MetricWork? metric = null)
    {
        var work = new GlyphWork(_limits, cancellationToken, metric);
        var outline = new OutlineBuffer(work, null);
        try
        {
            Type1Program.Draw(this, glyphId, work, outline);
        }
        catch (MalformedFileException e)
        {
            throw GlyphWork.Damaged(glyphId, e);
        }

        var bounded = new BoundingSink(sink);
        outline.Send(bounded);
        return bounded.Bounds;
    }

    private static void CheckToken(int entry, LoadContext context)
    {
        if (entry % EntriesPerTokenCheck == 0)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
        }
    }

    // Reads up to the end of the glyph programs, which nearly always stand after the Private dictionary. Some fonts hold
    // two sets of outlines for devices of different resolutions; the first set is read.
    private void ReadPrivate(Memory<byte> text, LoadContext context)
    {
        var subroutines = new Dictionary<int, Range>();
        var glyphs = new List<Range>();
        bool isPrivate = false;
        bool isDone = false;
        var scanner = new PostScriptScanner(text.Span, context);
        while (!isDone && scanner.Next() && !scanner.IsWord("closefile"u8))
        {
            if (scanner.Kind != PostScriptToken.Name)
            {
                scanner.SkipNested();
            }
            else if (scanner.Text.SequenceEqual("Private"u8))
            {
                isPrivate = true;
            }
            else if (scanner.Text.SequenceEqual("lenIV"u8))
            {
                scanner.Next();
                ProgramPadding = ReadPadding(scanner);
            }
            else if (scanner.Text.SequenceEqual("Subrs"u8))
            {
                ReadSubroutines(ref scanner, subroutines, context);
            }
            else if (scanner.Text.SequenceEqual("CharStrings"u8))
            {
                ReadGlyphs(ref scanner, glyphs, context);
                isDone = isPrivate && glyphs.Count > 0;
            }
        }

        if (glyphs.Count == 0)
        {
            throw new MalformedFileException("The encrypted part of the Type1 font holds no glyphs.");
        }

        int count = 0;
        foreach ((int number, Range place) in subroutines)
        {
            CheckToken(count++, context);
            _subroutines.Add(number, Type1Data.DecryptProgram(text[place], ProgramPadding));
        }

        foreach (Range place in glyphs)
        {
            CheckToken(count++, context);
            _programs.Add(Type1Data.DecryptProgram(text[place], ProgramPadding));
        }
    }

    private static int ReadPadding(in PostScriptScanner scanner) =>
        scanner.TryGetNumber(out double value) && value is >= -1 and <= byte.MaxValue && double.IsInteger(value)
            ? (int)value
            : throw new MalformedFileException("The Type1 font's lenIV is not a valid number.");

    // An array of `dup number length RD bytes NP`, where RD and NP stand for whatever operators the font defined.
    private static void ReadSubroutines(ref PostScriptScanner scanner, Dictionary<int, Range> subroutines, LoadContext context)
    {
        scanner.Next();
        if (!scanner.TryGetNumber(out double count))
        {
            // An array written out holds no programs.
            scanner.SkipNested();
            return;
        }

        // The operator `array`.
        scanner.Next();
        bool isFirstSet = subroutines.Count == 0;
        while (true)
        {
            PostScriptScanner entry = scanner;
            if (!entry.Next() || !entry.IsWord("dup"u8))
            {
                return;
            }

            int number = entry.ReadCount("list of subroutines");
            Range place = ReadBinary(ref entry);
            scanner = entry;
            if (number >= count)
            {
                throw new MalformedFileException($"The Type1 font has {count} subroutines and defines number {number}.");
            }

            if (isFirstSet)
            {
                context.Charge(SubroutineBytes, Structure);
                subroutines[number] = place;
            }
        }
    }

    // A dictionary of `/name length RD bytes ND`.
    private void ReadGlyphs(ref PostScriptScanner scanner, List<Range> glyphs, LoadContext context)
    {
        while (scanner.Next())
        {
            // Some fonts define the dictionary first and fill it later.
            if (scanner.IsWord("end"u8) || (scanner.IsWord("def"u8) && glyphs.Count > 0))
            {
                return;
            }

            if (scanner.Kind != PostScriptToken.Name)
            {
                scanner.SkipNested();
                continue;
            }

            string name =
                scanner.Decode()
                ?? throw new MalformedFileException($"The Type1 font names a glyph with {scanner.Text.Length} characters.");
            Range place = ReadBinary(ref scanner);
            if (_glyphOfName.TryGetValue(name, out int known))
            {
                glyphs[known] = place;
                continue;
            }

            if (glyphs.Count == MaxGlyphs)
            {
                throw new MalformedFileException($"The Type1 font has more than {MaxGlyphs} glyphs.");
            }

            context.Charge(GlyphBytes + (2L * name.Length), Structure);
            _glyphOfName.Add(name, glyphs.Count);
            _names.Add(name);
            glyphs.Add(place);
        }

        throw new MalformedFileException("The Type1 font ends inside its glyphs.");
    }

    // The length and the bytes of one program, and the one or two operators that store it.
    private static Range ReadBinary(ref PostScriptScanner scanner)
    {
        int length = scanner.ReadCount("length of a program");
        scanner.Next();
        Range place = scanner.TakeBinary(length);
        PostScriptScanner start = scanner;
        if (scanner.Next() && (scanner.IsWord("noaccess"u8) || scanner.IsWord("readonly"u8)))
        {
            scanner.Next();
        }
        else if (scanner.Kind != PostScriptToken.Word)
        {
            scanner = start;
        }

        return place;
    }

    // Glyph 0 is the one for characters the font does not hold. A font without one gets an empty one.
    private void PlaceMissingGlyph()
    {
        if (!_glyphOfName.TryGetValue(MissingGlyph, out int place))
        {
            place = _names.Count;
            _names.Add(MissingGlyph);
            _programs.Add(EmptyProgram);
        }

        (_names[0], _names[place]) = (_names[place], _names[0]);
        (_programs[0], _programs[place]) = (_programs[place], _programs[0]);
        _glyphOfName[_names[place]] = place;
        _glyphOfName[MissingGlyph] = 0;
    }
}
