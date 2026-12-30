// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/truetype/ttobjs.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// What a face brings to hint its glyphs by, at one location of its axes: its programs, the distances they share and the
// room they ask for.
internal sealed class HintPrograms
{
    private const int ProfileBytes = 32;

    // More than an instruction's operand of two bytes can name.
    private const int MaxControlValues = 65_536;
    private const int SmoothsBothWaysFlag = 0x0008;

    // From this size on glyphs are smoothed both ways when the font does not say.
    private const int LastRoughSize = 20;

    private readonly (int LastSize, int Flags)[] _smoothing;
    private readonly bool _hasInstructions;

    private HintPrograms((int LastSize, int Flags)[] smoothing, bool hasInstructions)
    {
        _smoothing = smoothing;
        _hasInstructions = hasInstructions;
    }

    public required byte[] Font { get; init; }

    public required byte[] ControlValueProgram { get; init; }

    // In font units.
    public required int[] ControlValues { get; init; }

    public required int GlyphCount { get; init; }

    public int MaxTwilightPoints { get; private init; }

    public int MaxStorage { get; private init; }

    public int MaxFunctions { get; private init; }

    public int MaxInstructionDefinitions { get; private init; }

    public int MaxStack { get; private init; }

    // Whether the glyphs fall apart unhinted.
    public required bool NeedsHinting { get; init; }

    public required bool IsVariable { get; init; }

    // The normalized coordinates, with 14 fraction bits.
    public required short[] Location { get; init; }

    public static HintPrograms Read(SfntFace face, ReadOnlyMemory<float> location, GlyphWork work)
    {
        ReadOnlyMemory<byte> font = Table(face, SfntTag.FontProgram);
        ReadOnlyMemory<byte> prepare = Table(face, SfntTag.ControlValueProgram);
        ReadOnlyMemory<byte> values = Table(face, SfntTag.ControlValues);
        ReadOnlyMemory<byte> profile = Table(face, SfntTag.Maxp);
        work.Charge((font.Length + prepare.Length + values.Length) / 64);
        var reader = new FontReader(profile.Length >= ProfileBytes ? profile.Span : new byte[ProfileBytes], "maxp table");
        reader.Skip(16);
        int twilight = reader.ReadUInt16();
        int storage = reader.ReadUInt16();
        int functions = reader.ReadUInt16();
        int instructions = reader.ReadUInt16();
        int stack = reader.ReadUInt16();
        bool hasInstructions = reader.ReadUInt16() != 0;
        ReadOnlySpan<float> at = face.Location.Span.IsEmpty || location.IsEmpty ? face.Location.Span : location.Span;
        short[] coordinates = new short[at.Length];
        for (int i = 0; i < at.Length; i++)
        {
            coordinates[i] = (short)MathF.Round(at[i] * 16_384);
        }

        return new HintPrograms(ReadSmoothing(Table(face, SfntTag.Gasp).Span), hasInstructions)
        {
            Font = Copy(font),
            ControlValueProgram = Copy(prepare),
            ControlValues = ReadValues(values.Span, Table(face, SfntTag.Cvar).Span, location.Span, work),
            GlyphCount = face.GlyphCount,
            MaxTwilightPoints = twilight,
            MaxStorage = storage,
            MaxFunctions = functions,
            MaxInstructionDefinitions = instructions,
            MaxStack = stack,
            NeedsHinting = HintReliantFonts.Contains(face.Names, values.Span, font.Span, prepare.Span),
            IsVariable = face.Axes.Count > 0,
            Location = coordinates,
        };
    }

    // Whether glyphs of this size are smoothed up and down too, not across alone.
    public bool SmoothsBothWays(int pixelsPerEm)
    {
        foreach ((int lastSize, int flags) in _smoothing)
        {
            if (pixelsPerEm <= lastSize)
            {
                return (flags & SmoothsBothWaysFlag) != 0;
            }
        }

        return !_hasInstructions || pixelsPerEm > LastRoughSize;
    }

    private static ReadOnlyMemory<byte> Table(SfntFace face, uint tag) =>
        face.TryGetTable(tag, out ReadOnlyMemory<byte> data) ? data : default;

    private static byte[] Copy(ReadOnlyMemory<byte> data)
    {
        byte[] copy = AllocationHook.Allocate<byte>(data.Length);
        data.CopyTo(copy);
        return copy;
    }

    // The gasp table's ranges; its version 0 knows nothing of this kind of smoothing.
    private static (int LastSize, int Flags)[] ReadSmoothing(ReadOnlySpan<byte> data)
    {
        var reader = new FontReader(data, "gasp table");
        if (data.Length < 4 || reader.ReadUInt16() == 0)
        {
            return [];
        }

        var ranges = new (int LastSize, int Flags)[Math.Min(reader.ReadUInt16(), reader.Remaining / 4)];
        for (int i = 0; i < ranges.Length; i++)
        {
            ranges[i] = (reader.ReadUInt16(), reader.ReadUInt16());
        }

        return ranges;
    }

    private static int[] ReadValues(
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> variations,
        ReadOnlySpan<float> location,
        GlyphWork work
    )
    {
        int[] values = AllocationHook.Allocate<int>(Math.Min(data.Length / 2, MaxControlValues));
        var reader = new FontReader(data, "control values");
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = reader.ReadInt16();
        }

        if (variations.IsEmpty || location.IsEmpty || values.Length == 0)
        {
            return values;
        }

        double[] moves = AllocationHook.Allocate<double>(values.Length);
        try
        {
            AddMoves(variations, location, moves, work);
        }
        catch (MalformedFileException)
        {
            // Without its variations a font is hinted by the distances of its default.
            return values;
        }

        for (int i = 0; i < values.Length; i++)
        {
            values[i] = ((values[i] * 64) + (int)Math.Floor((moves[i] * 64) + 0.5)) / 64;
        }

        return values;
    }

    private static void AddMoves(ReadOnlySpan<byte> data, ReadOnlySpan<float> location, double[] moves, GlyphWork work)
    {
        const int VersionBytes = 4;
        float[] deltas = [];
        var tuples = new TupleVariationReader(data, default, location, work, VersionBytes);
        while (tuples.MoveNext())
        {
            int count = tuples.HoldsAllPoints ? moves.Length : tuples.Points.Length;
            GlyphWork.Reserve(ref deltas, 0, count);
            tuples.ReadDeltas(deltas.AsSpan(0, count));
            for (int i = 0; i < count; i++)
            {
                int value = tuples.HoldsAllPoints ? i : tuples.Points[i];
                if (value < moves.Length)
                {
                    moves[value] += (double)deltas[i] * tuples.Scale;
                }
            }
        }
    }
}
