using System;
using System.Buffers.Binary;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

/// <summary>
/// Growable sink for the bytes of a compiled .scr tail, for callers that build one field at a time
/// and cannot size the buffer up front.
///
/// The widths here are the ones <see cref="ScrTailScanner"/> consumes, which is the only description
/// of the format verified against the corpus: a boolean is one byte and a single-precision field is
/// four. The 2004 reference documentation covers an older file version and disagrees in places, and
/// a width that is wrong by even one byte desynchronises every field written after it.
///
/// Public, unlike <see cref="ScrVarIo"/>, because the headless suites that exercise it live in the
/// modder assembly and the framework grants InternalsVisibleTo only to Darkraise.Tests.
/// </summary>
public sealed class ScrTailBuilder
{
    private byte[] _buffer = new byte[256];
    private int _length;

    /// <summary>Bytes written so far, which is also the offset the next write lands at — the
    /// positions a caller has to record while assembling a tail.</summary>
    public int Length => _length;

    public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Advance(4), value);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Advance(4), value);

    public void WriteBoolean(bool value) => Advance(1)[0] = value ? (byte)1 : (byte)0;

    public void WriteSingle(float value) => BinaryPrimitives.WriteSingleLittleEndian(Advance(4), value);

    public void WriteWideString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var writer = new SpanWriter(Advance(ScrVarIo.MeasureWideString(value)));
        ScrVarIo.WriteWideString(ref writer, value);
    }

    /// <summary>Writes a whole variable record. A <see cref="ScrVarType.Float"/> payload here is an
    /// 8-byte double, not the four bytes <see cref="WriteSingle"/> emits: a record's strength or
    /// war_weight field really is single-precision while a variable's really is double, and the two
    /// must not be unified.</summary>
    public void WriteVar(ScrVar variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        var writer = new SpanWriter(Advance(ScrVarIo.Measure(variable)));
        ScrVarIo.Write(ref writer, variable);
    }

    public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();

    private Span<byte> Advance(int count)
    {
        EnsureCapacity(_length + count);
        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _buffer.Length)
        {
            return;
        }

        int capacity = _buffer.Length;
        while (capacity < required)
        {
            capacity *= 2;
        }

        Array.Resize(ref _buffer, capacity);
    }
}
