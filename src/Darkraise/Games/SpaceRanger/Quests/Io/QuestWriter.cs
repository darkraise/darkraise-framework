using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Games.SpaceRanger.Quests.Io;

/// <summary>Writes a <see cref="QuestDocument"/> as <c>.qmm</c> bytes: the exact inverse of
/// <see cref="QuestReader"/>, so an untouched quest comes out byte for byte as it went in.</summary>
public static class QuestWriter
{
    public static byte[] Write(QuestDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!QmmHeaders.IsKnown(document.Header))
            throw new InvalidOperationException($"Unknown quest header 0x{document.Header:X8}.");

        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.Unicode, leaveOpen: true))
        {
            w.Write(document.Header);
            if (QmmHeaders.HasVersionBlock(document.Header))
            {
                w.Write(document.MajorVersion);
                w.Write(document.MinorVersion);
                WriteString(w, document.ChangeLogString);
            }
            w.Write(document.GivingRace);
            w.Write(document.WhenDone);
            w.Write(document.PlanetRace);
            w.Write(document.PlayerCareer);
            w.Write(document.PlayerRace);
            w.Write(document.ReputationChange);
            w.Write(document.ScreenSizeX);
            w.Write(document.ScreenSizeY);
            w.Write(document.WidthSize);
            w.Write(document.HeightSize);
            w.Write(document.DefaultJumpCountLimit);
            w.Write(document.Hardness);

            w.Write(document.Parameters.Count);
            foreach (var parameter in document.Parameters)
                WriteParameter(w, parameter);

            WriteString(w, document.Strings.ToStar);
            WriteString(w, document.Strings.ToPlanet);
            WriteString(w, document.Strings.Date);
            WriteString(w, document.Strings.Money);
            WriteString(w, document.Strings.FromPlanet);
            WriteString(w, document.Strings.FromStar);
            WriteString(w, document.Strings.Ranger);

            w.Write(document.Locations.Count);
            w.Write(document.Jumps.Count);
            WriteString(w, document.SuccessText);
            WriteString(w, document.TaskText);

            foreach (var location in document.Locations)
                WriteLocation(w, location);
            foreach (var jump in document.Jumps)
                WriteJump(w, jump);
        }
        return stream.ToArray();
    }

    private static void WriteParameter(BinaryWriter w, QuestParameter p)
    {
        w.Write(p.Min);
        w.Write(p.Max);
        w.Write((byte)p.Type);
        w.Write(p.Unknown1);
        w.Write(p.Unknown2);
        w.Write(p.Unknown3);
        w.Write(p.ShowWhenZero);
        w.Write((byte)p.CritType);
        w.Write(p.Active);
        w.Write(p.Ranges.Count);
        w.Write(p.IsMoney);
        WriteString(w, p.Name);
        foreach (var range in p.Ranges)
        {
            w.Write(range.From);
            w.Write(range.To);
            WriteString(w, range.Text);
        }
        WriteString(w, p.CritText);
        WriteString(w, p.Image);
        WriteString(w, p.Sound);
        WriteString(w, p.Track);
        WriteString(w, p.Starting);
    }

    private static void WriteLocation(BinaryWriter w, QuestLocation location)
    {
        w.Write(location.DayPassed);
        w.Write(location.X);
        w.Write(location.Y);
        w.Write(location.Id);
        w.Write(location.MaxVisits);
        w.Write((byte)location.Type);
        WriteChanges(w, location.Changes);
        w.Write(location.Texts.Count);
        foreach (var text in location.Texts)
        {
            WriteString(w, text.Text);
            WriteString(w, text.Image);
            WriteString(w, text.Sound);
            WriteString(w, text.Track);
        }
        w.Write(location.IsTextByFormula);
        WriteString(w, location.TextSelectFormula);
    }

    private static void WriteJump(BinaryWriter w, QuestJump jump)
    {
        w.Write(BitConverter.DoubleToInt64Bits(jump.Priority));
        w.Write(jump.DayPassed);
        w.Write(jump.Id);
        w.Write(jump.FromLocationId);
        w.Write(jump.ToLocationId);
        w.Write(jump.AlwaysShow);
        w.Write(jump.JumpingCountLimit);
        w.Write(jump.ShowingOrder);
        w.Write(jump.Conditions.Count);
        foreach (var condition in jump.Conditions)
        {
            w.Write(condition.ParameterNumber);
            w.Write(condition.MustFrom);
            w.Write(condition.MustTo);
            w.Write(condition.MustEqualValues.Count);
            w.Write(condition.MustEqualValuesEqual);
            foreach (int value in condition.MustEqualValues)
                w.Write(value);
            w.Write(condition.MustModValues.Count);
            w.Write(condition.MustModValuesMod);
            foreach (int value in condition.MustModValues)
                w.Write(value);
        }
        WriteChanges(w, jump.Changes);
        WriteString(w, jump.FormulaToPass);
        WriteString(w, jump.Text);
        WriteString(w, jump.Description);
        WriteString(w, jump.Image);
        WriteString(w, jump.Sound);
        WriteString(w, jump.Track);
    }

    private static void WriteChanges(BinaryWriter w, List<QuestParameterChange> changes)
    {
        w.Write(changes.Count);
        foreach (var change in changes)
        {
            w.Write(change.ParameterNumber);
            w.Write(change.Change);
            w.Write((byte)change.ShowingType);
            w.Write((byte)change.Kind);
            WriteString(w, change.Formula);
            WriteString(w, change.CritText);
            WriteString(w, change.Image);
            WriteString(w, change.Sound);
            WriteString(w, change.Track);
        }
    }

    private static void WriteString(BinaryWriter w, string? value)
    {
        if (value is null)
        {
            w.Write(0);
            return;
        }
        w.Write(1);
        w.Write(value.Length);
        w.Write(MemoryMarshal.AsBytes(value.AsSpan()));
    }
}
