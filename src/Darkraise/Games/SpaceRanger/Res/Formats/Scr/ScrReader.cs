using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public static class ScrReader
{
    private const string FormatName = "scr";

    /// <summary>Cheapest possible variable or array element: a bare terminator plus a type byte.</summary>
    private const int MinElementSize = 3;

    public static ScrScript Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        ReadOnlySpan<byte> span = data;
        var reader = new SpanReader(span);

        uint version = reader.ReadUInt32LE();
        if (version < ScrScript.MinVersion || version > ScrScript.MaxVersion)
        {
            throw new ResFormatException(FormatName, 0,
                $"Unsupported script version {version}; expected {ScrScript.MinVersion}-{ScrScript.MaxVersion}.");
        }

        uint offset = reader.ReadUInt32LE();

        int globalVarCount = reader.ReadInt32LE();
        EnsureCountFits(globalVarCount, MinElementSize, reader.Remaining, reader.Position, "globalVarCount");
        var globalVars = new List<ScrVar>(globalVarCount);
        for (int i = 0; i < globalVarCount; i++)
        {
            globalVars.Add(ReadVar(span, ref reader));
        }

        string globalCode = ReadWideString(span, ref reader);

        if (reader.Position != offset)
        {
            throw new ResFormatException(FormatName, reader.Position,
                $"Local-vars offset mismatch: header declares {offset}, global section ended at {reader.Position}.");
        }

        byte[] tail = span[reader.Position..].ToArray();

        return new ScrScript
        {
            Version = version,
            GlobalVars = globalVars,
            GlobalCode = globalCode,
            Tail = tail,
        };
    }

    private static ScrVar ReadVar(ReadOnlySpan<byte> data, ref SpanReader reader)
    {
        string name = ReadWideString(data, ref reader);
        var type = (ScrVarType)reader.ReadByte();
        object? value = null;
        int arrayCount = 0;

        switch (type)
        {
            case ScrVarType.Integer:
                value = reader.ReadInt32LE();
                break;
            case ScrVarType.Dword:
                value = reader.ReadUInt32LE();
                break;
            case ScrVarType.Float:
                value = BinaryPrimitives.ReadDoubleLittleEndian(reader.ReadBytes(8));
                break;
            case ScrVarType.String:
                value = ReadWideString(data, ref reader);
                break;
            case ScrVarType.Array:
                arrayCount = reader.ReadInt32LE();
                EnsureCountFits(arrayCount, MinElementSize, reader.Remaining, reader.Position,
                    $"array variable '{name}' element count");
                for (int i = 0; i < arrayCount; i++)
                {
                    string elementName = ReadWideString(data, ref reader);
                    byte elementType = reader.ReadByte();
                    if (elementName.Length != 0 || elementType != 0)
                    {
                        // Every element across the real corpus is (empty string, 0). The model keeps
                        // only a count, not the pairs themselves, so a non-trivial element here would be
                        // silently dropped and the script quietly corrupted on the eventual rewrite.
                        throw new ResFormatException(FormatName, reader.Position,
                            $"Array variable '{name}' element {i} carries unsupported data (name '{elementName}', type {elementType}); refusing to silently discard it.");
                    }
                }
                break;
        }

        return new ScrVar
        {
            Name = name,
            Type = type,
            Value = value,
            ArrayCount = arrayCount,
        };
    }

    /// <summary>
    /// Rejects a count the remaining buffer could not possibly satisfy before it is used to size an
    /// allocation or drive a loop. Untrusted mod content can carry a corrupt count near int.MaxValue;
    /// without this, that count reaches <see cref="List{T}"/>'s constructor or a read loop and fails
    /// as <see cref="OutOfMemoryException"/> or <see cref="ArgumentOutOfRangeException"/> instead of
    /// <see cref="ResFormatException"/> — the type callers actually catch to treat one bad file as
    /// unparseable rather than fatal.
    /// </summary>
    private static void EnsureCountFits(int count, int minElementSize, int remaining, int position, string what)
    {
        if (count < 0 || (long)count * minElementSize > remaining)
        {
            throw new ResFormatException(FormatName, position,
                $"{what} ({count}) is impossible: only {remaining} bytes remain and each element needs at least {minElementSize}.");
        }
    }

    /// <summary>
    /// Scans for the 0x0000 terminator and decodes only that span, rather than the whole buffer:
    /// many real .scr files have an odd total length, and a whole-file UTF-16 decode would turn the
    /// dangling trailing byte into a replacement character before it ever reaches the tail.
    /// </summary>
    private static string ReadWideString(ReadOnlySpan<byte> data, ref SpanReader reader)
    {
        int start = reader.Position;
        int i = start;
        while (i + 1 < data.Length && (data[i] != 0 || data[i + 1] != 0))
        {
            i += 2;
        }
        if (i + 1 >= data.Length)
        {
            throw new ResFormatException(FormatName, start, "Unterminated wide string.");
        }

        string value = Encoding.Unicode.GetString(data[start..i]);
        reader.Seek(i + 2);
        return value;
    }
}
