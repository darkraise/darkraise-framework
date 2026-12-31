using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>
/// The model of PPMd, variant H, which 7z and RAR 3 use, after <c>Ppmd7.c</c> of the LZMA SDK (public domain; Igor
/// Pavlov, from Dmitry Shkarin's PPMd). Contexts, states and free blocks live in one array and name each other by place.
/// </summary>
/// <remarks>
/// A context is twelve bytes: the number of its states, the sum of their frequencies, the place of the states and that of
/// the shorter context; one with a single state holds it from its third byte on. A state is six bytes: symbol, frequency
/// and the place of its successor.
/// </remarks>
internal sealed class Ppmd7Model
{
    internal const int MinOrder = 2;
    internal const int MaxOrder = 64;
    internal const uint MinMemory = 1 << 11;

    private const int UnitSize = 12;
    private const int StateSize = 6;
    private const int MaxFrequency = 124;
    private const int Indexes = 38;
    private const int PeriodBits = 7;
    private const int BinScale = 1 << 14;

    private static readonly ushort[] s_escapes = [0x3CDD, 0x1F3F, 0x59BF, 0x48F3, 0x64A1, 0x5ABC, 0x6632, 0x6051];
    private static readonly byte[] s_expandedEscapes = [25, 14, 9, 7, 5, 5, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2];

    private byte[] _memory = [];
    private int _start;
    private int _size;
    private readonly byte[] _indexToUnits = new byte[Indexes];
    private readonly byte[] _unitsToIndex = new byte[128];
    private readonly byte[] _statesToIndex = new byte[256];
    private readonly byte[] _statesToBinary = new byte[256];
    private readonly int[] _free = new int[Indexes];
    private readonly ushort[] _binary = new ushort[128 * 64];
    private readonly See[] _see = new See[(25 * 16) + 1];
    private readonly bool[] _isMasked = new bool[256];
    private readonly int[] _open = new int[256];

    private int _order;
    private int _minContext;
    private int _maxContext;
    private int _found;
    private int _orderFall;
    private int _initialEscape;
    private int _previousSuccess;
    private int _highBits;
    private int _runLength;
    private int _initialRun;
    private int _text;
    private int _unitsStart;
    private int _lowUnit;
    private int _highUnit;
    private int _glueCount;

    internal Ppmd7Model(uint memory)
    {
        Resize(memory, memory);
        int units = 0;
        for (int i = 0; i < Indexes; i++)
        {
            for (int step = i >= 12 ? 4 : (i >> 2) + 1; step > 0; step--)
                _unitsToIndex[units++] = (byte)i;
            _indexToUnits[i] = (byte)units;
        }

        _statesToBinary[1] = 2;
        _statesToBinary.AsSpan(2, 9).Fill(4);
        _statesToBinary.AsSpan(11).Fill(6);
        for (int i = 0; i < 3; i++)
            _statesToIndex[i] = (byte)i;
        for (int i = 3, value = 3, left = 1; i < 256; i++)
        {
            _statesToIndex[i] = (byte)value;
            if (--left == 0)
                left = ++value - 2;
        }
    }

    /// <summary>Changes the memory; the model has to be started again.</summary>
    /// <param name="memory">How much of it there is.</param>
    /// <param name="max">How much may be taken, so that more is there for the next time.</param>
    internal void Resize(uint memory, long max)
    {
        int start = 4 - ((int)memory & 3);
        long needed = (long)start + memory + UnitSize;
        if (needed > _memory.Length)
        {
            // Data that asks for a little more each time gets much more at once.
            long size = Math.Max(needed, Math.Min(_memory.Length * 2L, Math.Min(max, 1L << 28)));
            // The old memory goes first, and nothing is left of it when the new one cannot be had.
            (_memory, _size) = ([], 0);
            _memory = new byte[size];
        }

        (_size, _start) = ((int)memory, start);
    }

    internal int Size => _size;

    internal void Start(int order)
    {
        _order = order;
        Restart();
        _see[^1] = new See { Shift = PeriodBits, Count = 64 };
    }

