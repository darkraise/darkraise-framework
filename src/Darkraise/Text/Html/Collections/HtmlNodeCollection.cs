using System.Collections;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Collections;

/// <summary>
/// An ordered collection of <see cref="HtmlNode"/> objects owned by a single parent node.
/// Supports indexed access, mutation, and LINQ-compatible iteration.
/// All mutation methods are thread-safe via an internal reader-writer lock.
/// </summary>
public class HtmlNodeCollection : IEnumerable<HtmlNode>, IReadOnlyList<HtmlNode>
{
    private readonly List<HtmlNode> _nodes;
    private readonly ReaderWriterLockSlim _lock;

    /// <summary>
    /// Gets or sets the node that owns this collection.
    /// Set by the parent node when the collection is attached.
    /// </summary>
    internal HtmlNode? Owner { get; set; }

    /// <summary>
    /// Initializes an empty <see cref="HtmlNodeCollection"/>.
    /// </summary>
    public HtmlNodeCollection()
    {
        _nodes = [];
        _lock = new ReaderWriterLockSlim();
    }

    /// <summary>
    /// Initializes a <see cref="HtmlNodeCollection"/> pre-populated with the provided nodes.
    /// </summary>
    /// <param name="nodes">The nodes to copy into this collection.</param>
    public HtmlNodeCollection(IEnumerable<HtmlNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        _nodes = [.. nodes];
        _lock = new ReaderWriterLockSlim();
    }

    /// <summary>Gets the number of nodes in the collection.</summary>
    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _nodes.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the node at the specified zero-based index.</summary>
    /// <param name="index">The zero-based index of the node to retrieve.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="index"/> is negative or greater than or equal to <see cref="Count"/>.
    /// </exception>
    public HtmlNode this[int index]
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _nodes[index];
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>
    /// Appends a node to the end of the collection and sets its <see cref="HtmlNode.ParentNode"/>
    /// to the collection's <see cref="Owner"/>.
    /// </summary>
    /// <param name="node">The node to add.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    public void Add(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            _nodes.Add(node);
            node.ParentNode = Owner;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes the first occurrence of the specified node from the collection.
    /// Clears <see cref="HtmlNode.ParentNode"/> on the removed node if it pointed to <see cref="Owner"/>.
    /// </summary>
    /// <param name="node">The node to remove.</param>
    /// <returns><see langword="true"/> if <paramref name="node"/> was found and removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    public bool Remove(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            var removed = _nodes.Remove(node);
            if (removed && ReferenceEquals(node.ParentNode, Owner))
            {
                node.ParentNode = null;
            }
            return removed;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes all nodes from the collection. Clears <see cref="HtmlNode.ParentNode"/> on every
    /// removed node that pointed to <see cref="Owner"/>.
    /// </summary>
    public void Clear()
    {
        _lock.EnterWriteLock();
        try
        {
            foreach (var node in _nodes)
            {
                if (ReferenceEquals(node.ParentNode, Owner))
                {
                    node.ParentNode = null;
                }
            }
            _nodes.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Determines whether the collection contains the specified node using reference equality.
    /// </summary>
    /// <param name="node">The node to locate.</param>
    /// <returns><see langword="true"/> if <paramref name="node"/> is present; otherwise <see langword="false"/>.</returns>
    public bool Contains(HtmlNode node)
    {
        _lock.EnterReadLock();
        try
        {
            return _nodes.Contains(node);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns the zero-based index of the first occurrence of the specified node,
    /// or <c>-1</c> if it is not present.
    /// </summary>
    /// <param name="node">The node to locate.</param>
    public int IndexOf(HtmlNode node)
    {
        _lock.EnterReadLock();
        try
        {
            return _nodes.IndexOf(node);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns an enumerable sequence of nodes that satisfy the given predicate.
    /// The snapshot is taken under the read lock so modifications during iteration are safe.
    /// </summary>
    /// <param name="predicate">A function to test each node.</param>
    public IEnumerable<HtmlNode> Where(Func<HtmlNode, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        _lock.EnterReadLock();
        List<HtmlNode> snapshot;
        try
        {
            snapshot = [.. _nodes];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.Where(predicate);
    }

    /// <summary>
    /// Filters the collection to nodes of the specified derived type.
    /// </summary>
    /// <typeparam name="T">The node type to filter for.</typeparam>
    public IEnumerable<T> OfType<T>()
        where T : HtmlNode
    {
        _lock.EnterReadLock();
        List<HtmlNode> snapshot;
        try
        {
            snapshot = [.. _nodes];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.OfType<T>();
    }

    /// <summary>
    /// Returns the first node that satisfies the predicate, or <see langword="null"/> if none matches.
    /// </summary>
    /// <param name="predicate">A function to test each node. When <see langword="null"/>, returns the first node.</param>
    public HtmlNode? FirstOrDefault(Func<HtmlNode, bool>? predicate = null)
    {
        _lock.EnterReadLock();
        try
        {
            return predicate is null ? _nodes.FirstOrDefault() : _nodes.FirstOrDefault(predicate);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns the last node that satisfies the predicate, or <see langword="null"/> if none matches.
    /// </summary>
    /// <param name="predicate">A function to test each node. When <see langword="null"/>, returns the last node.</param>
    public HtmlNode? LastOrDefault(Func<HtmlNode, bool>? predicate = null)
    {
        _lock.EnterReadLock();
        try
        {
            return predicate is null ? _nodes.LastOrDefault() : _nodes.LastOrDefault(predicate);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Placeholder for XPath-based node selection over this collection.
    /// Returns the nodes in this collection that match the given XPath expression.
    /// </summary>
    /// <param name="xpath">The XPath expression to evaluate.</param>
    /// <returns>
    /// A sequence of matching nodes. Currently returns an empty sequence; full XPath evaluation
    /// is implemented by the XPath engine in <c>Darkraise.Text.Html.XPath</c>.
    /// </returns>
    /// <remarks>
    /// This stub exists so that call-sites can be written now and compile without errors.
    /// The actual XPath evaluator will replace this implementation in Phase 4.
    /// </remarks>
    public IEnumerable<HtmlNode> SelectNodes(string xpath)
    {
        ArgumentNullException.ThrowIfNull(xpath);
        // Full XPath evaluation is wired in by the XPath engine layer (Phase 4).
        return [];
    }

    /// <summary>Returns an enumerator over a point-in-time snapshot of the collection.</summary>
    public IEnumerator<HtmlNode> GetEnumerator()
    {
        _lock.EnterReadLock();
        List<HtmlNode> snapshot;
        try
        {
            snapshot = [.. _nodes];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.GetEnumerator();
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
