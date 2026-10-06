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

    public QuestParameter Clone()
    {
        var copy = new QuestParameter();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(QuestParameter other)
    {
        Min = other.Min;
        Max = other.Max;
        Type = other.Type;
        Unknown1 = other.Unknown1;
        Unknown2 = other.Unknown2;
        Unknown3 = other.Unknown3;
        ShowWhenZero = other.ShowWhenZero;
        CritType = other.CritType;
        Active = other.Active;
        IsMoney = other.IsMoney;
        Name = other.Name;
        CritText = other.CritText;
        Image = other.Image;
        Sound = other.Sound;
        Track = other.Track;
        Starting = other.Starting;
        QuestCopy.Replace(Ranges, other.Ranges, r => r.Clone());
    }
}

public sealed class QuestParameterRange
{
    public int From { get; set; }
    public int To { get; set; }
    public string? Text { get; set; }

    public QuestParameterRange Clone()
    {
        var copy = new QuestParameterRange();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(QuestParameterRange other)
    {
        From = other.From;
        To = other.To;
        Text = other.Text;
    }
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

    public QuestParameterChange Clone()
    {
        var copy = new QuestParameterChange();
        copy.CopyFrom(this);
        return copy;
    }

    public void CopyFrom(QuestParameterChange other)
    {
        ParameterNumber = other.ParameterNumber;
        Change = other.Change;
        ShowingType = other.ShowingType;
        Kind = other.Kind;
        Formula = other.Formula;
        CritText = other.CritText;
        Image = other.Image;
        Sound = other.Sound;
        Track = other.Track;
    }
}
