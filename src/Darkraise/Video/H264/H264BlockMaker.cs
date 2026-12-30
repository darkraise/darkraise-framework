using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Makes the macroblocks of a slice from others, and knows what they follow from: what a decoder and an encoder share.</summary>
internal abstract partial class H264BlockMaker
{
    private protected const int NotThere = -1;

    private protected H264Slice _slice = null!;
    private protected H264Picture _picture = null!;
    private H264Motion _motion = null!;
    private protected int _number;
    private protected bool _isArithmetic;
    private protected bool _isAdaptive;

    // The macroblock: where what is kept of it stands, and its column and row there.
    private protected int _block;
    private int _column;
    private int _row;
    private protected bool _isField;
    private protected H264BlockKind _kind;
    private protected int _quantizer;

    /// <summary>Begins with a slice, by its number in the picture.</summary>
    private protected void Begin(H264Slice slice, H264Picture picture, int number, H264Reference?[][] references)
    {
        (_slice, _picture, _motion, _number) = (slice, picture, picture.Frame.Motion, number);
        _isArithmetic = slice.Set.IsArithmetic;
        _isAdaptive = slice.IsAdaptive;
        _quantizer = slice.Quantizer;
        Prepare(references);
        PrepareSamples();
    }

    // Goes to a macroblock, by its number in the picture.
    private protected void Enter(int address)
    {
        if (address >= _picture.Wanted)
            throw new MalformedFileException("A slice of H.264 goes on behind its picture.");
        int columns = _picture.Columns;
        if (_isAdaptive)
        {
            int pair = address >> 1;
            (_column, _row) = (pair % columns, pair / columns * 2 + (address & 1));
        }
        else if (_slice.IsField)
            (_column, _row) = (address % columns, address / columns * 2 + (_slice.IsBottom ? 1 : 0));
        else
            (_column, _row) = (address % columns, address / columns);
        _isField = _slice.IsField;
        _block = _row * columns + _column;
    }

    // Writes down what later ones ask first.
    private protected void Keep(H264BlockKind kind)
    {
        _kind = kind | (_isField ? H264BlockKind.Field : 0);
        _motion.Kinds[_block] = _kind;
        _picture.SliceOf[_block] = _number;
    }

    private protected void ClearCoefficients()
    {
        _picture.Patterns[_block] = 0;
        _picture.Coded[_block] = 0;
        _picture.Filled[_block] = 0;
        _picture.Counts.AsSpan(_block * H264Picture.BlocksOfAll, H264Picture.BlocksOfAll).Clear();
    }

    // The mode that a block most likely has, by those to its left and above it.
    private protected int ExpectedMode(ReadOnlySpan<byte> modes, int place)
    {
        int x = place & 3,
            y = place >> 2,
            left = x > 0 ? modes[place - 1] : ModeOf(_leftBlocks[y]),
            above = y > 0 ? modes[place - 4] : ModeOf(_above < 0 ? NotThere : _above * 16 + 12 + x);
        // Where one is not there, the mean is expected.
        return left < 0 || above < 0 ? DcMode : Math.Min(left, above);
    }

    private int ModeOf(int block)
    {
        if (block < 0)
            return NotThere;
        H264BlockKind kind = _motion.Kinds[block >> 4];
        if ((kind & H264BlockKind.Intra) == 0)
            return _slice.Set.KeepsIntraApart ? NotThere : DcMode;
        return (kind & (H264BlockKind.Intra4 | H264BlockKind.Intra8)) != 0 ? _picture.Modes[block] : DcMode;
    }
}
