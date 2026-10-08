using System.Globalization;

namespace Darkraise.Games.SpaceRanger.Quests.Player;

/// <summary>Upstream <c>PlayerState.gameState</c>.</summary>
public enum QuestOutcome
{
    Running,
    Won,
    Failed,
    Dead,
}

public sealed record QuestChoice(string Text, int JumpId, bool Active);

/// <summary>What the player shows for a state (upstream <c>PlayerState</c>). Text, parameter lines and choice texts
/// carry <c>&lt;clr&gt;</c>/<c>&lt;clrEnd&gt;</c> around substituted values. Media names are carried, never shown.</summary>
public sealed record QuestView(
    string Text,
    IReadOnlyList<string> ParameterLines,
    IReadOnlyList<QuestChoice> Choices,
    QuestOutcome Outcome,
    string? ImageName,
    string? TrackName,
    string? SoundName
);

/// <summary>The quest, not the engine, is at fault: a formula that fails, a missing location, a recursion cap.</summary>
public sealed class QuestPlayException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Values for the substitution tags and the engine's own choice labels (upstream <c>Player</c> plus
/// <c>SRDateToString</c>'s months and <c>getUIState</c>'s texts).</summary>
public sealed record QuestSubstitutes(
    string Ranger,
    string Player,
    string Money,
    string FromPlanet,
    string FromStar,
    string ToPlanet,
    string ToStar,
    DateOnly StartDate,
    IReadOnlyList<string> Months,
    string IAgree,
    string Next,
    string GoBackToShip
);

/// <summary>JavaScript's number-to-string for the values the player prints: integers without a decimal point.</summary>
internal static class JsNumber
{
    public static string Format(double value) =>
        value == Math.Floor(value) && Math.Abs(value) < 1e21
            ? ((decimal)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);
}
