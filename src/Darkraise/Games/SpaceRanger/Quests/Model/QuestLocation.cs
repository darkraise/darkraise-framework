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
}

public sealed class QuestLocationText
{
    public string? Text { get; set; }
    public string? Image { get; set; }
    public string? Sound { get; set; }
    public string? Track { get; set; }
}
