using System;
using System.Collections.Generic;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

/// <summary>
/// Reads <c>.qmm</c> text quests of versions 6 and 7. The layout follows the MIT-licensed reader in
/// roginvs/space-rangers-quest (<c>src/lib/qmreader.ts</c>). A string is an int32 present-flag, then
/// (when non-zero) an int32 UTF-16 code-unit count and the code units.
/// </summary>
public static class QmmReader
{
    internal const uint HeaderV6 = 0x423A35D6u;
    internal const uint HeaderV7 = 0x423A35D7u;

    /// <summary>A version-7 quest resaved to ask players for the old TGE behaviour.</summary>
    internal const uint HeaderV7OldTge = 0x069F6BD7u;

    private const int LocationDetailsBeforeChanges = 4 + 1;
    private const int JumpDetailsAfterLocations = 1 + 4 + 4;
    private const int ParameterFlags = 4 + 4 + 1 + 3 + 1 + 1 + 1;

    public static QmmQuest Read(ReadOnlySpan<byte> data) => Parse(data, null);

    /// <summary>Every text <see cref="Read"/> keeps, with its address and the bytes of its encoded string, in file
    /// order.</summary>
    public static IReadOnlyList<QmmTextSpan> ReadTexts(ReadOnlySpan<byte> data)
    {
        var spans = new List<QmmTextSpan>();
        Parse(data, spans);
        return spans;
    }

    private static QmmQuest Parse(ReadOnlySpan<byte> data, List<QmmTextSpan>? spans)
    {
        var r = new SpanReader(data);
        try
        {
            return ReadQuest(ref r, spans);
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new ResFormatException("qmm", r.Position, "Unexpected end of quest data.");
        }
    }

