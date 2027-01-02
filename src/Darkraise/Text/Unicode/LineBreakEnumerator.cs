namespace Darkraise.Text.Unicode;

/// <summary>
/// Enumerates the line break opportunities of a text (<see cref="LineBreaks.Enumerate"/>) in one forward pass. It
/// works on rule LB9's units, a character with the combining marks and joiners it absorbs, and carries the rules'
/// context forward (the spaces after ZW, OP, a quotation mark, CL, CP or B2, the number of LB25, the regional
/// indicators' count), looking ahead at most two units.
/// </summary>
public ref struct LineBreakEnumerator
{
    private readonly ReadOnlySpan<char> _text;
    private readonly CancellationToken _cancellationToken;

    // Whether a small kana or a prolonged sound mark (class CJ) may start a line, as every ideograph may.
    private readonly bool _breaksBeforeSmallKana;
    private int _nextCheck;
    private bool _started;
    private bool _done;

    // The last two units before the boundary; HasBeforePrevious is false at the start of the text.
    private Unit _previous;
    private Unit _beforePrevious;
    private bool _hasBeforePrevious;

    // The last unit that is not SP, and the unit before it, for the "X SP*" rules.
    private Unit _beforeSpaces;
    private LineBreakClass _beforeSpacesPrevious;
    private bool _beforeSpacesAtStart;

    private NumberState _number;
    private int _regionalIndicators;

    // The units read ahead, from _readTo on.
    private int _readTo;
    private Unit _queue0;
    private Unit _queue1;
    private Unit _queue2;
    private int _queued;

    internal LineBreakEnumerator(ReadOnlySpan<char> text, CancellationToken cancellationToken, bool breaksBeforeSmallKana = false)
    {
        _text = text;
        _breaksBeforeSmallKana = breaksBeforeSmallKana;
        _cancellationToken = cancellationToken;
        _nextCheck = 4096;
        Current = default;
    }

    private enum NumberState : byte
    {
        None,

        // NU (SY | IS)*
        Number,

        // NU (SY | IS)* (CL | CP)
        Closed,
    }

    private enum Decision : byte
    {
        NoBreak,
        Break,
        Mandatory,
    }

    [Flags]
    private enum UnitFlags : byte
    {
        None = 0,
        InitialPunctuation = 1,
        FinalPunctuation = 2,
        EastAsian = 4,
        UnassignedPictographic = 8,
        DottedCircle = 16,
        Hyphen = 32,
        EndsWithZwj = 64,
    }

    /// <summary>The current opportunity.</summary>
    public LineBreakOpportunity Current { get; private set; }

    /// <summary>The code points read so far, for the scaling tests.</summary>
    internal long Steps { get; private set; }

    /// <summary>Returns this enumerator, so a <c>foreach</c> can run over it.</summary>
    public readonly LineBreakEnumerator GetEnumerator() => this;

    /// <summary>Advances to the next opportunity.</summary>
    /// <returns>Whether there was another opportunity.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public bool MoveNext()
    {
        if (_done)
            return false;
        if (!_started)
        {
            _started = true;
            if (_text.Length == 0)
            {
                _done = true;
                return false;
            }
            // LB2: no break at the start of the text.
            Accept(Take());
        }

        while (true)
        {
            if (_previous.End >= _text.Length)
            {
                // LB3.
                Current = new LineBreakOpportunity(_text.Length, true);
                _done = true;
                return true;
            }
            Unit next = Take();
            Decision decision = Decide(next);
            Accept(next);
            if (decision != Decision.NoBreak)
            {
                Current = new LineBreakOpportunity(next.Start, decision == Decision.Mandatory);
                return true;
            }
        }
    }

    private Decision Decide(in Unit next)
    {
        LineBreakClass p = _previous.Class;
        LineBreakClass n = next.Class;

        // LB4, LB5.
        if (p == LineBreakClass.BK)
            return Decision.Mandatory;
        if (p == LineBreakClass.CR && n == LineBreakClass.LF)
            return Decision.NoBreak;
        if (p is LineBreakClass.CR or LineBreakClass.LF or LineBreakClass.NL)
            return Decision.Mandatory;
        // LB6, LB7.
        if (
            n
            is LineBreakClass.BK
                or LineBreakClass.CR
                or LineBreakClass.LF
                or LineBreakClass.NL
                or LineBreakClass.SP
                or LineBreakClass.ZW
        )
            return Decision.NoBreak;
        // LB8: ZW SP* ÷.
        if (_beforeSpaces.Class == LineBreakClass.ZW)
            return Decision.Break;
        // LB8a.
        if (Has(_previous, UnitFlags.EndsWithZwj))
            return Decision.NoBreak;
        // LB9 and LB10 are applied in Read. LB11, LB12, LB12a.
        if (n == LineBreakClass.WJ || p == LineBreakClass.WJ || p == LineBreakClass.GL)
            return Decision.NoBreak;
        if (n == LineBreakClass.GL && p is not (LineBreakClass.SP or LineBreakClass.BA or LineBreakClass.HY))
            return Decision.NoBreak;
        // LB13.
        if (n is LineBreakClass.CL or LineBreakClass.CP or LineBreakClass.EX or LineBreakClass.SY)
            return Decision.NoBreak;
        // LB14: OP SP* ×.
        if (_beforeSpaces.Class == LineBreakClass.OP)
            return Decision.NoBreak;
        // LB15a: (sot | BK | CR | LF | NL | OP | QU | GL | SP | ZW) [\p{Pi}&QU] SP* ×.
        if (
            _beforeSpaces.Class == LineBreakClass.QU
            && Has(_beforeSpaces, UnitFlags.InitialPunctuation)
            && (
                _beforeSpacesAtStart
                || _beforeSpacesPrevious
                    is LineBreakClass.BK
                        or LineBreakClass.CR
                        or LineBreakClass.LF
                        or LineBreakClass.NL
                        or LineBreakClass.OP
                        or LineBreakClass.QU
                        or LineBreakClass.GL
                        or LineBreakClass.SP
                        or LineBreakClass.ZW
            )
        )
        {
            return Decision.NoBreak;
        }
        // LB15b: × [\p{Pf}&QU] (SP | GL | WJ | CL | QU | CP | EX | IS | SY | BK | CR | LF | NL | ZW | eot).
        if (n == LineBreakClass.QU && Has(next, UnitFlags.FinalPunctuation))
        {
            if (
                !TryPeek(0, out Unit after)
                || after.Class
                    is LineBreakClass.SP
                        or LineBreakClass.GL
                        or LineBreakClass.WJ
                        or LineBreakClass.CL
                        or LineBreakClass.QU
                        or LineBreakClass.CP
                        or LineBreakClass.EX
                        or LineBreakClass.IS
                        or LineBreakClass.SY
                        or LineBreakClass.BK
                        or LineBreakClass.CR
                        or LineBreakClass.LF
                        or LineBreakClass.NL
                        or LineBreakClass.ZW
            )
            {
                return Decision.NoBreak;
            }
        }
        // LB15c, LB15d.
        if (n == LineBreakClass.IS)
        {
            return p == LineBreakClass.SP && TryPeek(0, out Unit after) && after.Class == LineBreakClass.NU
                ? Decision.Break
                : Decision.NoBreak;
        }
        // LB16: (CL | CP) SP* × NS.
        if (n == LineBreakClass.NS && _beforeSpaces.Class is LineBreakClass.CL or LineBreakClass.CP)
            return Decision.NoBreak;
        // LB17: B2 SP* × B2.
        if (n == LineBreakClass.B2 && _beforeSpaces.Class == LineBreakClass.B2)
            return Decision.NoBreak;
        // LB18.
        if (p == LineBreakClass.SP)
            return Decision.Break;
        // LB19.
        if (n == LineBreakClass.QU && !Has(next, UnitFlags.InitialPunctuation))
            return Decision.NoBreak;
        if (p == LineBreakClass.QU && !Has(_previous, UnitFlags.FinalPunctuation))
            return Decision.NoBreak;
        // LB19a.
        if (n == LineBreakClass.QU)
        {
            if (!Has(_previous, UnitFlags.EastAsian))
                return Decision.NoBreak;
            if (!TryPeek(0, out Unit after) || !Has(after, UnitFlags.EastAsian))
                return Decision.NoBreak;
        }
        if (
            p == LineBreakClass.QU
            && (!Has(next, UnitFlags.EastAsian) || !_hasBeforePrevious || !Has(_beforePrevious, UnitFlags.EastAsian))
        )
            return Decision.NoBreak;
        // LB20.
        if (n == LineBreakClass.CB || p == LineBreakClass.CB)
            return Decision.Break;
        // LB20a: (sot | BK | CR | LF | NL | SP | ZW | CB | GL) (HY | U+2010) × AL.
        if (
            n == LineBreakClass.AL
            && (p == LineBreakClass.HY || Has(_previous, UnitFlags.Hyphen))
            && (
                !_hasBeforePrevious
                || _beforePrevious.Class
                    is LineBreakClass.BK
                        or LineBreakClass.CR
                        or LineBreakClass.LF
                        or LineBreakClass.NL
                        or LineBreakClass.SP
                        or LineBreakClass.ZW
                        or LineBreakClass.CB
                        or LineBreakClass.GL
            )
        )
        {
            return Decision.NoBreak;
        }
        // LB21.
        if (n is LineBreakClass.BA or LineBreakClass.HY or LineBreakClass.NS || p == LineBreakClass.BB)
            return Decision.NoBreak;
        // LB21a: HL (HY | [BA - $EastAsian]) × [^HL].
        if (
            n != LineBreakClass.HL
            && _hasBeforePrevious
            && _beforePrevious.Class == LineBreakClass.HL
            && (p == LineBreakClass.HY || (p == LineBreakClass.BA && !Has(_previous, UnitFlags.EastAsian)))
        )
        {
            return Decision.NoBreak;
        }
        // LB21b, LB22.
        if ((p == LineBreakClass.SY && n == LineBreakClass.HL) || n == LineBreakClass.IN)
            return Decision.NoBreak;
        // LB23.
        if (
            (p is LineBreakClass.AL or LineBreakClass.HL && n == LineBreakClass.NU)
            || (p == LineBreakClass.NU && n is LineBreakClass.AL or LineBreakClass.HL)
        )
            return Decision.NoBreak;
        // LB23a.
        if (
            (p == LineBreakClass.PR && n is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM)
            || (p is LineBreakClass.ID or LineBreakClass.EB or LineBreakClass.EM && n == LineBreakClass.PO)
        )
        {
            return Decision.NoBreak;
        }
        // LB24.
        if (
            (p is LineBreakClass.PR or LineBreakClass.PO && n is LineBreakClass.AL or LineBreakClass.HL)
            || (p is LineBreakClass.AL or LineBreakClass.HL && n is LineBreakClass.PR or LineBreakClass.PO)
        )
        {
            return Decision.NoBreak;
        }
        // LB25.
        if (NumberContinues(p, n))
            return Decision.NoBreak;
        // LB26, LB27.
        if (
            (p == LineBreakClass.JL && n is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.H2 or LineBreakClass.H3)
            || (p is LineBreakClass.JV or LineBreakClass.H2 && n is LineBreakClass.JV or LineBreakClass.JT)
            || (p is LineBreakClass.JT or LineBreakClass.H3 && n == LineBreakClass.JT)
            || (IsKorean(p) && n == LineBreakClass.PO)
            || (p == LineBreakClass.PR && IsKorean(n))
        )
        {
            return Decision.NoBreak;
        }
        // LB28.
        if (p is LineBreakClass.AL or LineBreakClass.HL && n is LineBreakClass.AL or LineBreakClass.HL)
            return Decision.NoBreak;
        // LB28a.
        if (BrahmicContinues(next))
            return Decision.NoBreak;
        // LB29.
        if (p == LineBreakClass.IS && n is LineBreakClass.AL or LineBreakClass.HL)
            return Decision.NoBreak;
        // LB30.
        if (
            (
                p is LineBreakClass.AL or LineBreakClass.HL or LineBreakClass.NU
                && n == LineBreakClass.OP
                && !Has(next, UnitFlags.EastAsian)
            )
            || (
                p == LineBreakClass.CP
                && !Has(_previous, UnitFlags.EastAsian)
                && n is LineBreakClass.AL or LineBreakClass.HL or LineBreakClass.NU
            )
        )
        {
            return Decision.NoBreak;
        }
        // LB30a: an odd number of regional indicators before the boundary.
        if (p == LineBreakClass.RI && n == LineBreakClass.RI && (_regionalIndicators & 1) == 1)
            return Decision.NoBreak;
        // LB30b.
        if (n == LineBreakClass.EM && (p == LineBreakClass.EB || Has(_previous, UnitFlags.UnassignedPictographic)))
            return Decision.NoBreak;
        // LB31.
        return Decision.Break;
    }

    private bool NumberContinues(LineBreakClass p, LineBreakClass n)
    {
        switch (n)
        {
            case LineBreakClass.PO or LineBreakClass.PR when _number != NumberState.None:
            case LineBreakClass.NU when _number == NumberState.Number:
            case LineBreakClass.NU when p is LineBreakClass.PO or LineBreakClass.PR or LineBreakClass.HY or LineBreakClass.IS:
                return true;
            case LineBreakClass.OP when p is LineBreakClass.PO or LineBreakClass.PR:
                // PO × OP NU, PO × OP IS NU, and the same after PR.
                if (!TryPeek(0, out Unit first))
                    return false;
                if (first.Class == LineBreakClass.NU)
                    return true;
                return first.Class == LineBreakClass.IS && TryPeek(1, out Unit second) && second.Class == LineBreakClass.NU;
            default:
                return false;
        }
    }

    private bool BrahmicContinues(in Unit next)
    {
        LineBreakClass p = _previous.Class;
        LineBreakClass n = next.Class;
        // AP × (AK | ◌ | AS); (AK | ◌ | AS) × (VF | VI).
        if (p == LineBreakClass.AP && IsAksara(next))
            return true;
        if (IsAksara(_previous) && n is LineBreakClass.VF or LineBreakClass.VI)
            return true;
        // (AK | ◌ | AS) VI × (AK | ◌).
        if (
            p == LineBreakClass.VI
            && _hasBeforePrevious
            && IsAksara(_beforePrevious)
            && (n == LineBreakClass.AK || Has(next, UnitFlags.DottedCircle))
        )
        {
            return true;
        }
        // (AK | ◌ | AS) × (AK | ◌ | AS) VF.
        return IsAksara(_previous) && IsAksara(next) && TryPeek(0, out Unit after) && after.Class == LineBreakClass.VF;
    }

    private static bool IsAksara(in Unit unit) =>
        unit.Class is LineBreakClass.AK or LineBreakClass.AS || Has(unit, UnitFlags.DottedCircle);

    private static bool IsKorean(LineBreakClass type) =>
        type is LineBreakClass.JL or LineBreakClass.JV or LineBreakClass.JT or LineBreakClass.H2 or LineBreakClass.H3;

    private static bool Has(in Unit unit, UnitFlags flag) => (unit.Flags & flag) != 0;

    private void Accept(in Unit unit)
    {
        if (_started && _previous.End > 0)
        {
            _beforePrevious = _previous;
            _hasBeforePrevious = true;
        }
        LineBreakClass type = unit.Class;
        if (type != LineBreakClass.SP)
        {
            _beforeSpacesAtStart = _previous.End == 0;
            _beforeSpacesPrevious = _previous.Class;
            _beforeSpaces = unit;
        }
        _number = type switch
        {
            LineBreakClass.NU => NumberState.Number,
            LineBreakClass.SY or LineBreakClass.IS when _number == NumberState.Number => NumberState.Number,
            LineBreakClass.CL or LineBreakClass.CP when _number == NumberState.Number => NumberState.Closed,
            _ => NumberState.None,
        };
        _regionalIndicators = type == LineBreakClass.RI ? _regionalIndicators + 1 : 0;
        _previous = unit;
    }

    // The next unit, from the queue; the queue then starts after it.
    private Unit Take()
    {
        TryPeek(0, out Unit unit);
        _queue0 = _queue1;
        _queue1 = _queue2;
        _queued--;
        _readTo = unit.End;
        return unit;
    }

    // The unit at a distance of 0 to 2 after the last one taken; false past the end of the text.
    private bool TryPeek(int distance, out Unit unit)
    {
        while (_queued <= distance)
        {
            int start = _queued switch
            {
                0 => _readTo,
                1 => _queue0.End,
                _ => _queue1.End,
            };
            if (start >= _text.Length)
            {
                unit = default;
                return false;
            }
            Unit read = Read(start);
            switch (_queued)
            {
                case 0:
                    _queue0 = read;
                    break;
                case 1:
                    _queue1 = read;
                    break;
                default:
                    _queue2 = read;
                    break;
            }
            _queued++;
        }
        unit = distance switch
        {
            0 => _queue0,
            1 => _queue1,
            _ => _queue2,
        };
        return true;
    }

    // One unit: a character and the CM and ZWJ characters LB9 joins to it, or a CM or ZWJ that LB10 makes AL.
    private Unit Read(int start)
    {
        int codePoint = ReadCodePoint(start, out int width);
        LineBreakClass raw = UnicodeProperties.GetLineBreakClass(codePoint);
        LineBreakClass type = Resolve(raw, codePoint);
        UnitFlags flags = UnitFlags.None;
        if (type is LineBreakClass.CM or LineBreakClass.ZWJ)
        {
            // LB10: the properties of U+0041.
            type = LineBreakClass.AL;
        }
        else
        {
            if (type == LineBreakClass.QU)
            {
                GeneralCategory category = UnicodeProperties.GetGeneralCategory(codePoint);
                if (category == GeneralCategory.Pi)
                    flags |= UnitFlags.InitialPunctuation;
                else if (category == GeneralCategory.Pf)
                    flags |= UnitFlags.FinalPunctuation;
            }
            if (UnicodeProperties.IsEastAsianWide(codePoint))
                flags |= UnitFlags.EastAsian;
            if (UnicodeProperties.IsUnassignedPictographic(codePoint))
                flags |= UnitFlags.UnassignedPictographic;
            if (codePoint == 0x25CC)
                flags |= UnitFlags.DottedCircle;
            if (codePoint == 0x2010)
                flags |= UnitFlags.Hyphen;
        }
        bool endsWithZwj = raw == LineBreakClass.ZWJ;
        int end = start + width;
        if (
            type
            is not (
                LineBreakClass.BK
                or LineBreakClass.CR
                or LineBreakClass.LF
                or LineBreakClass.NL
                or LineBreakClass.SP
                or LineBreakClass.ZW
            )
        )
        {
            // LB9: X (CM | ZWJ)* is X.
            while (end < _text.Length)
            {
                int mark = ReadCodePoint(end, out int markWidth);
                LineBreakClass markClass = Resolve(UnicodeProperties.GetLineBreakClass(mark), mark);
                if (markClass is not (LineBreakClass.CM or LineBreakClass.ZWJ))
                    break;
                endsWithZwj = markClass == LineBreakClass.ZWJ;
                end += markWidth;
            }
        }
        if (endsWithZwj)
            flags |= UnitFlags.EndsWithZwj;
        return new Unit(start, end, type, flags);
    }

    // LB1's default resolution.
    private readonly LineBreakClass Resolve(LineBreakClass type, int codePoint) =>
        type switch
        {
            LineBreakClass.AI or LineBreakClass.SG or LineBreakClass.XX => LineBreakClass.AL,
            LineBreakClass.CJ => _breaksBeforeSmallKana ? LineBreakClass.ID : LineBreakClass.NS,
            LineBreakClass.SA => UnicodeProperties.GetGeneralCategory(codePoint) is GeneralCategory.Mn or GeneralCategory.Mc
                ? LineBreakClass.CM
                : LineBreakClass.AL,
            _ => type,
        };

    private int ReadCodePoint(int index, out int width)
    {
        Steps++;
        if (index >= _nextCheck)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _nextCheck = index + 4096;
        }
        return Utf16.Read(_text, index, out width);
    }

    private readonly record struct Unit(int Start, int End, LineBreakClass Class, UnitFlags Flags);
}
