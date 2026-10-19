using System;
using System.Buffers.Binary;
using System.Text;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res;

namespace Darkraise.Games.SpaceRanger.Quests.Io;

/// <summary>Reads a legacy <c>.qm</c> quest (versions 2, 3 and 4) into the model, following upstream's
/// <c>src/lib/qmreader.ts</c> (see <c>UPSTREAM.md</c>). The <c>.qm</c> header stays in <see cref="QuestDocument.Header"/>,
/// so the player keeps the old-TGE rules and <see cref="QuestWriter"/> refuses the document; <c>QmConversion.ToQmm</c>
/// makes a copy it accepts. Change and condition lists come out dense (one entry per slot), as <c>.qm</c> stores them, and an
/// absent string reads as null. A location setting fail and death together is a death location, as upstream's player reads
/// it; any other pair of type flags cannot be held by the model's single type and is refused.</summary>
public static class QmReader
{
    public const uint HeaderV2 = 0x423A35D2u;
    public const uint HeaderV3 = 0x423A35D3u;
    public const uint HeaderV4 = 0x423A35D4u;

    public static bool IsQmHeader(uint header) => header is HeaderV2 or HeaderV3 or HeaderV4;

    public static QuestDocument Read(ReadOnlySpan<byte> data)
    {
        var r = new Reader(data.ToArray());
        try
        {
            return ReadDocument(r);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or ArgumentException)
        {
            throw new ResFormatException("qm", r.Position, "Unexpected end of quest data.");
        }
    }

    private static QuestDocument ReadDocument(Reader r)
    {
        uint header = (uint)r.Int32();
        int paramsCount = header switch
        {
            HeaderV2 => 24,
            HeaderV3 => 48,
            HeaderV4 => 96,
            _ => throw new ResFormatException("qm", 0, $"Unknown quest header 0x{header:X8}."),
        };
        var doc = new QuestDocument { Header = header };
        r.Int32();
        doc.GivingRace = r.Byte();
        doc.WhenDone = r.Byte();
        r.Int32();
        doc.PlanetRace = r.Byte();
        r.Int32();
        doc.PlayerCareer = r.Byte();
        r.Int32();
        doc.PlayerRace = r.Byte();
        doc.ReputationChange = r.Int32();
        doc.ScreenSizeX = r.Int32();
        doc.ScreenSizeY = r.Int32();
        doc.WidthSize = r.Int32();
        doc.HeightSize = r.Int32();
        r.Int32();
        doc.DefaultJumpCountLimit = r.Int32();
        doc.Hardness = r.Int32();
        for (int i = 0; i < paramsCount; i++)
            doc.Parameters.Add(ReadParam(r));
        doc.Strings.ToStar = r.String();
        r.String(); // Parsec
        r.String(); // Artefact
        doc.Strings.ToPlanet = r.String();
        doc.Strings.Date = r.String();
        doc.Strings.Money = r.String();
        doc.Strings.FromPlanet = r.String();
        doc.Strings.FromStar = r.String();
        doc.Strings.Ranger = r.String();
        int locations = r.Int32();
        int jumps = r.Int32();
        doc.SuccessText = r.String();
        doc.TaskText = r.String();
        r.String(); // unknown text
        for (int i = 0; i < locations; i++)
            doc.Locations.Add(ReadLocation(r, paramsCount));
        for (int i = 0; i < jumps; i++)
            doc.Jumps.Add(ReadJump(r, paramsCount));
        if (!r.AtEnd)
            throw new ResFormatException("qm", r.Position, "Bytes after the last jump.");
        return doc;
    }

    /// <summary>The one type a <c>.qm</c> location's five flags name. Upstream reads fail plus death as dead (funcs.ts:371),
    /// so that pair is one type; any other pair is refused.</summary>
    internal static QuestLocationType LocationType(
        int id,
        long offset,
        bool start,
        bool success,
        bool fail,
        bool death,
        bool empty
    )
    {
        int flags = (start ? 1 : 0) + (success ? 1 : 0) + (fail && !death ? 1 : 0) + (death ? 1 : 0) + (empty ? 1 : 0);
        if (flags > 1)
            throw new ResFormatException("qm", offset, $"Location {id} sets {flags} type flags; the quest model holds one.");
        return death ? QuestLocationType.Death
            : fail ? QuestLocationType.Fail
            : success ? QuestLocationType.Success
            : empty ? QuestLocationType.Empty
            : start ? QuestLocationType.Start
            : QuestLocationType.Ordinary;
    }

    private static byte Flag(byte value) => value != 0 ? (byte)1 : (byte)0;

    private static QuestChangeKind Kind(bool percentage, bool value, bool formula) =>
        value ? QuestChangeKind.Value
        : percentage ? QuestChangeKind.Percentage
        : formula ? QuestChangeKind.Formula
        : QuestChangeKind.Units;

