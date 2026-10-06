using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

/// <summary>A location. <see cref="X"/> and <see cref="Y"/> are relative to the quest's stored screen size.</summary>
public sealed class QuestLocation
{
    public int DayPassed { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Id { get; set; }
    public int MaxVisits { get; set; }
    public QuestLocationType Type { get; set; }
    public List<QuestParameterChange> Changes { get; } = [];
    public List<QuestLocationText> Texts { get; } = [];
    public byte IsTextByFormula { get; set; }
    public string? TextSelectFormula { get; set; }

    public QuestLocation Clone()
    {
        var copy = new QuestLocation();
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>Copies every field of <paramref name="other"/> into this location. This object and its lists stay;
    /// their elements are replaced by fresh copies.</summary>
    public void CopyFrom(QuestLocation other)
    {
        DayPassed = other.DayPassed;
        X = other.X;
        Y = other.Y;
        Id = other.Id;
        MaxVisits = other.MaxVisits;
        Type = other.Type;
        IsTextByFormula = other.IsTextByFormula;
        TextSelectFormula = other.TextSelectFormula;
        QuestCopy.Replace(Changes, other.Changes, c => c.Clone());
        QuestCopy.Replace(Texts, other.Texts, t => t.Clone());
    }
}

public sealed class QuestLocationText
{
    public string? Text { get; set; }
    public string? Image { get; set; }
    public string? Sound { get; set; }
    public string? Track { get; set; }

    public QuestLocationText Clone()
    {
        var copy = new QuestLocationText();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(QuestLocationText other)
    {
        Text = other.Text;
        Image = other.Image;
        Sound = other.Sound;
        Track = other.Track;
    }
}
