using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Collections;

/// <summary>
/// A case-insensitive, ordered collection of <see cref="HtmlAttribute"/> objects belonging to a single
/// <see cref="HtmlElement"/>. Implements <see cref="IReadOnlyDictionary{TKey,TValue}"/> over
/// attribute-name-to-value pairs so callers can use LINQ dictionary operations without allocating
/// a separate dictionary.
/// All mutation methods are thread-safe via an internal reader-writer lock.
/// </summary>
public class HtmlAttributeCollection : IEnumerable<HtmlAttribute>, IReadOnlyDictionary<string, string>
{
    /// <summary>
    /// Preserves insertion order while allowing O(1) key lookup.
    /// Key: lower-cased attribute name. Value: the attribute object.
    /// </summary>
    private readonly Dictionary<string, HtmlAttribute> _dict;

    /// <summary>Insertion-ordered list of keys, used for stable enumeration.</summary>
    private readonly List<string> _order;

    private readonly ReaderWriterLockSlim _lock;

    /// <summary>
    /// Gets or sets the element that owns this collection.
    /// Set by the parent element when the collection is attached.
    /// </summary>
    internal HtmlElement? OwnerElement { get; set; }

    /// <summary>
    /// Initializes an empty <see cref="HtmlAttributeCollection"/>.
    /// </summary>
    public HtmlAttributeCollection()
    {
        _dict = new Dictionary<string, HtmlAttribute>(StringComparer.OrdinalIgnoreCase);
        _order = [];
        _lock = new ReaderWriterLockSlim();
    }

    /// <summary>
    /// Initializes an <see cref="HtmlAttributeCollection"/> pre-populated with the provided attributes.
    /// </summary>
    /// <param name="attributes">The attributes to copy into this collection.</param>
    public HtmlAttributeCollection(IEnumerable<HtmlAttribute> attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        _dict = new Dictionary<string, HtmlAttribute>(StringComparer.OrdinalIgnoreCase);
        _order = [];
        _lock = new ReaderWriterLockSlim();

        foreach (var attr in attributes)
        {
            var key = attr.Name.ToLowerInvariant();
            if (!_dict.ContainsKey(key))
            {
                _dict[key] = attr;
                _order.Add(key);
            }
        }
    }

    // -------------------------------------------------------------------------
    // IReadOnlyDictionary<string, string> surface
    // -------------------------------------------------------------------------

    /// <summary>Gets the number of attributes in the collection.</summary>
    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _dict.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets an ordered sequence of attribute names (lower-cased).</summary>
    public IEnumerable<string> Keys
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return [.. _order];
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets an ordered sequence of attribute values.</summary>
    public IEnumerable<string> Values
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _order.Select(k => _dict[k].Value).ToList();
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>
    /// Gets or sets the value of the attribute with the specified name (case-insensitive).
    /// The getter returns <see langword="null"/> when the attribute does not exist.
    /// The setter calls <see cref="Add(string, string)"/> which upserts the attribute.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    public string? this[string name]
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _dict.TryGetValue(name, out var attr) ? attr.Value : null;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
        set => Add(name, value ?? string.Empty);
    }

    // IReadOnlyDictionary explicit indexer (non-nullable return required by interface)
    string IReadOnlyDictionary<string, string>.this[string key]
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _dict[key].Value;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Mutation methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Adds a new attribute with the given name and value, or updates the value if an attribute
    /// with that name already exists (case-insensitive comparison).
    /// </summary>
    /// <param name="name">The attribute name. Must not be <see langword="null"/> or empty.</param>
    /// <param name="value">The attribute value.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or whitespace.</exception>
    public void Add(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _lock.EnterWriteLock();
        try
        {
            if (_dict.TryGetValue(name, out var existing))
            {
                existing.Value = value;
            }
            else
            {
                var attr = new HtmlAttribute(name, value) { OwnerElement = OwnerElement };
                _dict[name] = attr;
                _order.Add(name.ToLowerInvariant());
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Adds the specified <see cref="HtmlAttribute"/> to the collection, or updates the value of an
    /// existing attribute with the same name.
    /// </summary>
    /// <param name="attribute">The attribute to add.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="attribute"/> is <see langword="null"/>.</exception>
    public void Add(HtmlAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        Add(attribute.Name, attribute.Value);
    }

    /// <summary>
    /// Removes the attribute with the specified name from the collection (case-insensitive).
    /// </summary>
    /// <param name="name">The attribute name to remove.</param>
    /// <returns><see langword="true"/> if the attribute was found and removed; otherwise <see langword="false"/>.</returns>
    public bool Remove(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _lock.EnterWriteLock();
        try
        {
            if (!_dict.Remove(name, out _))
            {
                return false;
            }

            var lower = name.ToLowerInvariant();
            _order.Remove(lower);
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Removes all attributes from the collection.</summary>
    public void Clear()
    {
        _lock.EnterWriteLock();
        try
        {
            _dict.Clear();
            _order.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    // -------------------------------------------------------------------------
    // Query methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Determines whether an attribute with the given name exists (case-insensitive).
    /// </summary>
    /// <param name="name">The attribute name to look for.</param>
    public bool ContainsKey(string name)
    {
        _lock.EnterReadLock();
        try
        {
            return _dict.ContainsKey(name);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Attempts to retrieve the value of the attribute with the given name.
    /// </summary>
    /// <param name="name">The attribute name (case-insensitive).</param>
    /// <param name="value">
    /// When this method returns <see langword="true"/>, contains the attribute value;
    /// otherwise <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> if the attribute exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetValue(string name, [MaybeNullWhen(false)] out string value)
    {
        _lock.EnterReadLock();
        try
        {
            if (_dict.TryGetValue(name, out var attr))
            {
                value = attr.Value;
                return true;
            }
            value = null;
            return false;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Retrieves the <see cref="HtmlAttribute"/> object for the given name, or <see langword="null"/>
    /// if no such attribute exists.
    /// </summary>
    /// <param name="name">The attribute name (case-insensitive).</param>
    public HtmlAttribute? GetAttribute(string name)
    {
        _lock.EnterReadLock();
        try
        {
            return _dict.TryGetValue(name, out var attr) ? attr : null;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    // -------------------------------------------------------------------------
    // Enumeration
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns an enumerator over a point-in-time snapshot of the attributes in insertion order.
    /// </summary>
    public IEnumerator<HtmlAttribute> GetEnumerator()
    {
        _lock.EnterReadLock();
        List<HtmlAttribute> snapshot;
        try
        {
            snapshot = _order.Select(k => _dict[k]).ToList();
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.GetEnumerator();
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Returns an enumerator over key-value pairs (attribute name, attribute value) in insertion order.
    /// Required by <see cref="IReadOnlyDictionary{TKey,TValue}"/>.
    /// </summary>
    IEnumerator<KeyValuePair<string, string>> IEnumerable<KeyValuePair<string, string>>.GetEnumerator()
    {
        _lock.EnterReadLock();
        List<KeyValuePair<string, string>> snapshot;
        try
        {
            snapshot = _order.Select(k => new KeyValuePair<string, string>(k, _dict[k].Value)).ToList();
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.GetEnumerator();
    }
}
