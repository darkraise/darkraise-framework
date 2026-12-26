// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-sanitize.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Shaping.OpenType;

// A structure's sanitize step at a table position, with or without an argument (a lookup type, a feature tag).
internal delegate bool SanitizeFunc(Sanitizer sanitizer, int position);

internal delegate bool SanitizeFunc<in TArg>(Sanitizer sanitizer, int position, TArg argument);

// hb_sanitize_context_t over one table: every offset, count and array is checked before it is followed, under an
// operation budget. A bad offset is set to zero (neuter) on a private copy of the table, at most MaxEdits times, and the
// table checked again; a table that still fails is dropped (shaping plan D11). Positions are absolute in the table.
internal sealed class Sanitizer
{
    public const int MaxEdits = 32;
    public const int MaxSubtables = 0x4000;
    private const long MaxOperationsCeiling = 0x3FFFFFFF;

    private readonly string _tag;
    private readonly long _operationCap;
    private readonly CancellationToken _cancellationToken;
    private ReadOnlyMemory<byte> _data;
    private byte[]? _writable;
    private long _maxOperations;
    private int _subtables;
    private int _steps;

    private Sanitizer(ReadOnlyMemory<byte> data, string tag, long operationCap, CancellationToken cancellationToken)
    {
        _data = data;
        _tag = tag;
        _operationCap = Math.Min(operationCap, MaxOperationsCeiling);
        _cancellationToken = cancellationToken;
    }

    public int Length => _data.Length;

    // The table as it stands, for a check that reads a structure already sanitized (SingleSubst's coverage population).
    public TableReader Reader => new(_data, _tag);

    // The offsets a writable pass set to Null in a table that was kept.
    public int Repairs { get; private set; }

    public int EditCount { get; private set; }

    public bool Writable => _writable is not null;

    // HB_SANITIZE_MAX_OPS: the operations left; check_range spends the bytes it checks.
    public long OperationsLeft => _maxOperations;

    // sanitize_blob: checks the table, retries on a writable copy when a check asked to neuter an offset, and checks an
    // edited table once more, which must need no further edit. Returns the table to use, or null when it is dropped.
    public static ReadOnlyMemory<byte>? Run(
        ReadOnlyMemory<byte> data,
        string tag,
        long operationCap,
        SanitizeFunc root,
        out int repairs,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sanitizer = new Sanitizer(data, tag, operationCap, cancellationToken);
        repairs = 0;
        while (true)
        {
            sanitizer.StartProcessing();
            bool sane = root(sanitizer, 0);
            if (sane)
            {
                repairs = sanitizer.EditCount;
                if (sanitizer.EditCount != 0)
                {
                    // Sanitize again to ensure no toe-stepping.
                    sanitizer.EditCount = 0;
                    sane = root(sanitizer, 0);
                    if (sanitizer.EditCount != 0)
                    {
                        sane = false;
                    }
                }
            }
            else if (sanitizer.EditCount != 0 && sanitizer._writable is null)
            {
                sanitizer._writable = AllocationHook.Allocate<byte>(data.Length);
                data.Span.CopyTo(sanitizer._writable);
                sanitizer._data = sanitizer._writable;
                continue;
            }

            // A bare null would convert through byte[] to an empty table, and the caller would miss the drop.
            return sane ? sanitizer._data : (ReadOnlyMemory<byte>?)null;
        }
    }

    // The apply context's checker: the sanitized table, read-only (a check that would neuter fails), its budget started.
    public static Sanitizer ForApply(
        ReadOnlyMemory<byte> data,
        string tag,
        long operationCap,
        CancellationToken cancellationToken
    )
    {
        var sanitizer = new Sanitizer(data, tag, operationCap, cancellationToken);
        sanitizer.StartProcessing();
        return sanitizer;
    }

    public ushort UInt16(int position) => BinaryPrimitives.ReadUInt16BigEndian(_data.Span.Slice(position, 2));

    public short Int16(int position) => BinaryPrimitives.ReadInt16BigEndian(_data.Span.Slice(position, 2));

    public int UInt24(int position)
    {
        ReadOnlySpan<byte> span = _data.Span.Slice(position, 3);
        return (span[0] << 16) | (span[1] << 8) | span[2];
    }

    public uint UInt32(int position) => BinaryPrimitives.ReadUInt32BigEndian(_data.Span.Slice(position, 4));

    public byte UInt8(int position) => _data.Span[position];