    /// <summary>Decodes a byte; -1 is the mark for the end of the data.</summary>
    internal int Decode(PpmdRange range)
    {
        int states = States(_minContext);
        if (states != 1)
        {
            int state = Stats(_minContext),
                total = Total(_minContext);
            uint count = range.Threshold((uint)total);
            uint sum = Frequency(state);
            if (count < sum)
            {
                range.Decode(0, sum);
                _found = state;
                byte symbol = Symbol(state);
                _previousSuccess = 2 * sum > total ? 1 : 0;
                _runLength += _previousSuccess;
                SetTotal(_minContext, total + 4);
                SetFrequency(state, sum + 4);
                if (sum + 4 > MaxFrequency)
                    Rescale();
                NextContext();
                return symbol;
            }

            _previousSuccess = 0;
            for (int i = states - 1; i > 0; i--)
            {
                state += StateSize;
                uint frequency = Frequency(state);
                sum += frequency;
                if (sum <= count)
                    continue;
                range.Decode(sum - frequency, frequency);
                byte symbol = Symbol(state);
                _found = state;
                SetFrequency(state, frequency + 4);
                SetTotal(_minContext, total + 4);
                if (frequency + 4 > Frequency(state - StateSize))
                {
                    Swap(state, state - StateSize);
                    _found = state - StateSize;
                    if (frequency + 4 > MaxFrequency)
                        Rescale();
                }

                NextContext();
                return symbol;
            }

            if (count >= total)
                throw Damaged();
            _highBits = HighBit(Symbol(_found));
            range.Decode(sum, (uint)total - sum);
            Array.Clear(_isMasked);
            for (int i = states; i > 0; i--, state -= StateSize)
                _isMasked[Symbol(state)] = true;
        }
        else
        {
            int state = OnlyState(_minContext);
            _highBits = HighBit(Symbol(_found));
            ref ushort probability = ref _binary[
                ((int)(Frequency(state) - 1) * 64)
                    + _previousSuccess
                    + _statesToBinary[States(Suffix(_minContext)) - 1]
                    + _highBits
                    + (2 * HighBit(Symbol(state)))
                    + ((_runLength >> 26) & 0x20)
            ];
            int mean = (probability + 32) >> PeriodBits;
            if (range.DecodeBit(probability) == 0)
            {
                probability = (ushort)(probability + 128 - mean);
                _found = state;
                byte symbol = Symbol(state);
                uint frequency = Frequency(state);
                SetFrequency(state, frequency + (frequency < 128 ? 1u : 0));
                _previousSuccess = 1;
                _runLength++;
                NextContext();
                return symbol;
            }

            probability = (ushort)(probability - mean);
            _initialEscape = s_expandedEscapes[probability >> 10];
            Array.Clear(_isMasked);
            _isMasked[Symbol(state)] = true;
            _previousSuccess = 0;
        }

        return DecodeEscaped(range);
    }

    private int DecodeEscaped(PpmdRange range)
    {
        while (true)
        {
            int masked = States(_minContext);
            do
            {
                _orderFall++;
                _minContext = Suffix(_minContext);
                if (_minContext == 0)
                    return -1;
            } while (States(_minContext) == masked);

            int state = Stats(_minContext),
                open = States(_minContext) - masked;
            uint sum = 0;
            for (int i = 0; i < open; state += StateSize)
            {
                if (_isMasked[Symbol(state)])
                    continue;
                sum += Frequency(state);
                _open[i++] = state;
            }

            ref See see = ref SeeFor(masked, out uint escape);
            uint total = escape + sum,
                count = range.Threshold(total);
            if (count < sum)
            {
                int i = 0;
                uint upTo = Frequency(_open[0]);
                while (upTo <= count)
                    upTo += Frequency(_open[++i]);
                state = _open[i];
                uint frequency = Frequency(state);
                range.Decode(upTo - frequency, frequency);
                if (see.Shift < PeriodBits && --see.Count == 0)
                {
                    see.Sum <<= 1;
                    see.Count = (byte)(3 << see.Shift++);
                }

                _found = state;
                byte symbol = Symbol(state);
                SetTotal(_minContext, Total(_minContext) + 4);
                SetFrequency(state, frequency + 4);
                if (frequency + 4 > MaxFrequency)
                    Rescale();
                _runLength = _initialRun;
                Update();
                return symbol;
            }

            if (count >= total)
                throw Damaged();
            range.Decode(sum, total - sum);
            see.Sum = (ushort)(see.Sum + total);
            for (int i = 0; i < open; i++)
                _isMasked[Symbol(_open[i])] = true;
        }
    }

