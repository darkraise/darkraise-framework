using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Decodes the macroblocks of a slice (ITU-T H.264, 7.3.4 and 7.3.5), up to the smoothing of the edges.</summary>
internal sealed partial class H264SliceDecoder
{
    private const int NotThere = -1;

    // Kinds of macroblocks as their codes count them.
    private const int IntraKinds = 26;
    private const int PlainKind = 25;

    private readonly H264Bits _bits;
    private readonly H264Arithmetic _arithmetic;

    private H264Slice _slice = null!;
    private H264Picture _picture = null!;
    private H264Motion _motion = null!;
    private int _number;
    private bool _isArithmetic;
    private bool _isAdaptive;
    private byte[]? _groups;

    // The macroblock: where what is kept of it stands, and its column and row there.
    private int _block;
    private int _column;
    private int _row;
    private bool _isField;
    private H264BlockKind _kind;
    private int _quantizer;
    private int _lastDelta;

    internal H264SliceDecoder(H264Bits bits) => (_bits, _arithmetic) = (bits, new H264Arithmetic(bits));

    /// <summary>Decodes a slice whose macroblocks come next.</summary>
    internal void Decode(H264Slice slice, H264Picture picture, H264Reference?[][] references, byte[]? groups)
    {
        (_slice, _picture, _motion, _groups) = (slice, picture, picture.Frame.Motion, groups);
        _number = picture.Slices.Count;
        picture.Slices.Add(slice);
        _isArithmetic = slice.Set.IsArithmetic;
        _isAdaptive = slice.IsAdaptive;
        (_quantizer, _lastDelta) = (slice.Quantizer, 0);
        Prepare(references);
        PrepareSamples();
        int address = _isAdaptive ? slice.First * 2 : slice.First;
        if (address < slice.First || address >= picture.Wanted)
            throw new MalformedFileException("A slice of H.264 begins behind its picture.");
        if (_isArithmetic)
        {
            _arithmetic.Reset(slice.Contexts, slice.Quantizer);
            _arithmetic.Begin();
            DecodeArithmetic(address);
        }
        else
            DecodeCodes(address);
    }

    private void DecodeCodes(int address)
    {
        bool isTopSkipped = false,
            isPairOfFields = false;
        while (true)
        {
            if (_slice.Kind != H264SliceKind.I)
            {
                int run = _bits.ReadUnsigned(_picture.Wanted);
                for (int left = run; left > 0; left--)
                {
                    Enter(address);
                    if (_isAdaptive)
                    {
                        if (IsTop(address))
                        {
                            isPairOfFields = InferField();
                            // When only the upper one is left out, the lower one tells for both.
                            if (left == 1 && _bits.HasMore)
                                isPairOfFields = _bits.Peek() >> 31 != 0;
                        }

                        _isField = isPairOfFields;
                        isTopSkipped = true;
                    }

                    DecodeSkipped();
                    address = Next(address);
                }

                if (run > 0 && !_bits.HasMore)
                    return;
            }

            Enter(address);
            if (_isAdaptive)
            {
                if (IsTop(address) || isTopSkipped)
                    isPairOfFields = _bits.ReadFlag();
                _isField = isPairOfFields;
                isTopSkipped = false;
            }

            DecodeBlock();
            if (!_bits.HasMore)
                return;
            address = Next(address);
        }
    }

    private void DecodeArithmetic(int address)
    {
        bool isPairOfFields = false,
            isTopSkipped = false,
            isNextSkipped = false;
        while (true)
        {
            Enter(address);
            bool isTop = _isAdaptive && IsTop(address),
                isSkipped = false;
            if (isTop)
                isPairOfFields = InferField();
            if (_isAdaptive)
                _isField = isPairOfFields;
            if (_slice.Kind != H264SliceKind.I)
            {
                if (_isAdaptive && !isTop && isTopSkipped)
                    isSkipped = isNextSkipped;
                else
                {
                    Locate();
                    isSkipped = ReadSkipped();
                }

                if (isTop && isSkipped)
                {
                    // The lower one tells whether both are of fields, if it is not left out too.
                    Keep(H264BlockKind.Skipped);
                    Enter(address + 1);
                    _isField = isPairOfFields;
                    Locate();
                    isNextSkipped = ReadSkipped();
                    if (!isNextSkipped)
                        isPairOfFields = ReadField();
                    Enter(address);
                    _isField = isPairOfFields;
                }

                isTopSkipped = isTop && isSkipped;
            }

            if (isSkipped)
                DecodeSkipped();
            else
            {
                if (isTop)
                    isPairOfFields = ReadField();
                if (_isAdaptive)
                    _isField = isPairOfFields;
                DecodeBlock();
            }

            if (!isTop && _arithmetic.DecodeEnd())
                return;
            address = Next(address);
        }
    }

