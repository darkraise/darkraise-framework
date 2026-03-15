using System.Collections.Concurrent;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.XPath.Expressions;

namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Evaluates XPath 1.0 expressions against an HTML document tree.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="XPathEvaluator"/> is the primary public API for running XPath queries.
/// Internally it delegates to <see cref="XPathParser"/> to compile expression strings
/// into an AST, and then invokes the AST's own <c>Evaluate</c> methods with an
/// <see cref="XPathEvaluationContext"/> built from the supplied context node.
/// </para>
/// <para>
/// Compiled expressions are cached in a thread-safe, bounded cache so that repeatedly
/// evaluating the same expression string does not incur repeated parse overhead.
/// </para>
/// <para>
/// All four XPath 1.0 data types are supported as return values:
/// <list type="bullet">
///   <item><description><see cref="bool"/> — boolean results.</description></item>
///   <item><description><see cref="double"/> — numeric results.</description></item>
///   <item><description><see cref="string"/> — string results.</description></item>
///   <item><description><see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/> — node-set results.</description></item>
/// </list>
/// </para>
/// </remarks>
public sealed class XPathEvaluator
{
    // -------------------------------------------------------------------------
    // Shared singleton and cache
    // -------------------------------------------------------------------------

    /// <summary>
    /// A shared, thread-safe default evaluator instance.
    /// </summary>
    /// <remarks>
    /// Suitable for all general-purpose evaluation.  Use a separate instance only
    /// when you need an isolated expression cache or custom variable bindings.
    /// </remarks>
    public static readonly XPathEvaluator Default = new();

    // The maximum number of compiled expressions retained in the cache.
    // Once this limit is reached, the cache is cleared and rebuilt from scratch
    // to prevent unbounded memory growth.
    private const int CacheCapacity = 512;

    private readonly ConcurrentDictionary<string, XPathExpression> _cache = new(StringComparer.Ordinal);
    private readonly object _evictionLock = new();

    // -------------------------------------------------------------------------
    // Construction
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initializes a new <see cref="XPathEvaluator"/> with its own isolated expression cache.
    /// </summary>
    public XPathEvaluator() { }

    // -------------------------------------------------------------------------
    // Public evaluation API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Evaluates the given XPath expression against <paramref name="context"/> and returns
    /// the raw XPath value.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// An <see cref="object"/> whose runtime type is one of the four XPath 1.0 data types:
    /// <see cref="bool"/>, <see cref="double"/>, <see cref="string"/>, or
    /// <see cref="IReadOnlyList{T}"/> of <see cref="HtmlNode"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public object Evaluate(string xpath, HtmlNode context)
    {
        if (xpath is null)
        {
            throw new ArgumentNullException(nameof(xpath));
        }

        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var expression = GetOrCompile(xpath);
        var evaluationContext = XPathEvaluationContext.ForNode(context);
        return expression.Evaluate(evaluationContext);
    }

    /// <summary>
    /// Evaluates the given XPath expression and returns all matching nodes.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// A (possibly empty) read-only list of <see cref="HtmlNode"/> instances that matched the expression.
    /// When the expression evaluates to a non-node-set value, an empty list is returned.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public IReadOnlyList<HtmlNode> SelectNodes(string xpath, HtmlNode context)
    {
        var result = Evaluate(xpath, context);

        return result is IReadOnlyList<HtmlNode> nodes
            ? nodes
            : [];
    }

    /// <summary>
    /// Evaluates the given XPath expression and returns the first matching node,
    /// or <see langword="null"/> when no node matches.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The first <see cref="HtmlNode"/> in the result node-set, or <see langword="null"/> when the
    /// result is empty or the expression does not evaluate to a node-set.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public HtmlNode? SelectSingleNode(string xpath, HtmlNode context)
    {
        var nodes = SelectNodes(xpath, context);
        return nodes.Count > 0 ? nodes[0] : null;
    }

    /// <summary>
    /// Evaluates the given XPath expression and converts the result to a string
    /// using the XPath 1.0 string-conversion rules.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The string value of the expression result, following XPath 1.0 §4.2 conversion rules.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public string EvaluateString(string xpath, HtmlNode context)
    {
        var result = Evaluate(xpath, context);
        return XPathConvert.ToString(result);
    }

    /// <summary>
    /// Evaluates the given XPath expression and converts the result to a number
    /// using the XPath 1.0 numeric-conversion rules.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The numeric value of the expression result, following XPath 1.0 §4.4 conversion rules.
    /// Returns <see cref="double.NaN"/> when the result cannot be converted to a number.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public double EvaluateNumber(string xpath, HtmlNode context)
    {
        var result = Evaluate(xpath, context);
        return XPathConvert.ToNumber(result);
    }

    /// <summary>
    /// Evaluates the given XPath expression and converts the result to a boolean
    /// using the XPath 1.0 boolean-conversion rules.
    /// </summary>
    /// <param name="xpath">The XPath 1.0 expression to evaluate. Must not be <see langword="null"/>.</param>
    /// <param name="context">The node that serves as the context node for evaluation. Must not be <see langword="null"/>.</param>
    /// <returns>
    /// The boolean value of the expression result, following XPath 1.0 §4.3 conversion rules.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> or <paramref name="context"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public bool EvaluateBoolean(string xpath, HtmlNode context)
    {
        var result = Evaluate(xpath, context);
        return XPathConvert.ToBoolean(result);
    }

    // -------------------------------------------------------------------------
    // Expression compilation and caching
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the compiled <see cref="XPathExpression"/> for <paramref name="xpath"/>,
    /// retrieving it from the cache or compiling it on first use.
    /// </summary>
    /// <param name="xpath">The XPath expression string to look up or compile.</param>
    /// <returns>The compiled expression AST.</returns>
    private XPathExpression GetOrCompile(string xpath)
    {
        if (_cache.TryGetValue(xpath, out var cached))
        {
            return cached;
        }

        var compiled = XPathParser.Parse(xpath);

        // Evict the entire cache when capacity is exceeded to bound memory use.
        if (_cache.Count >= CacheCapacity)
        {
            lock (_evictionLock)
            {
                if (_cache.Count >= CacheCapacity)
                {
                    _cache.Clear();
                }
            }
        }

        _cache.TryAdd(xpath, compiled);
        return compiled;
    }
}
