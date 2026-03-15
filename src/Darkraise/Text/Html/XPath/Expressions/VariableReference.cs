namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Represents an XPath variable reference of the form <c>$variableName</c>.
/// </summary>
/// <remarks>
/// Variable references are resolved at evaluation time by looking up the name in
/// <see cref="XPathEvaluationContext.Variables"/>.  If no variable with the given
/// name is in scope an <see cref="XPathException"/> is thrown.
/// </remarks>
/// <param name="name">
/// The variable name without the leading <c>$</c> sigil (e.g. <c>"id"</c> for <c>$id</c>).
/// </param>
internal sealed class VariableReference(string name) : XPathExpression
{
    /// <summary>Gets the variable name, without the leading <c>$</c> sigil.</summary>
    internal string Name { get; } = name;

    // -------------------------------------------------------------------------
    // Evaluation
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    /// <returns>
    /// The value bound to <see cref="Name"/> in the evaluation context.
    /// </returns>
    /// <exception cref="XPathException">
    /// Thrown when no variable with <see cref="Name"/> is defined in the current context.
    /// </exception>
    internal override object Evaluate(XPathEvaluationContext context)
    {
        if (context.Variables is null || !context.Variables.TryGetValue(Name, out var value))
        {
            throw new XPathException($"Undefined variable: ${Name}");
        }

        return value;
    }

    // -------------------------------------------------------------------------
    // Diagnostics
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string ToString() => $"${Name}";
}