    private ref See SeeFor(int masked, out uint escape)
    {
        int states = States(_minContext),
            open = states - masked;
        if (states == 256)
        {
            escape = 1;
            return ref _see[^1];
        }

        int total = Total(_minContext);
        ref See see = ref _see[
            (_statesToIndex[open - 1] * 16)
                + (open < States(Suffix(_minContext)) - states ? 1 : 0)
                + (total < 11 * states ? 2 : 0)
                + (masked > open ? 4 : 0)
                + _highBits
        ];
        int mean = see.Sum >> see.Shift;
        see.Sum = (ushort)(see.Sum - mean);
        escape = (uint)Math.Max(mean, 1);
        return ref see;
    }

    private static int HighBit(byte symbol) => symbol >= 0x40 ? 8 : 0;

    private static MalformedFileException Damaged() => new("The PPMd data is damaged.");

    // Contexts and states.

    private int Get16(int at) => Unsafe.ReadUnaligned<ushort>(ref At(at));

    private int Get32(int at) => Unsafe.ReadUnaligned<int>(ref At(at));

    private void Set16(int at, int value) => Unsafe.WriteUnaligned(ref At(at), (ushort)value);

    private void Set32(int at, int value) => Unsafe.WriteUnaligned(ref At(at), value);

    private ref byte At(int at)
    {
        if (at < 0 || at > _memory.Length - sizeof(int))
            throw Damaged();
        return ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_memory), at);
    }

    private int States(int context) => Get16(context);

    private int Total(int context) => Get16(context + 2);

    private void SetTotal(int context, int value) => Set16(context + 2, value);

    private int Stats(int context) => Get32(context + 4);

    private int Suffix(int context) => Get32(context + 8);

    private static int OnlyState(int context) => context + 2;

    private byte Symbol(int state) => _memory[state];

    private uint Frequency(int state) => _memory[state + 1];

    private void SetFrequency(int state, uint value) => _memory[state + 1] = (byte)value;

    private int Successor(int state) => Get32(state + 2);

    private void SetSuccessor(int state, int value) => Set32(state + 2, value);

    private void CopyState(int from, int to) => _memory.AsSpan(from, StateSize).CopyTo(_memory.AsSpan(to));

    private void Swap(int one, int other)
    {
        Span<byte> held = stackalloc byte[StateSize];
        _memory.AsSpan(one, StateSize).CopyTo(held);
        CopyState(other, one);
        held.CopyTo(_memory.AsSpan(other));
    }

    // Moves a state in front of those between it and a place.
    private void Lift(int state, int to)
    {
        Span<byte> held = stackalloc byte[StateSize];
        _memory.AsSpan(state, StateSize).CopyTo(held);
        _memory.AsSpan(to, state - to).CopyTo(_memory.AsSpan(to + StateSize));
        held.CopyTo(_memory.AsSpan(to));
    }

    // The blocks of memory.

    private void Release(int block, int index)
    {
        Set32(block, _free[index]);
        _free[index] = block;
    }

    private int Reuse(int index)
    {
        int block = _free[index];
        _free[index] = Get32(block);
        return block;
    }

    private void Split(int block, int oldIndex, int newIndex) =>
        ReleaseUnits(block + (_indexToUnits[newIndex] * UnitSize), _indexToUnits[oldIndex] - _indexToUnits[newIndex]);

    // A block of a size that no list holds becomes two.
    private void ReleaseUnits(int block, int units)
    {
        int index = _unitsToIndex[units - 1];
        if (_indexToUnits[index] != units)
        {
            int first = _indexToUnits[--index];
            Release(block + (first * UnitSize), units - first - 1);
        }

        Release(block, index);
    }

    // A free block while the blocks are joined: a mark of two bytes, its units, the next and the previous one.
    private void Glue()
    {
        int head = _start + _size,
            next = head;
        _glueCount = 255;
        for (int i = 0; i < Indexes; i++)
        {
            int block = _free[i];
            _free[i] = 0;
            while (block != 0)
            {
                int following = Get32(block);
                Set32(block + 4, next);
                Set32(next + 8, block);
                next = block;
                Set16(block, 0);
                Set16(block + 2, _indexToUnits[i]);
                block = following;
            }
        }

        Set16(head, 1);
        Set32(head + 4, next);
        Set32(next + 8, head);
        if (_lowUnit != _highUnit)
            Set16(_lowUnit, 1);

        while (next != head)
        {
            int units = Get16(next + 2);
            while (true)
            {
                int behind = next + (units * UnitSize);
                units += Get16(behind + 2);
                if (Get16(behind) != 0 || units >= 0x10000)
                    break;
                Set32(Get32(behind + 8) + 4, Get32(behind + 4));
                Set32(Get32(behind + 4) + 8, Get32(behind + 8));
                Set16(next + 2, units);
            }

            next = Get32(next + 4);
        }

        for (int block = Get32(head + 4); block != head; )
        {
            int following = Get32(block + 4),
                units = Get16(block + 2);
            for (; units > 128; units -= 128, block += 128 * UnitSize)
                Release(block, Indexes - 1);
            ReleaseUnits(block, units);
            block = following;
        }
    }

    private int AllocateRare(int index)
    {
        if (_glueCount == 0)
        {
            Glue();
            if (_free[index] != 0)
                return Reuse(index);
        }

        int found = index;
        do
        {
            if (++found == Indexes)
            {
                int size = _indexToUnits[index] * UnitSize;
                _glueCount--;
                return _unitsStart - _text > size ? _unitsStart -= size : 0;
            }
        } while (_free[found] == 0);

        int block = Reuse(found);
        Split(block, found, index);
        return block;
    }

    private int Allocate(int index)
    {
        if (_free[index] != 0)
            return Reuse(index);
        int size = _indexToUnits[index] * UnitSize;
        if (size > _highUnit - _lowUnit)
            return AllocateRare(index);
        int block = _lowUnit;
        _lowUnit += size;
        return block;
    }

    private int AllocateContext()
    {
        if (_highUnit != _lowUnit)
            return _highUnit -= UnitSize;
        return _free[0] != 0 ? Reuse(0) : AllocateRare(0);
    }

    private int Shrink(int block, int oldUnits, int newUnits)
    {
        int from = _unitsToIndex[oldUnits - 1],
            to = _unitsToIndex[newUnits - 1];
        if (from == to)
            return block;
        if (_free[to] == 0)
        {
            Split(block, from, to);
            return block;
        }

        int target = Reuse(to);
        _memory.AsSpan(block, newUnits * UnitSize).CopyTo(_memory.AsSpan(target));
        Release(block, from);
        return target;
    }

    // The model.

    private void Restart()
    {
        Array.Clear(_free);
        _text = _start;
        _highUnit = _text + _size;
        _lowUnit = _unitsStart = _highUnit - (_size / 8 / UnitSize * 7 * UnitSize);
        _glueCount = 0;
        _orderFall = _order;
        _runLength = _initialRun = -Math.Min(_order, 12) - 1;
        _previousSuccess = 0;
        _highUnit -= UnitSize;
        _minContext = _maxContext = _highUnit;
        Set16(_minContext, 256);
        SetTotal(_minContext, 256 + 1);
        Set32(_minContext + 4, _lowUnit);
        Set32(_minContext + 8, 0);
        _found = _lowUnit;
        _lowUnit += 256 / 2 * UnitSize;
        for (int i = 0; i < 256; i++)
        {
            int state = _found + (i * StateSize);
            _memory[state] = (byte)i;
            _memory[state + 1] = 1;
            SetSuccessor(state, 0);
        }

        for (int i = 0; i < 128; i++)
        {
            for (int k = 0; k < 64; k++)
                _binary[(i * 64) + k] = (ushort)(BinScale - (s_escapes[k & 7] / (i + 2)));
        }

        for (int i = 0; i < 25; i++)
        {
            See see = new()
            {
                Sum = (ushort)(((5 * i) + 10) << (PeriodBits - 4)),
                Shift = PeriodBits - 4,
                Count = 4,
            };
            _see.AsSpan(i * 16, 16).Fill(see);
        }
    }

    private int CreateSuccessors(bool skip)
    {
        Span<int> states = stackalloc int[MaxOrder];
        int count = 0,
            context = _minContext,
            branch = Successor(_found);
        byte symbol = Symbol(_found);
        if (!skip)
            states[count++] = _found;
        while (Suffix(context) != 0)
        {
            context = Suffix(context);
            int state = Find(context, symbol),
                successor = Successor(state);
            if (successor != branch)
            {
                context = successor;
                if (count == 0)
                    return context;
                break;
            }

            states[count++] = state;
        }

        byte next = _memory[branch];
        uint frequency;
        if (States(context) == 1)
        {
            frequency = Frequency(OnlyState(context));
        }
        else
        {
            uint own = Frequency(Find(context, next)) - 1;
            uint rest = (uint)(Total(context) - States(context)) - own;
            frequency = 1 + (2 * own <= rest ? (5 * own > rest ? 1u : 0) : ((2 * own) + (3 * rest) - 1) / (2 * rest));
        }

        while (count > 0)
        {
            int child = AllocateContext();
            if (child == 0)
                return 0;
            Set16(child, 1);
            int state = OnlyState(child);
            _memory[state] = next;
            _memory[state + 1] = (byte)frequency;
            SetSuccessor(state, branch + 1);
            Set32(child + 8, context);
            SetSuccessor(states[--count], child);
            context = child;
        }

        return context;
    }

    private int Find(int context, byte symbol)
    {
        if (States(context) == 1)
            return OnlyState(context);
        int state = Stats(context);
        while (Symbol(state) != symbol)
            state += StateSize;
        return state;
    }

    private void Update()
    {
        byte symbol = Symbol(_found);
        uint foundFrequency = Frequency(_found);
        if (foundFrequency < MaxFrequency / 4 && Suffix(_minContext) != 0)
            RaiseInSuffix(Suffix(_minContext), symbol);

        if (_orderFall == 0)
        {
            _minContext = _maxContext = CreateSuccessors(skip: true);
            if (_minContext == 0)
                Restart();
            else
                SetSuccessor(_found, _minContext);
            return;
        }

        int foundSuccessor = Successor(_found);
        _memory[_text++] = symbol;
        int successor = _text;
        if (_text >= _unitsStart)
        {
            Restart();
            return;
        }

        if (foundSuccessor != 0)
        {
            if (foundSuccessor <= successor)
            {
                foundSuccessor = CreateSuccessors(skip: false);
                if (foundSuccessor == 0)
                {
                    Restart();
                    return;
                }
            }

            if (--_orderFall == 0)
            {
                successor = foundSuccessor;
                _text -= _maxContext != _minContext ? 1 : 0;
            }
        }
        else
        {
            SetSuccessor(_found, successor);
            foundSuccessor = _minContext;
        }

        int minStates = States(_minContext);
        uint rest = (uint)(Total(_minContext) - minStates) - (foundFrequency - 1);
        for (int context = _maxContext; context != _minContext; context = Suffix(context))
        {
            if (!AddState(context, symbol, foundFrequency, successor, minStates, rest))
            {
                Restart();
                return;
            }
        }

        _maxContext = _minContext = foundSuccessor;
    }

    private void RaiseInSuffix(int context, byte symbol)
    {
        int state = Find(context, symbol);
        uint frequency = Frequency(state);
        if (States(context) == 1)
        {
            if (frequency < 32)
                SetFrequency(state, frequency + 1);
            return;
        }

        if (state != Stats(context) && frequency >= Frequency(state - StateSize))
        {
            Swap(state, state - StateSize);
            state -= StateSize;
        }

        if (frequency < MaxFrequency - 9)
        {
            SetFrequency(state, frequency + 2);
            SetTotal(context, Total(context) + 2);
        }
    }

    private bool AddState(int context, byte symbol, uint foundFrequency, int successor, int minStates, uint rest)
    {
        int states = States(context);
        if (states != 1)
        {
            if ((states & 1) == 0 && !Grow(context, states >> 1))
                return false;
            int total = Total(context);
            SetTotal(
                context,
                total + (2 * states < minStates ? 1 : 0) + (4 * states <= minStates && total <= 8 * states ? 2 : 0)
            );
        }
        else
        {
            int only = Allocate(0);
            if (only == 0)
                return false;
            CopyState(OnlyState(context), only);
            Set32(context + 4, only);
            uint own = Frequency(only);
            own = own < (MaxFrequency / 4) - 1 ? own * 2 : MaxFrequency - 4;
            SetFrequency(only, own);
            SetTotal(context, (int)own + _initialEscape + (minStates > 3 ? 1 : 0));
        }

        uint sum = (uint)Total(context),
            frequency = 2 * foundFrequency * (sum + 6),
            scale = rest + sum;
        if (frequency < 6 * scale)
        {
            frequency = 1u + (frequency > scale ? 1u : 0) + (frequency >= 4 * scale ? 1u : 0);
            SetTotal(context, (int)sum + 3);
        }
        else
        {
            frequency =
                4u + (frequency >= 9 * scale ? 1u : 0) + (frequency >= 12 * scale ? 1u : 0) + (frequency >= 15 * scale ? 1u : 0);
            SetTotal(context, (int)(sum + frequency));
        }

        int state = Stats(context) + (states * StateSize);
        _memory[state] = symbol;
        SetFrequency(state, frequency);
        SetSuccessor(state, successor);
        Set16(context, states + 1);
        return true;
    }

    private bool Grow(int context, int units)
    {
        int index = _unitsToIndex[units - 1];
        if (index == _unitsToIndex[units])
            return true;
        int block = Allocate(index + 1);
        if (block == 0)
            return false;
        int old = Stats(context);
        _memory.AsSpan(old, units * UnitSize).CopyTo(_memory.AsSpan(block));
        Release(old, index);
        Set32(context + 4, block);
        return true;
    }

    private void Rescale()
    {
        int stats = Stats(_minContext),
            states = States(_minContext);
        Lift(_found, stats);
        int state = stats;
        uint escape = (uint)Total(_minContext) - Frequency(state),
            adder = _orderFall != 0 ? 1u : 0,
            own = (Frequency(state) + 4 + adder) >> 1,
            sum = own;
        SetFrequency(state, own);
        for (int i = states - 1; i > 0; i--)
        {
            state += StateSize;
            escape -= Frequency(state);
            own = (Frequency(state) + adder) >> 1;
            SetFrequency(state, own);
            sum += own;
            if (own <= Frequency(state - StateSize))
                continue;
            int to = state - StateSize;
            while (to != stats && own > Frequency(to - StateSize))
                to -= StateSize;
            Lift(state, to);
        }

        if (Frequency(state) == 0)
        {
            int gone = 0;
            for (; Frequency(state) == 0; state -= StateSize)
                gone++;
            escape += (uint)gone;
            int left = states - gone;
            Set16(_minContext, left);
            int oldUnits = (states + 1) >> 1;
            if (left == 1)
            {
                uint frequency = Frequency(stats);
                do
                {
                    frequency -= frequency >> 1;
                    escape >>= 1;
                } while (escape > 1);
                _found = OnlyState(_minContext);
                CopyState(stats, _found);
                SetFrequency(_found, frequency);
                Release(stats, _unitsToIndex[oldUnits - 1]);
                return;
            }

            int newUnits = (left + 1) >> 1;
            if (oldUnits != newUnits)
                Set32(_minContext + 4, Shrink(stats, oldUnits, newUnits));
        }

        SetTotal(_minContext, (int)(sum + escape - (escape >> 1)));
        _found = Stats(_minContext);
    }

    private void NextContext()
    {
        int context = Successor(_found);
        if (_orderFall == 0 && context > _text)
            _minContext = _maxContext = context;
        else
            Update();
    }

    private struct See
    {
        internal ushort Sum;
        internal byte Shift;
        internal byte Count;
    }
}

