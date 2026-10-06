using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Model;

public sealed class QuestJump
{
    /// <summary>Stored as a float64 and written back bit for bit.</summary>
    public double Priority { get; set; }
    public int DayPassed { get; set; }
    public int Id { get; set; }
    public int FromLocationId { get; set; }
    public int ToLocationId { get; set; }
    public byte AlwaysShow { get; set; }
    public int JumpingCountLimit { get; set; }
    public int ShowingOrder { get; set; }
    public List<QuestJumpCondition> Conditions { get; } = [];
    public List<QuestParameterChange> Changes { get; } = [];
    public string? FormulaToPass { get; set; }
    public string? Text { get; set; }
    public string? Description { get; set; }
    public string? Image { get; set; }
    public string? Sound { get; set; }
    public string? Track { get; set; }
}

/// <summary>One parameter's condition on a jump, as stored.</summary>
public sealed class QuestJumpCondition
{
    public int ParameterNumber { get; set; }
    public int MustFrom { get; set; }
    public int MustTo { get; set; }

    /// <summary>Non-zero: the value must equal one of <see cref="MustEqualValues"/>; zero: it must equal none.</summary>
    public byte MustEqualValuesEqual { get; set; }
    public List<int> MustEqualValues { get; } = [];

    /// <summary>Non-zero: the value must be divisible by one of <see cref="MustModValues"/>; zero: by none.</summary>
    public byte MustModValuesMod { get; set; }
    public List<int> MustModValues { get; } = [];
}