    private static bool IsTop(int address) => (address & 1) == 0;

    // Goes to a macroblock, by its number in the picture.
    private void Enter(int address)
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

    private int Next(int address)
    {
        if (_groups is null)
            return address + 1;
        // Those of a pair are of one group.
        int shift = _isAdaptive ? 1 : 0;
        if (shift == 1 && IsTop(address))
            return address + 1;
        bool isByPairs = !_slice.Sequence.HasOnlyFrames && !_slice.IsField && !_isAdaptive;
        int group = GroupOf(address);
        do address++;
        while (address < _picture.Wanted && GroupOf(address) != group);
        return address;

        int GroupOf(int one) =>
            isByPairs ? _groups[one / (2 * _picture.Columns) * _picture.Columns + one % _picture.Columns] : _groups[one >> shift];
    }

    // Writes down what later ones ask first.
    private void Keep(H264BlockKind kind)
    {
        _kind = kind | (_isField ? H264BlockKind.Field : 0);
        _motion.Kinds[_block] = _kind;
        _picture.SliceOf[_block] = _number;
    }

    private void Count()
    {
        if (_picture.SliceOf[_block] is not NotThere and int slice && slice != _number)
            throw new MalformedFileException("A macroblock of H.264 is told twice.");
        _picture.Decoded++;
    }

    private void DecodeSkipped()
    {
        Count();
        Locate();
        bool isDirect = _slice.Kind == H264SliceKind.B;
        Keep(H264BlockKind.Skipped | (isDirect ? H264BlockKind.Direct : 0));
        ClearCoefficients();
        _lastDelta = 0;
        _picture.Quantizers[_block] = (sbyte)_quantizer;
        LoadMotion();
        if (isDirect)
        {
            PredictDirect(15);
            _picture.Directs[_block] = 15;
        }
        else
            PredictSkipped();
        KeepMotion();
        PredictInter();
    }

    private void ClearCoefficients()
    {
        _picture.Patterns[_block] = 0;
        _picture.Coded[_block] = 0;
        _picture.Filled[_block] = 0;
        _picture.Counts.AsSpan(_block * H264Picture.BlocksOfAll, H264Picture.BlocksOfAll).Clear();
    }

    private void DecodeBlock()
    {
        Count();
        Locate();
        // Kinds of P and B come before the intra ones, but are kept apart here.
        int kind = _isArithmetic ? ReadKindArithmetic(out bool isIntra) : ReadKindCode(out isIntra);
        ClearCoefficients();
        if (isIntra)
            DecodeIntra(kind);
        else
            DecodeInter(kind);
    }

    private int ReadKindCode(out bool isIntra)
    {
        int others = _slice.Kind switch
            {
                H264SliceKind.P => 5,
                H264SliceKind.B => 23,
                _ => 0,
            },
            kind = _bits.ReadUnsigned(others + IntraKinds - 1);
        isIntra = kind >= others;
        return isIntra ? kind - others : kind;
    }

    private void DecodeIntra(int kind)
    {
        if (_slice.Kind != H264SliceKind.I)
            ForgetMotion();
        else
            ForgetReferences();
        if (kind == PlainKind)
        {
            DecodePlain();
            return;
        }

        bool isWhole = kind > 0,
            isLarge = false;
        if (!isWhole)
            isLarge = _slice.Set.HasLargeTransforms && ReadLarge();
        Keep(
            isWhole ? H264BlockKind.Intra16
            : isLarge ? H264BlockKind.Intra8 | H264BlockKind.Large
            : H264BlockKind.Intra4
        );
        Span<byte> modes = _picture.Modes.AsSpan(_block * 16, 16);
        if (isWhole)
            modes.Fill(DcMode);
        else
            ReadModes(modes, isLarge);
        int colorMode = 0;
        if (_picture.Sequence.Chroma is 1 or 2)
            colorMode = ReadColorMode();
        _picture.ColorModes[_block] = (byte)colorMode;
        // Of a whole one the kind tells the mode and what has coefficients.
        int pattern = isWhole ? (kind > 12 ? 15 : 0) | (kind - 1) / 4 % 3 << 4 : ReadPattern(isIntra: true);
        _picture.Patterns[_block] = (byte)pattern;
        if (isWhole || pattern != 0)
            ReadQuantizer();
        else
            _lastDelta = 0;
        _picture.Quantizers[_block] = (sbyte)_quantizer;
        BeginResidual();
        if (isWhole || pattern != 0)
            ReadResidual(pattern);
        ReconstructIntra(isWhole ? (kind - 1) % 4 : -1, colorMode);
    }

