namespace Darkraise.Win32UI.Automation.Input;

/// <summary>Checks key expressions without sending anything.</summary>
public static class KeyExpressions
{
    /// <summary>The token that stops <paramref name="expression"/> from parsing, or null when it parses.</summary>
    public static string? Validate(string expression)
    {
        try
        {
            KeyExpression.ParseSequence(expression);
            return null;
        }
        catch (ArgumentException exception)
        {
            return exception.Data["KeyName"] as string ?? exception.Message;
        }
    }

    /// <summary>Whether any step of <paramref name="expression"/> holds the Win modifier.</summary>
    /// <exception cref="ArgumentException">The expression is malformed.</exception>
    public static bool UsesWinKey(string expression) => HoldsWin(KeyExpression.ParseSequence(expression));

    internal static bool HoldsWin(IReadOnlyList<KeyAction> actions) =>
        actions.Any(action => action is KeyComboAction { Modifiers: var modifiers } && modifiers.HasFlag(ModifierKeys.Win));
}
