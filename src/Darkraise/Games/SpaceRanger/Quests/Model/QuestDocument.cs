using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

/// <summary>
/// Every field of a <c>.qmm</c> text quest. A <c>null</c> string was absent in the file and an empty one was
/// present but empty; both are written back as read.
/// </summary>
public sealed class QuestDocument
{
    public uint Header { get; set; } = QmmHeaders.V7;

    /// <summary>Stored only when <see cref="QmmHeaders.HasVersionBlock"/> holds for <see cref="Header"/>.</summary>
    public int MajorVersion { get; set; }
    public int MinorVersion { get; set; }
    public string? ChangeLogString { get; set; }

    public byte GivingRace { get; set; }
    public byte WhenDone { get; set; }
    public byte PlanetRace { get; set; }
    public byte PlayerCareer { get; set; }
    public byte PlayerRace { get; set; }
    public int ReputationChange { get; set; }
    public int ScreenSizeX { get; set; }
    public int ScreenSizeY { get; set; }
    public int WidthSize { get; set; }
    public int HeightSize { get; set; }
    public int DefaultJumpCountLimit { get; set; }
    public int Hardness { get; set; }
    public List<QuestParameter> Parameters { get; } = [];
    public QuestStrings Strings { get; } = new();
    public string? SuccessText { get; set; }
    public string? TaskText { get; set; }
    public List<QuestLocation> Locations { get; } = [];
    public List<QuestJump> Jumps { get; } = [];

    /// <summary>A document holding a copy of everything Quest Properties edits — every header field, the string
    /// substitutions, the two texts and the parameters — with no location or jump.</summary>
    public QuestDocument CloneProperties()
    {
        var copy = new QuestDocument();
        copy.CopyPropertiesFrom(this);
        return copy;
    }

    /// <summary>Copies what <see cref="CloneProperties"/> copies from <paramref name="other"/> into this document,
    /// keeping this object, its <see cref="Strings"/> and its parameter list; locations and jumps are untouched.</summary>
    public void CopyPropertiesFrom(QuestDocument other)
    {
        Header = other.Header;
        MajorVersion = other.MajorVersion;
        MinorVersion = other.MinorVersion;
        ChangeLogString = other.ChangeLogString;
        GivingRace = other.GivingRace;
        WhenDone = other.WhenDone;
        PlanetRace = other.PlanetRace;
        PlayerCareer = other.PlayerCareer;
        PlayerRace = other.PlayerRace;
        ReputationChange = other.ReputationChange;
        ScreenSizeX = other.ScreenSizeX;
        ScreenSizeY = other.ScreenSizeY;
        WidthSize = other.WidthSize;
        HeightSize = other.HeightSize;
        DefaultJumpCountLimit = other.DefaultJumpCountLimit;
        Hardness = other.Hardness;
        SuccessText = other.SuccessText;
        TaskText = other.TaskText;
        Strings.CopyFrom(other.Strings);
        QuestCopy.Replace(Parameters, other.Parameters, p => p.Clone());
    }

    /// <summary>A new quest with TGE 5.2.10's defaults, a start location, a success location and one jump.</summary>
    public static QuestDocument CreateNew()
    {
        var document = new QuestDocument
        {
            Header = QmmHeaders.V7,
            MajorVersion = 1,
            MinorVersion = 0,
            GivingRace = 31,
            WhenDone = 1,
            PlanetRace = 64,
            PlayerCareer = 7,
            PlayerRace = 31,
            ScreenSizeX = 1920,
            ScreenSizeY = 1080,
            WidthSize = 10,
            HeightSize = 8,
            DefaultJumpCountLimit = 0,
            Hardness = 50,
            SuccessText = "",
            TaskText = "",
            Strings =
            {
                ToStar = "<ToStar>",
                ToPlanet = "<ToPlanet>",
                Date = "<Date>",
                Money = "<Money>",
                FromPlanet = "<FromPlanet>",
                FromStar = "<FromStar>",
                Ranger = "<Ranger>",
            },
        };
        document.Locations.Add(NewLocation(1, QuestLocationType.Start, 480, 540));
        document.Locations.Add(NewLocation(2, QuestLocationType.Success, 1440, 540));
        document.Jumps.Add(
            new QuestJump
            {
                Id = 1,
                FromLocationId = 1,
                ToLocationId = 2,
                Priority = 1.0,
                ShowingOrder = 5,
                FormulaToPass = "",
                Text = "",
                Description = "",
            }
        );
        return document;
    }

    private static QuestLocation NewLocation(int id, QuestLocationType type, int x, int y)
    {
        var location = new QuestLocation
        {
            Id = id,
            Type = type,
            X = x,
            Y = y,
            TextSelectFormula = "",
        };
        location.Texts.Add(new QuestLocationText { Text = "" });
        return location;
    }
}

/// <summary>The quest's string substitutions, in file order.</summary>
public sealed class QuestStrings
{
    public string? ToStar { get; set; }
    public string? ToPlanet { get; set; }
    public string? Date { get; set; }
    public string? Money { get; set; }
    public string? FromPlanet { get; set; }
    public string? FromStar { get; set; }
    public string? Ranger { get; set; }

    public QuestStrings Clone()
    {
        var copy = new QuestStrings();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(QuestStrings other)
    {
        ToStar = other.ToStar;
        ToPlanet = other.ToPlanet;
        Date = other.Date;
        Money = other.Money;
        FromPlanet = other.FromPlanet;
        FromStar = other.FromStar;
        Ranger = other.Ranger;
    }
}
