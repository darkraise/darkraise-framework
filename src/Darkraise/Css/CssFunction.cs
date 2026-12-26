namespace Darkraise.Css;

/// <summary>A function and its arguments, such as <c>rgb(0 0 0 / 50%)</c>.</summary>
public sealed class CssFunction : CssComponentValue
{
    internal CssFunction(string name, IReadOnlyList<CssComponentValue> arguments)
    {
        Name = name;
        Arguments = arguments;
    }

    /// <summary>Gets the name as written, without the parenthesis.</summary>
    public string Name { get; }

    /// <summary>Gets the component values between the parentheses, whitespace and commas included.</summary>
    public IReadOnlyList<CssComponentValue> Arguments { get; }
}
