using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

public sealed record QmmRange(int From, int To, string Text);

public sealed record QmmParameter(string Name, IReadOnlyList<QmmRange> Ranges, string CritText);

/// <summary>A parameter change's crit text; <see cref="ParameterNumber"/> is 1-based, as stored.</summary>
public sealed record QmmParamChange(int ParameterNumber, string CritText);

public sealed record QmmLocation(int Id, IReadOnlyList<string> Texts, IReadOnlyList<QmmParamChange> Changes);

public sealed record QmmJump(int Id, string Text, string Description, IReadOnlyList<QmmParamChange> Changes)
{
    public int FromLocationId { get; init; }
    public int ToLocationId { get; init; }
}

/// <summary>The player-visible texts of a Space Rangers text quest, with the ids that locate them.
/// Everything else in the file (formulas, media, conditions, coordinates) is read past, not kept.</summary>
public sealed record QmmQuest(
    int Version,
    string TaskText,
    string SuccessText,
    IReadOnlyList<QmmParameter> Parameters,
    IReadOnlyList<QmmLocation> Locations,
    IReadOnlyList<QmmJump> Jumps
);

public enum QmmTextKind
{
    Task,
    Success,
    ParameterName,
    ParameterRange,
    ParameterCrit,
    LocationText,
    LocationChangeCrit,
    JumpText,
    JumpDescription,
    JumpChangeCrit,
}

/// <summary>Where a kept text sits. <see cref="Owner"/> is the parameter, location or jump ordinal in file order and
/// <see cref="Index"/> the range, text or change ordinal within it, both 0-based and 0 where there is only one.</summary>
public readonly record struct QmmTextAddress(QmmTextKind Kind, int Owner, int Index);

/// <summary>One kept text and the bytes of its encoded string, present-flag included.</summary>
public sealed record QmmTextSpan(QmmTextAddress Address, int Offset, int Length, string Text);
