using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Quests.Io;

/// <summary>
/// Reads every field of a <c>.qmm</c> quest of versions 6 and 7. The layout follows the MIT-licensed reader in
/// roginvs/space-rangers-quest (<c>src/lib/qmreader.ts</c>, see <c>UPSTREAM.md</c>); unlike it, nothing is
/// normalised, so <c>QuestWriter</c> writes the same bytes back. Only bytes that cannot be parsed throw;
/// data that parses but means nothing (a jump to a missing location, a change naming no parameter) is kept.
/// </summary>
public static class QuestReader
{
    public static QuestDocument Read(ReadOnlySpan<byte> data)
    {
        var r = new SpanReader(data);
        try
        {
            return ReadDocument(ref r);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new ResFormatException("qmm", r.Position, "Unexpected end of quest data.", ex);
        }
    }

    private static QuestDocument ReadDocument(ref SpanReader r)
    {
        uint header = r.ReadUInt32LE();
        if (!QmmHeaders.IsKnown(header))
            throw new ResFormatException("qmm", 0, $"Unknown quest header 0x{header:X8}.");

        var doc = new QuestDocument { Header = header };
        if (QmmHeaders.HasVersionBlock(header))
        {
            doc.MajorVersion = r.ReadInt32LE();
            doc.MinorVersion = r.ReadInt32LE();
            doc.ChangeLogString = ReadString(ref r);
        }
        doc.GivingRace = r.ReadByte();
        doc.WhenDone = r.ReadByte();
        doc.PlanetRace = r.ReadByte();
        doc.PlayerCareer = r.ReadByte();
        doc.PlayerRace = r.ReadByte();
        doc.ReputationChange = r.ReadInt32LE();
        doc.ScreenSizeX = r.ReadInt32LE();
        doc.ScreenSizeY = r.ReadInt32LE();
        doc.WidthSize = r.ReadInt32LE();
        doc.HeightSize = r.ReadInt32LE();
        doc.DefaultJumpCountLimit = r.ReadInt32LE();
        doc.Hardness = r.ReadInt32LE();

        int parameterCount = ReadCount(ref r);
        for (int i = 0; i < parameterCount; i++)
            doc.Parameters.Add(ReadParameter(ref r));

        doc.Strings.ToStar = ReadString(ref r);
        doc.Strings.ToPlanet = ReadString(ref r);
        doc.Strings.Date = ReadString(ref r);
        doc.Strings.Money = ReadString(ref r);
        doc.Strings.FromPlanet = ReadString(ref r);
        doc.Strings.FromStar = ReadString(ref r);
        doc.Strings.Ranger = ReadString(ref r);

        int locationCount = ReadCount(ref r);
        int jumpCount = ReadCount(ref r);
        doc.SuccessText = ReadString(ref r);
        doc.TaskText = ReadString(ref r);

        for (int i = 0; i < locationCount; i++)
            doc.Locations.Add(ReadLocation(ref r));
        for (int i = 0; i < jumpCount; i++)
            doc.Jumps.Add(ReadJump(ref r));

        if (r.Remaining != 0)
            throw new ResFormatException("qmm", r.Position, $"{r.Remaining} bytes after the last jump.");
        return doc;
    }

    private static QuestParameter ReadParameter(ref SpanReader r)
    {
        var p = new QuestParameter();
        p.Min = r.ReadInt32LE();
        p.Max = r.ReadInt32LE();
        p.Type = (QuestParameterType)r.ReadByte();
        p.Unknown1 = r.ReadByte();
        p.Unknown2 = r.ReadByte();
        p.Unknown3 = r.ReadByte();
        p.ShowWhenZero = r.ReadByte();
        p.CritType = (QuestCritType)r.ReadByte();
        p.Active = r.ReadByte();
        int rangeCount = ReadCount(ref r);
        p.IsMoney = r.ReadByte();
        p.Name = ReadString(ref r);
        for (int i = 0; i < rangeCount; i++)
        {
            var range = new QuestParameterRange();
            range.From = r.ReadInt32LE();
            range.To = r.ReadInt32LE();
            range.Text = ReadString(ref r);
            p.Ranges.Add(range);
        }
        p.CritText = ReadString(ref r);
        p.Image = ReadString(ref r);
        p.Sound = ReadString(ref r);
        p.Track = ReadString(ref r);
        p.Starting = ReadString(ref r);
        return p;
    }

