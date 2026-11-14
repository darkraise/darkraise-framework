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
}
