using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

/// <summary>One numbered parameter slot (<c>[p1]</c> is the first). Flags keep their stored byte.</summary>
public sealed class QuestParameter
{
    public int Min { get; set; }
    public int Max { get; set; }
    public QuestParameterType Type { get; set; }
    public byte Unknown1 { get; set; }
    public byte Unknown2 { get; set; }
    public byte Unknown3 { get; set; }
    public byte ShowWhenZero { get; set; }
    public QuestCritType CritType { get; set; }
    public byte Active { get; set; }
    public byte IsMoney { get; set; }
    public string? Name { get; set; }
    public List<QuestParameterRange> Ranges { get; } = [];
    public string? CritText { get; set; }
    public string? Image { get; set; }
    public string? Sound { get; set; }
    public string? Track { get; set; }

    /// <summary>The starting value, a formula string such as <c>[41]</c>.</summary>
    public string? Starting { get; set; }
}

public sealed class QuestParameterRange
{
    public int From { get; set; }
    public int To { get; set; }
    public string? Text { get; set; }
}

/// <summary>A parameter change on a location or a jump, as stored: the list it sits in keeps the file's order.</summary>
public sealed class QuestParameterChange
{
    /// <summary>1-based, as stored; it may name no existing parameter.</summary>
    public int ParameterNumber { get; set; }
    public int Change { get; set; }
    public QuestShowingType ShowingType { get; set; }
    public QuestChangeKind Kind { get; set; }
    public string? Formula { get; set; }
    public string? CritText { get; set; }
    public string? Image { get; set; }
    public string? Sound { get; set; }
    public string? Track { get; set; }
}