    private static QuestLocation ReadLocation(ref SpanReader r)
    {
        var location = new QuestLocation();
        location.DayPassed = r.ReadInt32LE();
        location.X = r.ReadInt32LE();
        location.Y = r.ReadInt32LE();
        location.Id = r.ReadInt32LE();
        location.MaxVisits = r.ReadInt32LE();
        location.Type = (QuestLocationType)r.ReadByte();
        ReadChanges(ref r, location.Changes);
        int textCount = ReadCount(ref r);
        for (int i = 0; i < textCount; i++)
        {
            var text = new QuestLocationText();
            text.Text = ReadString(ref r);
            text.Image = ReadString(ref r);
            text.Sound = ReadString(ref r);
            text.Track = ReadString(ref r);
            location.Texts.Add(text);
        }
        location.IsTextByFormula = r.ReadByte();
        location.TextSelectFormula = ReadString(ref r);
        return location;
    }

    private static QuestJump ReadJump(ref SpanReader r)
    {
        var jump = new QuestJump();
        jump.Priority = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(r.ReadBytes(8)));
        jump.DayPassed = r.ReadInt32LE();
        jump.Id = r.ReadInt32LE();
        jump.FromLocationId = r.ReadInt32LE();
        jump.ToLocationId = r.ReadInt32LE();
        jump.AlwaysShow = r.ReadByte();
        jump.JumpingCountLimit = r.ReadInt32LE();
        jump.ShowingOrder = r.ReadInt32LE();
        int conditionCount = ReadCount(ref r);
        for (int i = 0; i < conditionCount; i++)
        {
            var condition = new QuestJumpCondition();
            condition.ParameterNumber = r.ReadInt32LE();
            condition.MustFrom = r.ReadInt32LE();
            condition.MustTo = r.ReadInt32LE();
            int equalCount = ReadCount(ref r);
            condition.MustEqualValuesEqual = r.ReadByte();
            for (int k = 0; k < equalCount; k++)
                condition.MustEqualValues.Add(r.ReadInt32LE());
            int modCount = ReadCount(ref r);
            condition.MustModValuesMod = r.ReadByte();
            for (int k = 0; k < modCount; k++)
                condition.MustModValues.Add(r.ReadInt32LE());
            jump.Conditions.Add(condition);
        }
        ReadChanges(ref r, jump.Changes);
        jump.FormulaToPass = ReadString(ref r);
        jump.Text = ReadString(ref r);
        jump.Description = ReadString(ref r);
        jump.Image = ReadString(ref r);
        jump.Sound = ReadString(ref r);
        jump.Track = ReadString(ref r);
        return jump;
    }

    private static void ReadChanges(ref SpanReader r, List<QuestParameterChange> into)
    {
        int count = ReadCount(ref r);
        for (int i = 0; i < count; i++)
        {
            var change = new QuestParameterChange();
            change.ParameterNumber = r.ReadInt32LE();
            change.Change = r.ReadInt32LE();
            change.ShowingType = (QuestShowingType)r.ReadByte();
            change.Kind = (QuestChangeKind)r.ReadByte();
            change.Formula = ReadString(ref r);
            change.CritText = ReadString(ref r);
            change.Image = ReadString(ref r);
            change.Sound = ReadString(ref r);
            change.Track = ReadString(ref r);
            into.Add(change);
        }
    }

    private static int ReadCount(ref SpanReader r)
    {
        int count = r.ReadInt32LE();
        if (count < 0 || count > r.Remaining)
            throw new ResFormatException("qmm", r.Position - 4, $"Invalid count {count}.");
        return count;
    }

    private static string? ReadString(ref SpanReader r)
    {
        int flagAt = r.Position;
        int flag = r.ReadInt32LE();
        if (flag == 0)
            return null;
        // Upstream accepts any non-zero flag; the writer could only write it back as 1.
        if (flag != 1)
            throw new ResFormatException("qmm", flagAt, $"String flag {flag} is neither 0 nor 1.");
        int length = r.ReadInt32LE();
        if (length < 0 || length > r.Remaining / 2)
            throw new ResFormatException("qmm", r.Position - 4, $"Invalid string length {length}.");
        // Raw code units, so a lone surrogate survives the round trip.
        return new string(MemoryMarshal.Cast<byte, char>(r.ReadBytes(length * 2)));
    }
}
