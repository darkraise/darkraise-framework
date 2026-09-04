using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public static class ScrReader
{
    private const string FormatName = ScrCursor.FormatName;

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
            throw new ResFormatException(
                FormatName,
                0,
                $"Unsupported script version {version}; expected {ScrScript.MinVersion}-{ScrScript.MaxVersion}."
            );
        }

        uint offset = reader.ReadUInt32LE();

        int globalVarCount = reader.ReadInt32LE();
        ScrCursor.EnsureCountFits(globalVarCount, MinElementSize, reader.Remaining, reader.Position, "globalVarCount");
        var globalVars = new List<ScrVar>(globalVarCount);
        for (int i = 0; i < globalVarCount; i++)
        {
            globalVars.Add(ReadVar(span, ref reader));
        }

        string globalCode = ScrCursor.ReadWideString(span, ref reader);

        if (reader.Position != offset)
        {
            throw new ResFormatException(
                FormatName,
                reader.Position,
                $"Local-vars offset mismatch: header declares {offset}, global section ended at {reader.Position}."
            );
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
        string name = ScrCursor.ReadWideString(data, ref reader);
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
                value = ScrCursor.ReadFloat64(ref reader);
                break;
            case ScrVarType.String:
                value = ScrCursor.ReadWideString(data, ref reader);
                break;
            case ScrVarType.Array:
                arrayCount = reader.ReadInt32LE();
                ScrCursor.EnsureCountFits(
                    arrayCount,
                    MinElementSize,
                    reader.Remaining,
                    reader.Position,
                    $"array variable '{name}' element count"
                );
                for (int i = 0; i < arrayCount; i++)
                {
                    string elementName = ScrCursor.ReadWideString(data, ref reader);
                    byte elementType = reader.ReadByte();
                    if (elementName.Length != 0 || elementType != 0)
                    {
                        // Every element across the real corpus is (empty string, 0). The model keeps
                        // only a count, not the pairs themselves, so a non-trivial element here would be
                        // silently dropped and the script quietly corrupted on the eventual rewrite.
                        //
                        // ScrTailScanner.SkipVar does size such elements, because it only advances a
                        // cursor and never has to reproduce them. Here the throw stays: ScrVar has
                        // nowhere to put an element payload, so refusing the file is what keeps the
                        // byte-identical-rewrite guarantee honest.
                        throw new ResFormatException(
                            FormatName,
                            reader.Position,
                            $"Array variable '{name}' element {i} carries unsupported data (name '{elementName}', type {elementType}); refusing to silently discard it."
                        );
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
}
