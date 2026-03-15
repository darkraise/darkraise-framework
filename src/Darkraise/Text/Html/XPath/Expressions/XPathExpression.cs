using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.XPath.Expressions;

/// <summary>
/// Abstract base class for every node in an XPath 1.0 abstract syntax tree.
/// </summary>
/// <remarks>
/// Each concrete subclass represents one syntactic construct of XPath 1.0 —
/// a literal, a binary operation, a function call, a location path, etc.
/// The tree is built by the parser and later walked by the evaluator.
/// </remarks>
internal abstract class XPathExpression
{
    /// <summary>
    /// Evaluates this expression against the supplied context and returns a raw XPath value.
    /// </summary>
    /// <param name="context">
    /// The evaluation context that provides the context node, position, size,
    /// and variable bindings for this evaluation step.
    /// </param>
    /// <returns>
    /// An <see cref="object"/> whose runtime type is one of the four XPath 1.0 data types:
    /// <list type="bullet">
    ///   <item><description><see cref="bool"/> — XPath boolean.</description></item>
    ///   <item><description><see cref="double"/> — XPath number.</description></item>
    ///   <item><description><see cref="string"/> — XPath string.</description></item>
    ///   <item><description><see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> — XPath node-set.</description></item>
    /// </list>
    /// </returns>
    internal abstract object Evaluate(XPathEvaluationContext context);
}
