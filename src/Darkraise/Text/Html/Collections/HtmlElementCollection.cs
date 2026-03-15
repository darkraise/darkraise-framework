using System.Collections;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Collections;

/// <summary>
/// An ordered collection of <see cref="HtmlElement"/> objects.
/// Wraps an <see cref="HtmlNodeCollection"/> and enforces that only element nodes are stored,
/// providing a typed indexer and element-specific query methods without duplicating thread-safety logic.
/// </summary>
public class HtmlElementCollection : IEnumerable<HtmlElement>, IReadOnlyList<HtmlElement>
{
    private readonly HtmlNodeCollection _inner;

    /// <summary>
    /// Gets or sets the node that owns this collection.
    /// Propagated to the underlying <see cref="HtmlNodeCollection"/>.
    /// </summary>
    internal HtmlNode? Owner
    {
        get => _inner.Owner;
        set => _inner.Owner = value;
    }

    /// <summary>
    /// Initializes an empty <see cref="HtmlElementCollection"/>.
    /// </summary>
    public HtmlElementCollection()
    {
        _inner = new HtmlNodeCollection();
    }

    /// <summary>
    /// Initializes an <see cref="HtmlElementCollection"/> pre-populated with the provided elements.
    /// </summary>
    /// <param name="elements">The elements to copy into this collection.</param>
    public HtmlElementCollection(IEnumerable<HtmlElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _inner = new HtmlNodeCollection(elements);
    }

    // -------------------------------------------------------------------------
    // IReadOnlyList<HtmlElement> surface
    // -------------------------------------------------------------------------

    /// <summary>Gets the number of elements in the collection.</summary>
    public int Count => _inner.Count;

    /// <summary>Gets the element at the specified zero-based index.</summary>
    /// <param name="index">The zero-based index of the element to retrieve.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="index"/> is negative or greater than or equal to <see cref="Count"/>.
    /// </exception>
    public HtmlElement this[int index] => (HtmlElement)_inner[index];

    // -------------------------------------------------------------------------
    // Mutation methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Appends an element to the end of the collection.
    /// </summary>
    /// <param name="element">The element to add.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="element"/> is <see langword="null"/>.</exception>
    public void Add(HtmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        _inner.Add(element);
    }

    /// <summary>
    /// Removes the first occurrence of the specified element from the collection.
    /// </summary>
    /// <param name="element">The element to remove.</param>
    /// <returns><see langword="true"/> if the element was found and removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="element"/> is <see langword="null"/>.</exception>
    public bool Remove(HtmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return _inner.Remove(element);
    }

    /// <summary>
    /// Removes all elements from the collection.
    /// </summary>
    public void Clear() => _inner.Clear();

    /// <summary>
    /// Determines whether the collection contains the specified element using reference equality.
    /// </summary>
    /// <param name="element">The element to locate.</param>
    public bool Contains(HtmlElement element) => _inner.Contains(element);

    /// <summary>
    /// Returns the zero-based index of the first occurrence of the specified element,
    /// or <c>-1</c> if it is not present.
    /// </summary>
    /// <param name="element">The element to locate.</param>
    public int IndexOf(HtmlElement element) => _inner.IndexOf(element);

    // -------------------------------------------------------------------------
    // Element-specific query methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns elements that match the given predicate.
    /// </summary>
    /// <param name="predicate">A function to test each element.</param>
    public IEnumerable<HtmlElement> Where(Func<HtmlElement, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return _inner.OfType<HtmlElement>().Where(predicate);
    }

    /// <summary>
    /// Returns the first element with the specified tag name (case-insensitive),
    /// or <see langword="null"/> if none is found.
    /// </summary>
    /// <param name="tagName">The HTML tag name to search for, e.g. <c>"div"</c>.</param>
    public HtmlElement? GetByTagName(string tagName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tagName);
        return _inner.OfType<HtmlElement>().FirstOrDefault(e => e.TagName.Equals(tagName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns all elements with the specified tag name (case-insensitive).
    /// </summary>
    /// <param name="tagName">The HTML tag name to search for, e.g. <c>"span"</c>.</param>
    public IEnumerable<HtmlElement> GetAllByTagName(string tagName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tagName);
        return _inner.OfType<HtmlElement>().Where(e => e.TagName.Equals(tagName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns the first element that has the specified CSS class in its <c>class</c> attribute,
    /// or <see langword="null"/> if none is found.
    /// </summary>
    /// <param name="className">A single CSS class name (without the leading dot).</param>
    public HtmlElement? GetByClass(string className)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        return _inner.OfType<HtmlElement>().FirstOrDefault(e => HasClass(e, className));
    }

    /// <summary>
    /// Returns all elements that have the specified CSS class in their <c>class</c> attribute.
    /// </summary>
    /// <param name="className">A single CSS class name (without the leading dot).</param>
    public IEnumerable<HtmlElement> GetAllByClass(string className)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        return _inner.OfType<HtmlElement>().Where(e => HasClass(e, className));
    }

    /// <summary>
    /// Returns the first element with the specified <c>id</c> attribute value (case-sensitive),
    /// or <see langword="null"/> if none is found.
    /// </summary>
    /// <param name="id">The id attribute value to search for.</param>
    public HtmlElement? GetById(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return _inner.OfType<HtmlElement>().FirstOrDefault(e => e.GetAttributeValue("id") == id);
    }

    /// <summary>
    /// Returns the first element that satisfies the predicate, or <see langword="null"/>.
    /// </summary>
    /// <param name="predicate">A function to test each element. When <see langword="null"/>, returns the first element.</param>
    public HtmlElement? FirstOrDefault(Func<HtmlElement, bool>? predicate = null)
    {
        var elements = _inner.OfType<HtmlElement>();
        return predicate is null ? elements.FirstOrDefault() : elements.FirstOrDefault(predicate);
    }

    /// <summary>
    /// Returns the last element that satisfies the predicate, or <see langword="null"/>.
    /// </summary>
    /// <param name="predicate">A function to test each element. When <see langword="null"/>, returns the last element.</param>
    public HtmlElement? LastOrDefault(Func<HtmlElement, bool>? predicate = null)
    {
        var elements = _inner.OfType<HtmlElement>();
        return predicate is null ? elements.LastOrDefault() : elements.LastOrDefault(predicate);
    }

    /// <summary>
    /// Placeholder for XPath-based element selection over this collection.
    /// Returns the elements in this collection that match the given XPath expression.
    /// Full XPath evaluation is implemented by the XPath engine in Phase 4.
    /// </summary>
    /// <param name="xpath">The XPath expression to evaluate.</param>
    public IEnumerable<HtmlElement> SelectElements(string xpath)
    {
        ArgumentNullException.ThrowIfNull(xpath);
        return _inner.SelectNodes(xpath).OfType<HtmlElement>();
    }

    // -------------------------------------------------------------------------
    // Enumeration
    // -------------------------------------------------------------------------

    /// <summary>Returns an enumerator over a point-in-time snapshot of the elements.</summary>
    public IEnumerator<HtmlElement> GetEnumerator() => _inner.OfType<HtmlElement>().GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private static bool HasClass(HtmlElement element, string className)
    {
        var classValue = element.GetAttributeValue("class");
        if (classValue is null)
        {
            return false;
        }

        return classValue
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(c => c.Equals(className, StringComparison.Ordinal));
    }
}