    private void ReadModes(Span<byte> modes, bool isLarge)
    {
        int step = isLarge ? 4 : 1;
        for (int i = 0; i < 16; i += step)
        {
            int place = H264Blocks.Places[i],
                x = place & 3,
                y = place >> 2,
                left = x > 0 ? modes[place - 1] : ModeOf(_leftBlocks[y]),
                above = y > 0 ? modes[place - 4] : ModeOf(_above < 0 ? NotThere : _above * 16 + 12 + x),
                // Where one is not there, the mean is expected.
                expected = left < 0 || above < 0 ? DcMode : Math.Min(left, above),
                mode = expected;
            if (!ReadModeFlag())
            {
                int rest = ReadModeRest();
                mode = rest < expected ? rest : rest + 1;
            }

            modes[place] = (byte)mode;
            if (isLarge)
                (modes[place + 1], modes[place + 4], modes[place + 5]) = ((byte)mode, (byte)mode, (byte)mode);
        }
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

    private void DecodeInter(int kind)
    {
        ReadMotion(kind, out bool isWithoutSmall);
        int pattern = ReadPattern(isIntra: false);
        _picture.Patterns[_block] = (byte)pattern;
        if ((pattern & 15) != 0 && _slice.Set.HasLargeTransforms && isWithoutSmall && ReadLarge())
            Keep(_kind | H264BlockKind.Large);
        if (pattern != 0)
            ReadQuantizer();
        else
            _lastDelta = 0;
        _picture.Quantizers[_block] = (sbyte)_quantizer;
        PredictInter();
        if (pattern == 0)
            return;
        BeginResidual();
        ReadResidual(pattern);
        AddResidual();
    }

    private void ReadQuantizer()
    {
        int finer = 6 * (_picture.Sequence.Depth - 8),
            delta = _isArithmetic ? ReadDeltaArithmetic() : _bits.ReadSigned();
        if (delta < -(26 + finer / 2) || delta > 25 + finer / 2)
            throw new MalformedFileException("The quantizer of a macroblock of H.264 is out of its range.");
        _lastDelta = delta;
        _quantizer = (_quantizer + delta + 52 + 2 * finer) % (52 + finer) - finer;
    }

    private bool ReadLarge() => _isArithmetic ? ReadLargeArithmetic() : _bits.ReadFlag();

    private bool ReadModeFlag() => _isArithmetic ? _arithmetic.Decode(68) != 0 : _bits.ReadFlag();

    private int ReadModeRest() =>
        _isArithmetic ? _arithmetic.Decode(69) | _arithmetic.Decode(69) << 1 | _arithmetic.Decode(69) << 2 : (int)_bits.Read(3);

    private int ReadColorMode() => _isArithmetic ? ReadColorModeArithmetic() : _bits.ReadUnsigned(3);

    private int ReadPattern(bool isIntra)
    {
        if (_isArithmetic)
            return ReadPatternArithmetic();
        bool hasColors = _picture.Sequence.Chroma is 1 or 2;
        int code = _bits.ReadUnsigned(hasColors ? 47 : 15);
        return (
            hasColors
                ? isIntra
                    ? H264Tables.IntraPatterns
                    : H264Tables.InterPatterns
                : isIntra
                    ? H264Tables.IntraPatternsOfOne
                    : H264Tables.InterPatternsOfOne
        )[code];
    }

    private void DecodePlain()
    {
        Keep(H264BlockKind.Plain);
        _picture.Patterns[_block] = 0x2F;
        _picture.Coded[_block] = ulong.MaxValue;
        _picture.Counts.AsSpan(_block * H264Picture.BlocksOfAll, H264Picture.BlocksOfAll).Fill(16);
        _picture.Modes.AsSpan(_block * 16, 16).Fill(DcMode);
        _picture.ColorModes[_block] = 0;
        // The edges take the finest one, and the next macroblock follows the one before.
        _picture.Quantizers[_block] = 0;
        _lastDelta = 0;
        if (_isArithmetic)
            _arithmetic.End();
        else
            _bits.AlignToByte();
        ReadSamples();
        if (_isArithmetic)
            _arithmetic.Begin();
    }
}
