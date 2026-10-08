using System.Buffers.Binary;
using System.IO;
using System.Text;
using Darkraise.Games.SpaceRanger.Quests.Model;

namespace Darkraise.Tests.Games.SpaceRanger.Quests.Player;

/// <summary>Reads upstream's legacy .qm test quests into the model, test-only: the product opens .qmm alone. Change and
/// condition lists come out dense (one entry per slot), as .qm stores them. A location setting fail and death together
/// is a death location, as upstream's player reads it; any other combination of type flags cannot be held by the
/// model's single Type, so it throws rather than guess.</summary>
internal static class QmLoader
{
    public static QuestDocument Read(byte[] data)
    {
        var r = new Reader(data);
        uint header = (uint)r.Int32();
        int paramsCount = header switch
        {
            0x423A35D2u => 24,
            0x423A35D3u => 48,
            0x423A35D4u => 96,
            _ => throw new InvalidDataException($"Not a .qm header: 0x{header:X8}"),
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
            throw new InvalidDataException("Bytes after the last jump.");
        return doc;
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
        bool start = r.Byte() != 0;
        bool success = r.Byte() != 0;
        bool fail = r.Byte() != 0;
        bool death = r.Byte() != 0;
        bool empty = r.Byte() != 0;
        // Upstream reads fail+death as dead (funcs.ts:371): the deadly flag wins, so the pair is one type.
        int flags = (start ? 1 : 0) + (success ? 1 : 0) + (fail && !death ? 1 : 0) + (death ? 1 : 0) + (empty ? 1 : 0);
        if (flags > 1)
            throw new NotSupportedException($"Location {location.Id} sets {flags} type flags; the model holds one.");
        location.Type =
            death ? QuestLocationType.Death
            : fail ? QuestLocationType.Fail
            : success ? QuestLocationType.Success
            : empty ? QuestLocationType.Empty
            : start ? QuestLocationType.Start
            : QuestLocationType.Ordinary;
        for (int i = 0; i < paramsCount; i++)
        {
            r.Skip(12);
            int change = r.Int32();
            byte showing = r.Byte();
            r.Skip(4);
            bool percentage = r.Byte() != 0;
            bool value = r.Byte() != 0;
            bool formula = r.Byte() != 0;
            string changingFormula = r.String();
            r.Skip(10);
            string critText = r.String();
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
            string changingFormula = r.String();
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
            string critText = r.String();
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

    private sealed class Reader(byte[] data)
    {
        private int _at;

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

        /// <summary>Upstream readString: a non-zero flag, then a UTF-16 length and the code units; absent reads "".</summary>
        public string String()
        {
            if (Int32() == 0)
                return "";
            int length = Int32();
            string text = Encoding.Unicode.GetString(data, _at, length * 2);
            _at += length * 2;
            return text;
        }
    }
}