/// <summary>The range decoder of PPMd, in the form of 7z or in that of RAR.</summary>
internal sealed class PpmdRange(ByteFeed feed, bool isRar)
{
    private const uint Top = 1 << 24;

    private readonly uint _bottom = isRar ? 0x8000u : 0;
    private uint _low;
    private uint _range;
    private uint _code;

    internal void Start()
    {
        if (!isRar && feed.Next() != 0)
            throw new MalformedFileException("The PPMd data does not start as it must.");
        _low = 0;
        _range = uint.MaxValue;
        _code = 0;
        for (int i = 0; i < 4; i++)
            _code = (_code << 8) | feed.Next();
    }

    internal uint Threshold(uint total)
    {
        // Damaged data can leave a range that has no place for all symbols.
        if (total == 0 || _range < total)
            throw new MalformedFileException("The PPMd data is damaged.");
        return (_code - _low) / (_range /= total);
    }

    internal void Decode(uint start, uint size)
    {
        if (isRar)
            _low += start * _range;
        else
            _code -= start * _range;
        _range *= size;
        Normalize();
    }

    internal int DecodeBit(uint zero)
    {
        if (isRar)
        {
            if (Threshold(1 << 14) < zero)
            {
                Decode(0, zero);
                return 0;
            }

            Decode(zero, (1 << 14) - zero);
            return 1;
        }

        uint bound = (_range >> 14) * zero;
        int bit = _code < bound ? 0 : 1;
        if (bit == 0)
        {
            _range = bound;
        }
        else
        {
            _code -= bound;
            _range -= bound;
        }

        Normalize();
        return bit;
    }

    private void Normalize()
    {
        while (true)
        {
            if ((_low ^ (_low + _range)) >= Top)
            {
                if (_range >= _bottom)
                    return;
                _range = (0 - _low) & (_bottom - 1);
            }

            _code = (_code << 8) | feed.Next();
            _range <<= 8;
            _low <<= 8;
        }
    }
}
