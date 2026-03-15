using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Extensions;

/// <summary>
/// LINQ-style extension methods for sequences of <see cref="HtmlNode"/> and
/// <see cref="HtmlElement"/> values, enabling jQuery-like collection operations.
/// </summary>
public static class HtmlCollectionExtensions
{
    // -------------------------------------------------------------------------
    // Element projection from node sequences
    // -------------------------------------------------------------------------

    /// <summary>
    /// Filters <paramref name="nodes"/> to only those that are <see cref="HtmlElement"/> instances.
    /// </summary>
    /// <param name="nodes">The source node sequence.</param>
    /// <returns>A lazy sequence of all elements in <paramref name="nodes"/>.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="nodes"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlElement> Elements(this IEnumerable<HtmlNode> nodes)
    {
        if (nodes is null)
        {
            throw new ArgumentNullException(nameof(nodes));
        }

        return ElementsIterator(nodes);

        static IEnumerable<HtmlElement> ElementsIterator(IEnumerable<HtmlNode> source)
        {
            foreach (var node in source)
            {
                if (node is HtmlElement element)
                {
                    yield return element;
                }
            }
        }
    }

    /// <summary>
    /// Filters <paramref name="nodes"/> to only those that are <see cref="HtmlElement"/> instances
    /// with the given <paramref name="tagName"/>. The comparison is case-insensitive.
    /// </summary>
    /// <param name="nodes">The source node sequence.</param>
    /// <param name="tagName">The tag name to match.</param>
    /// <returns>A lazy sequence of matching elements.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="nodes"/> or <paramref name="tagName"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<HtmlElement> Elements(this IEnumerable<HtmlNode> nodes, string tagName)
    {
        if (nodes is null)
        {
            throw new ArgumentNullException(nameof(nodes));
        }

        if (tagName is null)
        {
            throw new ArgumentNullException(nameof(tagName));
        }

        return ElementsByTagIterator(nodes, tagName);

        static IEnumerable<HtmlElement> ElementsByTagIterator(IEnumerable<HtmlNode> source, string tag)
        {
            foreach (var node in source)
            {
                if (node is HtmlElement element &&
                    element.LocalName.Equals(tag, StringComparison.OrdinalIgnoreCase))
                {
                    yield return element;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Descendant projection from node sequences
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns all descendant nodes (in document order) for every node in <paramref name="nodes"/>,
    /// without duplicates when the input is a well-formed tree.
    /// </summary>
    /// <param name="nodes">The source node sequence.</param>
    /// <returns>A lazy sequence of all descendant nodes.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="nodes"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlNode> Descendants(this IEnumerable<HtmlNode> nodes)
    {
        if (nodes is null)
        {
            throw new ArgumentNullException(nameof(nodes));
        }

        return DescendantsIterator(nodes);

        static IEnumerable<HtmlNode> DescendantsIterator(IEnumerable<HtmlNode> source)
        {
            foreach (var node in source)
            {
                foreach (var descendant in node.Descendants())
                {
                    yield return descendant;
                }
            }
        }
    }

    /// <summary>
    /// Returns all descendant <see cref="HtmlElement"/> nodes (in document order)
    /// for every node in <paramref name="nodes"/>.
    /// </summary>
    /// <param name="nodes">The source node sequence.</param>
    /// <returns>A lazy sequence of all descendant elements.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="nodes"/> is <see langword="null"/>.</exception>
    public static IEnumerable<HtmlElement> DescendantElements(this IEnumerable<HtmlNode> nodes)
    {
        if (nodes is null)
        {
            throw new ArgumentNullException(nameof(nodes));
        }

        return DescendantElementsIterator(nodes);

        static IEnumerable<HtmlElement> DescendantElementsIterator(IEnumerable<HtmlNode> source)
        {
            foreach (var node in source)
            {
                foreach (var element in node.DescendantElements())
                {
                    yield return element;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Attribute access on element sequences
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the value of the named attribute from the first element in <paramref name="elements"/>
    /// that carries it, or <see langword="null"/> when no element has the attribute.
    /// </summary>
    /// <param name="elements">The source element sequence.</param>
    /// <param name="name">The attribute name (case-insensitive).</param>
    /// <returns>The first matching attribute value, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="elements"/> or <paramref name="name"/> is <see langword="null"/>.
    /// </exception>
    public static string? Attr(this IEnumerable<HtmlElement> elements, string name)
    {
        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        foreach (var element in elements)
        {
            var value = element.GetAttributeValue(name);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// Sets the named attribute to <paramref name="value"/> on every element in
    /// <paramref name="elements"/>.
    /// </summary>
    /// <param name="elements">The elements to modify.</param>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="elements"/>, <paramref name="name"/>, or <paramref name="value"/>
    /// is <see langword="null"/>.
    /// </exception>
    public static void Attr(this IEnumerable<HtmlElement> elements, string name, string value)
    {
        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        if (value is null)
        {
            throw new ArgumentNullException(nameof(value));
        }

        foreach (var element in elements)
        {
            element.SetAttribute(name, value);
        }
    }

    // -------------------------------------------------------------------------
    // Content aggregation on element sequences
    // -------------------------------------------------------------------------

    /// <summary>
    /// Concatenates the <see cref="HtmlNode.InnerText"/> of every element in
    /// <paramref name="elements"/> in sequence order.
    /// </summary>
    /// <param name="elements">The source element sequence.</param>
    /// <returns>The concatenated plain-text content.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="elements"/> is <see langword="null"/>.</exception>
    public static string Text(this IEnumerable<HtmlElement> elements)
    {
        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        var sb = new StringBuilder();
        foreach (var element in elements)
        {
            sb.Append(element.InnerText);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Concatenates the <see cref="HtmlNode.OuterHtml"/> of every element in
    /// <paramref name="elements"/> in sequence order.
    /// </summary>
    /// <param name="elements">The source element sequence.</param>
    /// <returns>The concatenated HTML markup of all elements including their own tags.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="elements"/> is <see langword="null"/>.</exception>
    public static string Html(this IEnumerable<HtmlElement> elements)
    {
        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        var sb = new StringBuilder();
        foreach (var element in elements)
        {
            sb.Append(element.OuterHtml);
        }

        return sb.ToString();
    }

    // -------------------------------------------------------------------------
    // Index-aware filtering
    // -------------------------------------------------------------------------

    /// <summary>
    /// Filters <paramref name="elements"/> using a predicate that receives each element and its
    /// zero-based index within the sequence.
    /// </summary>
    /// <param name="elements">The source element sequence.</param>
    /// <param name="predicate">
    /// A function that returns <see langword="true"/> for elements that should be included.
    /// The second parameter is the zero-based position of the element in <paramref name="elements"/>.
    /// </param>
    /// <returns>A lazy sequence of elements for which <paramref name="predicate"/> returned <see langword="true"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// When <paramref name="elements"/> or <paramref name="predicate"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<HtmlElement> Where(
        this IEnumerable<HtmlElement> elements,
        Func<HtmlElement, int, bool> predicate)
    {
        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        if (predicate is null)
        {
            throw new ArgumentNullException(nameof(predicate));
        }

        return WhereWithIndexIterator(elements, predicate);

        static IEnumerable<HtmlElement> WhereWithIndexIterator(
            IEnumerable<HtmlElement> source,
            Func<HtmlElement, int, bool> filter)
        {
            var index = 0;
            foreach (var element in source)
            {
                if (filter(element, index))
                {
                    yield return element;
                }

                index++;
            }
        }
    }
}