    private static QuestParameter ReadParam(Reader r)
    {
        var p = new QuestParameter { Min = r.Int32(), Max = r.Int32() };
        r.Int32();
        p.Type = (QuestParameterType)r.Byte();
        r.Int32();
        p.ShowWhenZero = Flag(r.Byte());
        p.CritType = (QuestCritType)r.Byte();
        p.Active = Flag(r.Byte());
        int ranges = r.Int32();
        p.IsMoney = Flag(r.Byte());
        p.Name = r.String();
        for (int i = 0; i < ranges; i++)
            p.Ranges.Add(
                new QuestParameterRange
                {
                    From = r.Int32(),
                    To = r.Int32(),
                    Text = r.String(),
                }
            );
        p.CritText = r.String();
        p.Starting = r.String();
        return p;
    }

    private static QuestLocation ReadLocation(Reader r, int paramsCount)
    {
        var location = new QuestLocation
        {
            DayPassed = r.Int32() != 0 ? 1 : 0,
            X = r.Int32(),
            Y = r.Int32(),
            Id = r.Int32(),
        };
        long flagsAt = r.Position;
        bool start = r.Byte() != 0;
        bool success = r.Byte() != 0;
        bool fail = r.Byte() != 0;
        bool death = r.Byte() != 0;
        bool empty = r.Byte() != 0;
        location.Type = LocationType(location.Id, flagsAt, start, success, fail, death, empty);
        for (int i = 0; i < paramsCount; i++)
        {
            r.Skip(12);
            int change = r.Int32();
            byte showing = r.Byte();
            r.Skip(4);
            bool percentage = r.Byte() != 0;
            bool value = r.Byte() != 0;
            bool formula = r.Byte() != 0;
            string? changingFormula = r.String();
            r.Skip(10);
            string? critText = r.String();
            location.Changes.Add(
                new QuestParameterChange
                {
                    ParameterNumber = i + 1,
                    Change = change,
                    ShowingType = (QuestShowingType)showing,
                    Kind = Kind(percentage, value, formula),
                    Formula = changingFormula,
                    CritText = critText,
                }
            );
        }
        for (int i = 0; i < 10; i++)
            location.Texts.Add(new QuestLocationText { Text = r.String() });
        location.IsTextByFormula = Flag(r.Byte());
        r.Skip(4);
        r.String();
        r.String();
        location.TextSelectFormula = r.String();
        return location;
    }

    private static QuestJump ReadJump(Reader r, int paramsCount)
    {
        var jump = new QuestJump
        {
            Priority = r.Double(),
            DayPassed = r.Int32() != 0 ? 1 : 0,
            Id = r.Int32(),
            FromLocationId = r.Int32(),
            ToLocationId = r.Int32(),
        };
        r.Skip(1);
        jump.AlwaysShow = Flag(r.Byte());
        jump.JumpingCountLimit = r.Int32();
        jump.ShowingOrder = r.Int32();
        for (int i = 0; i < paramsCount; i++)
        {
            r.Skip(4);
            int mustFrom = r.Int32();
            int mustTo = r.Int32();
            int change = r.Int32();
            int showing = r.Int32();
            r.Skip(1);
            bool percentage = r.Byte() != 0;
            bool value = r.Byte() != 0;
            bool formula = r.Byte() != 0;
            string? changingFormula = r.String();
            var condition = new QuestJumpCondition
            {
                ParameterNumber = i + 1,
                MustFrom = mustFrom,
                MustTo = mustTo,
            };
            int equalCount = r.Int32();
            condition.MustEqualValuesEqual = Flag(r.Byte());
            for (int k = 0; k < equalCount; k++)
                condition.MustEqualValues.Add(r.Int32());
            int modCount = r.Int32();
            condition.MustModValuesMod = Flag(r.Byte());
            for (int k = 0; k < modCount; k++)
                condition.MustModValues.Add(r.Int32());
            string? critText = r.String();
            jump.Changes.Add(
                new QuestParameterChange
                {
                    ParameterNumber = i + 1,
                    Change = change,
                    ShowingType = (QuestShowingType)showing,
                    Kind = Kind(percentage, value, formula),
                    Formula = changingFormula,
                    CritText = critText,
                }
            );
            jump.Conditions.Add(condition);
        }
        jump.FormulaToPass = r.String();
        jump.Text = r.String();
        jump.Description = r.String();
        return jump;
    }

    internal sealed class Reader(byte[] data)
    {
        private int _at;

        public int Position => _at;

        public bool AtEnd => _at == data.Length;

        public int Int32()
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(_at, 4));
            _at += 4;
            return value;
        }

        public byte Byte() => data[_at++];

        public double Double()
        {
            double value = BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(_at, 8));
            _at += 8;
            return value;
        }

        public void Skip(int count) => _at += count;

        /// <summary>Upstream readString: a non-zero flag, then a UTF-16 length and the code units. Absent reads as null,
        /// where upstream reads <c>""</c>, so the model's tri-state holds for <c>.qm</c> as it does for <c>.qmm</c>.</summary>
        public string? String()
        {
            if (Int32() == 0)
                return null;
            int length = Int32();
            string text = Encoding.Unicode.GetString(data, _at, length * 2);
            _at += length * 2;
            return text;
        }
    }
}