    // check_struct on a 64-bit build: check_point at the end of the structure's fixed part, which spends nothing.
    public bool CheckStruct(long position, int minSize) => CheckPoint(position + minSize);

    public bool CheckPoint(long position)
    {
        Step();
        return position >= 0 && position <= Length;
    }

    public bool CheckRange(long position, long length)
    {
        Step();
        bool ok = position >= 0 && position <= Length && Length - position >= length;
        if (!ok)
        {
            return false;
        }

        _maxOperations -= length;
        return _maxOperations > 0;
    }

    // check_array: the product must fit the 32 bits HarfBuzz multiplies in.
    public bool CheckArray(long position, long count, int itemSize)
    {
        long bytes = count * itemSize;
        return bytes <= uint.MaxValue && CheckRange(position, bytes);
    }

    public bool CheckOps(long count)
    {
        if (_maxOperations < 0 || count >= _maxOperations)
        {
            _maxOperations = -1;
            return false;
        }

        _maxOperations -= count;
        return true;
    }

    public bool VisitSubtables(int count)
    {
        _subtables += count;
        return _subtables < MaxSubtables;
    }

    // ArrayOf<T, HBUINT16>::sanitize_shallow: the 16-bit count and the items.
    public bool CheckArray16(int position, int itemSize) =>
        CheckStruct(position, 2) && CheckArray(position + 2, UInt16(position), itemSize);

    // OffsetTo<T, HBUINT16>::sanitize: a Null offset is fine; a target that fails is neutered when the table may be edited.
    public bool Offset16(int field, int @base, SanitizeFunc target)
    {
        if (!CheckStruct(field, 2))
        {
            return false;
        }

        int offset = UInt16(field);
        return offset == 0 || target(this, @base + offset) || Neuter(field, 2);
    }

    public bool Offset16<TArg>(int field, int @base, SanitizeFunc<TArg> target, TArg argument)
    {
        if (!CheckStruct(field, 2))
        {
            return false;
        }

        int offset = UInt16(field);
        return offset == 0 || target(this, @base + offset, argument) || Neuter(field, 2);
    }

    public bool Offset24(int field, int @base, SanitizeFunc target)
    {
        if (!CheckStruct(field, 3))
        {
            return false;
        }

        int offset = UInt24(field);
        return offset == 0 || target(this, @base + offset) || Neuter(field, 3);
    }

    public bool Offset32(int field, int @base, SanitizeFunc target)
    {
        if (!CheckStruct(field, 4))
        {
            return false;
        }

        uint offset = UInt32(field);
        if (offset == 0)
        {
            return true;
        }

        long position = (long)@base + offset;
        return (position <= int.MaxValue && target(this, (int)position)) || Neuter(field, 4);
    }

    // Array16OfOffset16To<T>::sanitize: the array, then each offset from base.
    public bool Offset16Array(int position, int @base, SanitizeFunc target)
    {
        if (!CheckArray16(position, 2))
        {
            return false;
        }

        int count = UInt16(position);
        for (int i = 0; i < count; i++)
        {
            if (!Offset16(position + 2 + (2 * i), @base, target))
            {
                return false;
            }
        }

        return true;
    }

    public bool Offset16Array<TArg>(int position, int @base, SanitizeFunc<TArg> target, TArg argument)
    {
        if (!CheckArray16(position, 2))
        {
            return false;
        }

        int count = UInt16(position);
        for (int i = 0; i < count; i++)
        {
            if (!Offset16(position + 2 + (2 * i), @base, target, argument))
            {
                return false;
            }
        }

        return true;
    }

    // may_edit and try_set: every request counts toward MaxEdits; only a writable copy is changed.
    public bool TrySet16(int field, int value)
    {
        if (!MayEdit())
        {
            return false;
        }

        BinaryPrimitives.WriteUInt16BigEndian(_writable!.AsSpan(field, 2), (ushort)value);
        return true;
    }

    private bool Neuter(int field, int size)
    {
        if (!MayEdit())
        {
            return false;
        }

        _writable!.AsSpan(field, size).Clear();
        return true;
    }

    private bool MayEdit()
    {
        if (EditCount >= MaxEdits)
        {
            return false;
        }

        EditCount++;
        return _writable is not null;
    }

    private void StartProcessing()
    {
        // ShapingLimits.SanitizeCap gives HarfBuzz's length times 64 with its floor; the ceiling is HarfBuzz's too.
        _maxOperations = _operationCap;
        EditCount = 0;
    }

    private void Step()
    {
        if ((++_steps & 4095) == 0)
        {
            _cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
