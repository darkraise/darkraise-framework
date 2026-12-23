// Origin: https://download.osgeo.org/libtiff/tiff-4.7.1.tar.gz (libtiff/tif_fax3.c and libtiff/tif_fax3.h)
// Version: libtiff 4.7.1, ported to C#.
// Licence: LibTIFF licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.IO.Compression;

// How the lines of a fax image are coded.
internal enum CcittFaxCoding : byte
{
    // TIFF compression 2 (CCITT RLE): every line one-dimensional, without an EOL, ending on a byte boundary.
    ModifiedHuffman,

    // T.4 one-dimensional (TIFF compression 3): each line after an EOL.
    Group3OneDimensional,

    // T.4 two-dimensional (TIFF compression 3, T4Options bit 0): each line's EOL followed by a bit that says whether
    // the line is coded on its own or against the line above.
    Group3TwoDimensional,

    // T.6 (TIFF compression 4): every line coded against the line above, without EOLs.
    Group4,
}

internal readonly record struct CcittFaxOptions(CcittFaxCoding Coding);

// What CcittFaxDecoder.ReadLine gave.
internal enum CcittFaxLine : byte
{
    Whole,

    // Completed as libtiff completes a damaged line, or decoding stopped in it; Problem says what was wrong.
    Damaged,

    // Decoding stopped on an earlier line: zero samples.
    PastEnd,
}

// libtiff's CCITT decoders (Fax3DecodeRLE, Fax3Decode1D, Fax3Decode2D and Fax4Decode over the tables of
// CcittFaxTables), one line at a time over the whole compressed data of one strip or tile, each byte read first bit
// highest. A line is written packed, its first pixel in the highest bit, white runs as 0 and black runs as 1, as
// _TIFFFax3fillruns writes them into a zeroed buffer.
//
// Recovery is libtiff's: a line with a bad code, an uncompressed-mode code or the wrong length is completed and
// decoding goes on at the next line. When the data ends early or a line holds more runs than libtiff's arrays, the
// line is left as libtiff leaves it and every later line is zero samples. Group 3 data whose EOLs turn out to be
// missing is decoded again from its start without them, into the lines from the current one on, as libtiff retries it.
//
// Restart begins the next strip or tile of the same image as Fax3PreDecode begins one. That EOLs are missing and the
// contents of the run arrays carry over, as they do across the strips of one TIFF directory in libtiff, where a
// damaged line can read runs a previous line left behind.
internal sealed class CcittFaxDecoder
{
    private static readonly byte[] Reversed = BuildReversed();

    private readonly CcittFaxCoding _coding;
    private readonly int _width;
    private readonly int _runCapacity;
    private readonly uint[] _first;
    private readonly uint[] _second;
    private uint[] _current;
    private uint[] _reference;
    private ReadOnlyMemory<byte> _data;
    private int _position;
    private uint _bitAccumulator;
    private int _bitsAvailable;
    private int _eolCount;
    private bool _withoutEols;
    private bool _ended;

