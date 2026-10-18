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
    string GoBackToShip,
    string? DateText = null
);

/// <summary>JavaScript's <c>Number.prototype.toString</c> for the values the player prints: the shortest round-trip
/// digits, laid out by ECMA-262's Number::toString, so 2^60 prints 1152921504606847000 as a browser does.</summary>
internal static class JsNumber
{
    public static string Format(double value)
    {
        if (value == 0)
            return "0";
        if (double.IsNaN(value))
            return "NaN";
        if (double.IsInfinity(value))
            return value > 0 ? "Infinity" : "-Infinity";

        string sign = value < 0 ? "-" : "";
        (string digits, int n) = Decompose(Math.Abs(value).ToString("R", CultureInfo.InvariantCulture));
        int k = digits.Length;

        if (k <= n && n <= 21)
            return sign + digits + new string('0', n - k);
        if (0 < n && n <= 21)
            return sign + digits[..n] + "." + digits[n..];
        if (-6 < n && n <= 0)
            return sign + "0." + new string('0', -n) + digits;

        string exponent = (n - 1 >= 0 ? "+" : "-") + Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture);
        return sign + (k == 1 ? digits : digits[..1] + "." + digits[1..]) + "e" + exponent;
    }

    /// <summary>Splits .NET's shortest round-trip text into its significant digits and the decimal exponent n of
    /// ECMA-262 (value = 0.digits × 10^n).</summary>
    private static (string Digits, int N) Decompose(string text)
    {
        int exp = 0;
        int e = text.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exp = int.Parse(text[(e + 1)..], CultureInfo.InvariantCulture);
            text = text[..e];
        }
        int dot = text.IndexOf('.');
        string intPart = dot >= 0 ? text[..dot] : text;
        string fracPart = dot >= 0 ? text[(dot + 1)..] : "";
        string all = intPart + fracPart;
        int n = intPart.Length + exp;
        int lead = 0;
        while (lead < all.Length - 1 && all[lead] == '0')
            lead++;
        all = all[lead..];
        n -= lead;
        return (all.TrimEnd('0') is { Length: > 0 } trimmed ? trimmed : "0", n);
    }
}
