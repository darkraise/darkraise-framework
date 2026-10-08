using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Darkraise.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream <c>GameState.state</c> (qmplayer/funcs.ts).</summary>
public enum QuestPhase
{
    Starting,
    Location,
    Jump,
    JumpAndNextCrit,
    CritOnLocation,
    CritOnLocationLastMessage,
    CritOnJump,
    ReturnedEnding,
}

public readonly record struct QuestPossibleJump(int Id, bool Active);

/// <summary>One moment of a play-through, upstream's <c>GameState</c> without its wall-clock jump times. Immutable, so
/// Step back keeps earlier states as they are. Equality compares every field by value: a record would compare its
/// immutable collections by reference.</summary>
public sealed record QuestGameState
{
    public required QuestPhase Phase { get; init; }
    public int? CritParamId { get; init; }
    public required int LocationId { get; init; }
    public int? LastJumpId { get; init; }
    public ImmutableArray<QuestPossibleJump> PossibleJumps { get; init; } = [];
    public required ImmutableArray<double> ParamValues { get; init; }
    public required ImmutableArray<bool> ParamShow { get; init; }
    public ImmutableDictionary<int, int> JumpedCount { get; init; } = ImmutableDictionary<int, int>.Empty;
    public ImmutableDictionary<int, int> LocationVisitCount { get; init; } = ImmutableDictionary<int, int>.Empty;
    public int DaysPassed { get; init; }
    public string? ImageName { get; init; }
    public string? TrackName { get; init; }
    public string? SoundName { get; init; }
    public required ImmutableArray<double> AleaState { get; init; }
    public required string AleaSeed { get; init; }
    public ImmutableArray<int> PerformedJumps { get; init; } = [];

    public bool Equals(QuestGameState? other) => other is not null && Digest() == other.Digest();

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Digest());

    /// <summary>Every field as canonical text: suites compare and pin states by it.</summary>
    public string Digest()
    {
        var b = new StringBuilder();
        b.Append("phase=").Append(Phase);
        b.Append(";crit=").Append(Opt(CritParamId));
        b.Append(";loc=").Append(LocationId.ToString(CultureInfo.InvariantCulture));
        b.Append(";last=").Append(Opt(LastJumpId));
        b.Append(";jumps=")
            .AppendJoin(',', PossibleJumps.Select(j => $"{j.Id.ToString(CultureInfo.InvariantCulture)}:{(j.Active ? 1 : 0)}"));
        b.Append(";values=").AppendJoin(',', ParamValues.Select(Num));
        b.Append(";show=").AppendJoin(',', ParamShow.Select(s => s ? '1' : '0'));
        b.Append(";jumped=").Append(Map(JumpedCount));
        b.Append(";visits=").Append(Map(LocationVisitCount));
        b.Append(";days=").Append(DaysPassed.ToString(CultureInfo.InvariantCulture));
        b.Append(";image=").Append(Str(ImageName));
        b.Append(";track=").Append(Str(TrackName));
        b.Append(";sound=").Append(Str(SoundName));
        b.Append(";alea=").AppendJoin(',', AleaState.Select(Num));
        b.Append(";seed=").Append(Str(AleaSeed));
        b.Append(";performed=").AppendJoin(',', PerformedJumps.Select(j => j.ToString(CultureInfo.InvariantCulture)));
        return b.ToString();
    }

    private static string Opt(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "-";

    private static string Num(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    // Length-prefixed, so a null, an empty string and a name holding the separators all digest differently.
    private static string Str(string? value) =>
        value is null ? "-1:" : $"{value.Length.ToString(CultureInfo.InvariantCulture)}:{value}";

    private static string Map(ImmutableDictionary<int, int> map) =>
        string.Join(
            ',',
            map.OrderBy(kv => kv.Key)
                .Select(kv =>
                    $"{kv.Key.ToString(CultureInfo.InvariantCulture)}:{kv.Value.ToString(CultureInfo.InvariantCulture)}"
                )
        );
}