    public CcittFaxDecoder(ReadOnlyMemory<byte> data, CcittFaxOptions options, int width)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)options.Coding, (int)CcittFaxCoding.Group4, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        bool twoDimensional = options.Coding is CcittFaxCoding.Group3TwoDimensional or CcittFaxCoding.Group4;

        // Fax3SetupState's nruns. Each array holds one run more, where _TIFFFax3fillruns may append a zero run.
        long runs = ((width + 1L + 31) / 32 * 32) * (twoDimensional ? 2 : 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(runs, Array.MaxLength - 1L, nameof(width));
        _coding = options.Coding;
        _width = width;
        _runCapacity = (int)runs;
        _first = AllocationHook.Allocate<uint>(runs + 1);
        _second = twoDimensional ? AllocationHook.Allocate<uint>(runs + 1) : [];
        _current = _first;
        _reference = _second;
        Restart(data);
    }

    // The first problem of the line the last ReadLine call reported as damaged, or null.
    public string? Problem { get; private set; }

    public void Restart(ReadOnlyMemory<byte> data)
    {
        _data = data;
        _position = 0;
        _bitAccumulator = 0;
        _bitsAvailable = 0;
        _eolCount = 0;
        _ended = false;
        _current = _first;
        if (_second.Length > 0)
        {
            _reference = _second;
            _reference[0] = (uint)_width;
            _reference[1] = 0;
        }
    }

    // Writes the next line into the first (width + 7) / 8 bytes of row.
    public CcittFaxLine ReadLine(Span<byte> row)
    {
        int rowBytes = (_width + 7) >> 3;
        ArgumentOutOfRangeException.ThrowIfLessThan(row.Length, rowBytes, nameof(row));
        row = row[..rowBytes];
        Problem = null;
        if (_ended)
        {
            row.Clear();
            return CcittFaxLine.PastEnd;
        }

        var line = new LineState(_data.Span, _current, _reference, _width, _runCapacity)
        {
            Position = _position,
            Accumulator = _bitAccumulator,
            Available = _bitsAvailable,
            EolCount = _eolCount,
            WithoutEols = _withoutEols,
        };
        bool goesOn = _coding switch
        {
            CcittFaxCoding.ModifiedHuffman => DecodeModifiedHuffman(ref line, row),
            CcittFaxCoding.Group3OneDimensional => DecodeGroup3(ref line, row, twoDimensional: false),
            CcittFaxCoding.Group3TwoDimensional => DecodeGroup3(ref line, row, twoDimensional: true),
            _ => DecodeGroup4(ref line, row),
        };
        _position = line.Position;
        _bitAccumulator = line.Accumulator;
        _bitsAvailable = line.Available;
        _eolCount = line.EolCount;
        _withoutEols = line.WithoutEols;
        if (!goesOn)
        {
            _ended = true;
        }
        else if (_second.Length > 0)
        {
            (_current, _reference) = (_reference, _current);
        }

        Problem = line.Problem;
        return line.Problem is null ? CcittFaxLine.Whole : CcittFaxLine.Damaged;
    }

    // Fax3DecodeRLE's loop body: the line, then the bits left in its last byte dropped (FAXMODE_BYTEALIGN).
    private static bool DecodeModifiedHuffman(ref LineState line, Span<byte> row)
    {
        Step step = Expand1D(ref line);
        if (step == Step.Stopped)
        {
            row.Clear();
            return false;
        }

        line.Fill(row);
        if (step == Step.EndOfData)
        {
            return false;
        }

        line.ClearBits(line.Available & 7);
        return true;
    }

    // Fax3Decode1D's and Fax3Decode2D's loop bodies.
    private static bool DecodeGroup3(ref LineState line, Span<byte> row, bool twoDimensional)
    {
        while (!line.WithoutEols)
        {
            Sync sync = SyncEol(ref line);
            if (sync == Sync.Found)
            {
                break;
            }

            if (sync == Sync.EndOfData)
            {
                return EndAtLineStart(ref line, row);
            }

            // RETRY_WITHOUT_EOL: CACHE_STATE takes the data and the bit state from the start of the strip again, as
            // Fax3PreDecode left them, while the line being written stays the same.
            line.WithoutEols = true;
            line.Position = 0;
            line.Accumulator = 0;
            line.Available = 0;
            line.EolCount = 0;
        }

        Step step;
        if (twoDimensional)
        {
            if (!line.NeedBits8(1))
            {
                return EndAtLineStart(ref line, row);
            }

            bool oneDimensional = line.GetBits(1) != 0;
            line.ClearBits(1);
            line.ReferenceIndex = 0;
            line.B1 = (int)line.Reference[line.ReferenceIndex++];
            step = oneDimensional ? Expand1D(ref line) : Expand2D(ref line);
        }
        else
        {
            step = Expand1D(ref line);
        }

        if (step == Step.Stopped)
        {
            row.Clear();
            return false;
        }

        line.Fill(row);
        if (step == Step.EndOfData)
        {
            return false;
        }

        // The imaginary change at the end of the line, for the line below.
        if (twoDimensional && line.RunIndex < line.Capacity)
        {
            _ = line.SetValue(0);
        }

        return true;
    }

    // Fax4Decode's loop body. An EOL ends the data as libtiff's EOFB does.
    private static bool DecodeGroup4(ref LineState line, Span<byte> row)
    {
        line.ReferenceIndex = 0;
        line.B1 = (int)line.Reference[line.ReferenceIndex++];
        Step step = Expand2D(ref line);
        if (step == Step.Stopped)
        {
            row.Clear();
            return false;
        }

        line.Fill(row);
        if (step == Step.EndOfData || line.EolCount != 0)
        {
            return false;
        }

        // The imaginary change; libtiff's check here fails the strip after the line was written.
        return line.SetValue(0);
    }

    // The EOF1D and EOF2D labels: the data ends before the line begins.
    private static bool EndAtLineStart(ref LineState line, Span<byte> row)
    {
        if (!line.CleanupRuns())
        {
            row.Clear();
            return false;
        }

        line.Fill(row);
        return false;
    }

    // SYNC_EOL: an EOL is eleven zero bits and a one, after any fill bits. A Group 3 recognition of an EOL elsewhere
    // takes only the eleven zeros (EolCount), and the scan goes on from there.
    private static Sync SyncEol(ref LineState line)
    {
        if (line.EolCount == 0)
        {
            while (true)
            {
                if (!line.NeedBits16(11))
                {
                    return Sync.EndOfData;
                }

                if (line.GetBits(11) == 0)
                {
                    break;
                }

                line.ClearBits(1);
            }
        }

        while (true)
        {
            if (!line.NeedBits8(8))
            {
                return Sync.NoEol;
            }

            if (line.GetBits(8) != 0)
            {
                break;
            }

            line.ClearBits(8);
        }

        while (line.GetBits(1) == 0)
        {
            line.ClearBits(1);
        }

        line.ClearBits(1);
        line.EolCount = 0;
        return Sync.Found;
    }

    // EXPAND1D. Unlike the codes, the line's width is checked only after each terminating code.
    private static Step Expand1D(ref LineState line)
    {
        ReadOnlySpan<CcittFaxEntry> white = CcittFaxTables.White;
        ReadOnlySpan<CcittFaxEntry> black = CcittFaxTables.Black;
        while (true)
        {
            while (true)
            {
                if (!line.NeedBits16(12))
                {
                    goto EndOfData;
                }

                CcittFaxEntry entry = white[(int)line.GetBits(12)];
                line.ClearBits(entry.Width);
                switch (entry.State)
                {
                    case CcittFaxState.Eol:
                        line.EolCount = 1;
                        goto Done;
                    case CcittFaxState.TermW:
                        if (!line.SetValue(entry.Param))
                        {
                            return Step.Stopped;
                        }

                        goto WhiteDone;
                    case CcittFaxState.MakeUpW:
                    case CcittFaxState.MakeUp:
                        line.A0 += entry.Param;
                        line.RunLength += entry.Param;
                        break;
                    default:
                        line.Unexpected();
                        goto Done;
                }
            }

            WhiteDone:
            if (line.A0 >= line.Width)
            {
                goto Done;
            }

            while (true)
            {
                if (!line.NeedBits16(13))
                {
                    goto EndOfData;
                }

                CcittFaxEntry entry = black[(int)line.GetBits(13)];
                line.ClearBits(entry.Width);
                switch (entry.State)
                {
                    case CcittFaxState.Eol:
                        line.EolCount = 1;
                        goto Done;
                    case CcittFaxState.TermB:
                        if (!line.SetValue(entry.Param))
                        {
                            return Step.Stopped;
                        }

                        goto BlackDone;
                    case CcittFaxState.MakeUpB:
                    case CcittFaxState.MakeUp:
                        line.A0 += entry.Param;
                        line.RunLength += entry.Param;
                        break;
                    default:
                        line.Unexpected();
                        goto Done;
                }
            }

            BlackDone:
            if (line.A0 >= line.Width)
            {
                goto Done;
            }

            // A white and a black run of zero pixels say nothing.
            if (line.Runs[line.RunIndex - 1] == 0 && line.Runs[line.RunIndex - 2] == 0)
            {
                line.RunIndex -= 2;
            }
        }

        EndOfData:
        line.PrematureEndOfData();
        return line.CleanupRuns() ? Step.EndOfData : Step.Stopped;

        Done:
        return line.CleanupRuns() ? Step.Done : Step.Stopped;
    }

    // EXPAND2D: a0 is the position coded so far, b1 the next change on the line above of the colour opposite to a0's.
    private static Step Expand2D(ref LineState line)
    {
        ReadOnlySpan<CcittFaxEntry> main = CcittFaxTables.Main;
        while (line.A0 < line.Width)
        {
            if (line.RunIndex >= line.Capacity)
            {
                return line.TooManyRuns();
            }

            if (!line.NeedBits8(7))
            {
                goto EndOfData;
            }

            CcittFaxEntry entry = main[(int)line.GetBits(7)];
            line.ClearBits(entry.Width);
            switch (entry.State)
            {
                case CcittFaxState.Pass:
                    if (!line.CheckB1())
                    {
                        return Step.Stopped;
                    }

                    if (line.ReferenceIndex + 1 >= line.Capacity)
                    {
                        return line.TooManyRuns();
                    }

                    line.B1 += (int)line.Reference[line.ReferenceIndex++];
                    line.RunLength += line.B1 - line.A0;
                    line.A0 = line.B1;
                    line.B1 += (int)line.Reference[line.ReferenceIndex++];
                    break;
                case CcittFaxState.Horiz:
                    bool blackFirst = (line.RunIndex & 1) != 0;
                    Run run = HorizontalRun(ref line, blackFirst);
                    if (run == Run.Set)
                    {
                        run = HorizontalRun(ref line, !blackFirst);
                    }

                    if (run == Run.Bad)
                    {
                        line.Unexpected();
                        goto LineEnd;
                    }

                    if (run == Run.EndOfData)
                    {
                        goto EndOfData;
                    }

                    if (run == Run.Stopped || !line.CheckB1())
                    {
                        return Step.Stopped;
                    }

                    break;
                case CcittFaxState.V0:
                case CcittFaxState.VR:
                    if (!line.CheckB1())
                    {
                        return Step.Stopped;
                    }

                    int right = entry.State == CcittFaxState.VR ? entry.Param : 0;
                    if (!line.SetValue(line.B1 - line.A0 + right))
                    {
                        return Step.Stopped;
                    }

                    if (line.ReferenceIndex >= line.Capacity)
                    {
                        return line.TooManyRuns();
                    }

                    line.B1 += (int)line.Reference[line.ReferenceIndex++];
                    break;
                case CcittFaxState.VL:
                    if (!line.CheckB1())
                    {
                        return Step.Stopped;
                    }

                    if (line.B1 < line.A0 + entry.Param)
                    {
                        line.Unexpected();
                        goto LineEnd;
                    }

                    if (!line.SetValue(line.B1 - line.A0 - entry.Param))
                    {
                        return Step.Stopped;
                    }

                    // libtiff reads before the line above here, which only damaged data reaches.
                    if (line.ReferenceIndex == 0)
                    {
                        return line.BeforeReferenceStart();
                    }

                    line.B1 -= (int)line.Reference[--line.ReferenceIndex];
                    break;
                case CcittFaxState.Ext:
                    line.Runs[line.RunIndex++] = (uint)(line.Width - line.A0);
                    line.Extension();
                    goto LineEnd;
                case CcittFaxState.Eol:
                    line.Runs[line.RunIndex++] = (uint)(line.Width - line.A0);
                    if (!line.NeedBits8(4))
                    {
                        goto EndOfData;
                    }

                    if (line.GetBits(4) != 0)
                    {
                        line.Unexpected();
                    }

                    line.ClearBits(4);
                    line.EolCount = 1;
                    goto LineEnd;
                default:
                    goto BadCode;
            }
        }

        if (line.RunLength != 0)
        {
            // A pass code that reached the end of the line still needs the V0 code that ends it.
            if (line.RunLength + line.A0 < line.Width)
            {
                if (!line.NeedBits8(1))
                {
                    goto EndOfData;
                }

                if (line.GetBits(1) == 0)
                {
                    goto BadCode;
                }

                line.ClearBits(1);
            }

            if (!line.SetValue(0))
            {
                return Step.Stopped;
            }
        }

        goto LineEnd;

        BadCode:
        line.Unexpected();
        goto LineEnd;

        EndOfData:
        line.PrematureEndOfData();
        return line.CleanupRuns() ? Step.EndOfData : Step.Stopped;

        LineEnd:
        return line.CleanupRuns() ? Step.Done : Step.Stopped;
    }

    // One run of a horizontal-mode pair: its make-up codes, then the terminating code, which sets it.
    private static Run HorizontalRun(ref LineState line, bool black)
    {
        ReadOnlySpan<CcittFaxEntry> table = black ? CcittFaxTables.Black : CcittFaxTables.White;
        int bits = black ? 13 : 12;
        CcittFaxState terminating = black ? CcittFaxState.TermB : CcittFaxState.TermW;
        CcittFaxState makeUp = black ? CcittFaxState.MakeUpB : CcittFaxState.MakeUpW;
        while (true)
        {
            if (!line.NeedBits16(bits))
            {
                return Run.EndOfData;
            }

            CcittFaxEntry entry = table[(int)line.GetBits(bits)];
            line.ClearBits(entry.Width);
            if (entry.State == terminating)
            {
                return line.SetValue(entry.Param) ? Run.Set : Run.Stopped;
            }

            if (entry.State != makeUp && entry.State != CcittFaxState.MakeUp)
            {
                return Run.Bad;
            }

            line.A0 += entry.Param;
            line.RunLength += entry.Param;
        }
    }

    private static byte[] BuildReversed()
    {
        var table = new byte[256];
        for (int i = 0; i < table.Length; i++)
        {
            int b = i;
            b = ((b & 0xF0) >> 4) | ((b & 0x0F) << 4);
            b = ((b & 0xCC) >> 2) | ((b & 0x33) << 2);
            b = ((b & 0xAA) >> 1) | ((b & 0x55) << 1);
            table[i] = (byte)b;
        }

        return table;
    }

    private enum Step : byte
    {
        Done,
        EndOfData,

        // libtiff's decoder returns an error without writing the line.
        Stopped,
    }

    private enum Sync : byte
    {
        Found,
        EndOfData,
        NoEol,
    }

    private enum Run : byte
    {
        Set,
        Bad,
        EndOfData,
        Stopped,
    }

    // DECLARE_STATE and DECLARE_STATE_2D: the bit reader, which takes bytes first bit lowest after reversing them, and
    // the line's runs. Run values, a0 and b1 wrap as libtiff's unsigned and int arithmetic does.
    private ref struct LineState(ReadOnlySpan<byte> data, Span<uint> runs, ReadOnlySpan<uint> reference, int width, int capacity)
    {
        private readonly ReadOnlySpan<byte> _data = data;

        public readonly Span<uint> Runs = runs;

        public readonly ReadOnlySpan<uint> Reference = reference;

        public readonly int Width = width;

        public readonly int Capacity = capacity;

        public int Position;

        public uint Accumulator;

        public int Available;

        public int EolCount;

        public bool WithoutEols;

        public int A0;

        public int RunLength;

        public int RunIndex;

        public int ReferenceIndex;

        public int B1;

        public string? Problem;

        // NeedBits8: when the data has ended inside the bits asked for, the rest read as zeros.
        public bool NeedBits8(int n)
        {
            if (Available < n)
            {
                if (Position >= _data.Length)
                {
                    if (Available == 0)
                    {
                        return false;
                    }

                    Available = n;
                }
                else
                {
                    Accumulator |= (uint)Reversed[_data[Position++]] << Available;
                    Available += 8;
                }
            }

            return true;
        }

        public bool NeedBits16(int n)
        {
            if (Available < n)
            {
                if (Position >= _data.Length)
                {
                    if (Available == 0)
                    {
                        return false;
                    }

                    Available = n;
                }
                else
                {
                    Accumulator |= (uint)Reversed[_data[Position++]] << Available;
                    if ((Available += 8) < n)
                    {
                        if (Position >= _data.Length)
                        {
                            Available = n;
                        }
                        else
                        {
                            Accumulator |= (uint)Reversed[_data[Position++]] << Available;
                            Available += 8;
                        }
                    }
                }
            }

            return true;
        }

        public readonly uint GetBits(int n) => Accumulator & ((1u << n) - 1);

        public void ClearBits(int n)
        {
            Available -= n;
            Accumulator >>= n;
        }

        // SETVALUE.
        public bool SetValue(int x)
        {
            if (RunIndex >= Capacity)
            {
                _ = TooManyRuns();
                return false;
            }

            Runs[RunIndex++] = (uint)(RunLength + x);
            A0 += x;
            RunLength = 0;
            return true;
        }

        // CHECK_b1: b1 moves on to the first change on the line above past a0.
        public bool CheckB1()
        {
            if (RunIndex != 0)
            {
                while (B1 <= A0 && B1 < Width)
                {
                    if (ReferenceIndex + 1 >= Capacity)
                    {
                        _ = TooManyRuns();
                        return false;
                    }

                    B1 += (int)(Reference[ReferenceIndex] + Reference[ReferenceIndex + 1]);
                    ReferenceIndex += 2;
                }
            }

            return true;
        }

        // CLEANUP_RUNS: runs past the end of the line are dropped, and a short line is completed with a white run.
        public bool CleanupRuns()
        {
            if (RunLength != 0 && !SetValue(0))
            {
                return false;
            }

            if (A0 != Width)
            {
                Problem ??=
                    A0 < Width ? $"a premature EOL at {(uint)A0} of {Width} pixels" : $"a line of {(uint)A0} pixels, not {Width}";
                while (A0 > Width && RunIndex > 0)
                {
                    A0 -= (int)Runs[--RunIndex];
                }

                if (A0 < Width)
                {
                    if (A0 < 0)
                    {
                        A0 = 0;
                    }

                    if ((RunIndex & 1) != 0 && !SetValue(0))
                    {
                        return false;
                    }

                    return SetValue(Width - A0);
                }

                if (A0 > Width)
                {
                    return SetValue(Width) && SetValue(0);
                }
            }

            return true;
        }

        // _TIFFFax3fillruns into a zeroed row: each run is cut to what is left of the line, in the array too, where the
        // line below reads it.
        public readonly void Fill(Span<byte> row)
        {
            int end = RunIndex;
            if ((end & 1) != 0)
            {
                Runs[end++] = 0;
            }

            row.Clear();
            uint x = 0;
            uint lastx = (uint)Width;
            for (int i = 0; i < end; i += 2)
            {
                uint run = Runs[i];
                if (x + run > lastx || run > lastx)
                {
                    run = Runs[i] = lastx - x;
                }

                x += run;
                run = Runs[i + 1];
                if (x + run > lastx || run > lastx)
                {
                    run = Runs[i + 1] = lastx - x;
                }

                if (run != 0)
                {
                    SetBlack(row, (int)x, (int)run);
                }

                x += run;
            }
        }

        public void Unexpected() => Problem ??= $"a bad code word at x {(uint)A0}";

        public void Extension() => Problem ??= $"uncompressed data, which is not supported, at x {(uint)A0}";

        public void PrematureEndOfData() => Problem ??= $"the data ends at x {(uint)A0}";

        public Step TooManyRuns()
        {
            Problem ??= $"more than {Capacity} runs in a line";
            return Step.Stopped;
        }

        public Step BeforeReferenceStart()
        {
            Problem ??= "a vertical code before the start of the line above";
            return Step.Stopped;
        }

        private static void SetBlack(Span<byte> row, int x, int count)
        {
            int first = x >> 3;
            int last = (x + count - 1) >> 3;
            int head = 0xFF >> (x & 7);
            int tail = 0xFF << (7 - ((x + count - 1) & 7));
            if (first == last)
            {
                row[first] |= (byte)(head & tail);
                return;
            }

            row[first] |= (byte)head;
            row[(first + 1)..last].Fill(0xFF);
            row[last] |= (byte)tail;
        }
    }
}