    private static QmmQuest ReadQuest(ref SpanReader r, List<QmmTextSpan>? spans)
    {
        uint header = r.ReadUInt32LE();
        int version = header switch
        {
            HeaderV6 => 6,
            HeaderV7 or HeaderV7OldTge => 7,
            _ => throw new ResFormatException("qmm", 0, $"Unknown quest header 0x{header:X8}."),
        };
        if (version == 7)
        {
            r.Skip(4 + 4);
            ReadString(ref r);
        }
        r.Skip(5);
        r.Skip(4 * 7);

        int parameterCount = ReadCount(ref r);
        var parameters = new List<QmmParameter>(parameterCount);
        for (int i = 0; i < parameterCount; i++)
            parameters.Add(ReadParameter(ref r, spans, i));

        for (int i = 0; i < 7; i++)
            ReadString(ref r);
        int locationCount = ReadCount(ref r);
        int jumpCount = ReadCount(ref r);
        string successText = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.Success, 0, 0));
        string taskText = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.Task, 0, 0));

        var locations = new List<QmmLocation>(locationCount);
        for (int i = 0; i < locationCount; i++)
            locations.Add(ReadLocation(ref r, spans, i));

        var jumps = new List<QmmJump>(jumpCount);
        for (int i = 0; i < jumpCount; i++)
            jumps.Add(ReadJump(ref r, spans, i));

        if (r.Remaining != 0)
            throw new ResFormatException("qmm", r.Position, $"{r.Remaining} bytes after the last jump.");

        return new QmmQuest(version, taskText, successText, parameters, locations, jumps);
    }

    private static QmmParameter ReadParameter(ref SpanReader r, List<QmmTextSpan>? spans, int ordinal)
    {
        r.Skip(ParameterFlags);
        int rangeCount = ReadCount(ref r);
        r.Skip(1);
        string name = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.ParameterName, ordinal, 0));
        var ranges = new List<QmmRange>(rangeCount);
        for (int i = 0; i < rangeCount; i++)
        {
            int from = r.ReadInt32LE();
            int to = r.ReadInt32LE();
            ranges.Add(
                new QmmRange(from, to, ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.ParameterRange, ordinal, i)))
            );
        }
        string critText = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.ParameterCrit, ordinal, 0));
        ReadString(ref r);
        ReadString(ref r);
        ReadString(ref r);
        ReadString(ref r);
        return new QmmParameter(name, ranges, critText);
    }

    private static QmmLocation ReadLocation(ref SpanReader r, List<QmmTextSpan>? spans, int ordinal)
    {
        r.Skip(4 + 4 + 4);
        int id = r.ReadInt32LE();
        r.Skip(LocationDetailsBeforeChanges);
        var changes = ReadChanges(ref r, spans, QmmTextKind.LocationChangeCrit, ordinal);
        int textCount = ReadCount(ref r);
        var texts = new List<string>(textCount);
        for (int i = 0; i < textCount; i++)
        {
            texts.Add(ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.LocationText, ordinal, i)));
            ReadString(ref r);
            ReadString(ref r);
            ReadString(ref r);
        }
        r.Skip(1);
        ReadString(ref r);
        return new QmmLocation(id, texts, changes);
    }

    private static QmmJump ReadJump(ref SpanReader r, List<QmmTextSpan>? spans, int ordinal)
    {
        r.Skip(8 + 4);
        int id = r.ReadInt32LE();
        int fromLocationId = r.ReadInt32LE();
        int toLocationId = r.ReadInt32LE();
        r.Skip(JumpDetailsAfterLocations);
        int conditionCount = ReadCount(ref r);
        for (int i = 0; i < conditionCount; i++)
        {
            r.Skip(4 + 4 + 4);
            int equalCount = ReadCount(ref r);
            r.Skip(1);
            r.Skip(checked(4 * equalCount));
            int modCount = ReadCount(ref r);
            r.Skip(1);
            r.Skip(checked(4 * modCount));
        }
        var changes = ReadChanges(ref r, spans, QmmTextKind.JumpChangeCrit, ordinal);
        ReadString(ref r);
        string text = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.JumpText, ordinal, 0));
        string description = ReadText(ref r, spans, new QmmTextAddress(QmmTextKind.JumpDescription, ordinal, 0));
        ReadString(ref r);
        ReadString(ref r);
        ReadString(ref r);
        return new QmmJump(id, text, description, changes) { FromLocationId = fromLocationId, ToLocationId = toLocationId };
    }

    private static List<QmmParamChange> ReadChanges(ref SpanReader r, List<QmmTextSpan>? spans, QmmTextKind kind, int ordinal)
    {
        int count = ReadCount(ref r);
        var changes = new List<QmmParamChange>(count);
        for (int i = 0; i < count; i++)
        {
            int parameterNumber = r.ReadInt32LE();
            r.Skip(4 + 1 + 1);
            ReadString(ref r);
            string critText = ReadText(ref r, spans, new QmmTextAddress(kind, ordinal, i));
            ReadString(ref r);
            ReadString(ref r);
            ReadString(ref r);
            changes.Add(new QmmParamChange(parameterNumber, critText));
        }
        return changes;
    }

    private static string ReadText(ref SpanReader r, List<QmmTextSpan>? spans, QmmTextAddress address)
    {
        int start = r.Position;
        string text = ReadString(ref r);
        spans?.Add(new QmmTextSpan(address, start, r.Position - start, text));
        return text;
    }

    private static int ReadCount(ref SpanReader r)
    {
        int count = r.ReadInt32LE();
        if (count < 0 || count > r.Remaining)
            throw new ResFormatException("qmm", r.Position - 4, $"Invalid count {count}.");
        return count;
    }

    private static string ReadString(ref SpanReader r)
    {
        if (r.ReadInt32LE() == 0)
            return string.Empty;
        int length = r.ReadInt32LE();
        if (length < 0 || length > r.Remaining / 2)
            throw new ResFormatException("qmm", r.Position - 4, $"Invalid string length {length}.");
        return Encoding.Unicode.GetString(r.ReadBytes(length * 2));
    }
}
