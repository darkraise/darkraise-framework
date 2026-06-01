using System.Collections;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Collections;

/// <summary>
/// A live, ordered list of the direct child nodes of a single parent <see cref="HtmlNode"/>.
/// Unlike a snapshot collection, mutations to this list are immediately reflected in the parent node's
/// internal state. This is the collection exposed by <see cref="HtmlNode.ChildNodes"/>.
/// All public operations are thread-safe via an internal reader-writer lock.
/// </summary>
public sealed class HtmlChildNodeList : IEnumerable<HtmlNode>, IReadOnlyList<HtmlNode>
{
    private readonly List<HtmlNode> _children;
    private readonly ReaderWriterLockSlim _lock;

    /// <summary>
    /// Gets the node that is the parent of all children in this list.
    /// </summary>
    public HtmlNode ParentNode { get; }

    /// <summary>
    /// Initializes a new <see cref="HtmlChildNodeList"/> bound to the specified parent node.
    /// </summary>
    /// <param name="parentNode">The node that owns this child list.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="parentNode"/> is <see langword="null"/>.</exception>
    public HtmlChildNodeList(HtmlNode parentNode)
    {
        ArgumentNullException.ThrowIfNull(parentNode);
        ParentNode = parentNode;
        _children = [];
        _lock = new ReaderWriterLockSlim();
    }

    // -------------------------------------------------------------------------
    // IReadOnlyList<HtmlNode> surface
    // -------------------------------------------------------------------------

    /// <summary>Gets the number of child nodes.</summary>
    public int Count
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _children.Count;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Gets the child node at the specified zero-based index.</summary>
    /// <param name="index">The zero-based index of the child to retrieve.</param>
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
                return _children[index];
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Mutation methods — changes are immediately live in the parent
    // -------------------------------------------------------------------------

    /// <summary>
    /// Appends a node as the last child of <see cref="ParentNode"/>.
    /// Sets <see cref="HtmlNode.ParentNode"/> and updates the previous sibling links.
    /// </summary>
    /// <param name="node">The node to append.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="HtmlDomException">Thrown when <paramref name="node"/> already has a different parent.</exception>
    public void Append(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            EnsureNotAlreadyParented(node);
            AttachNode(node, _children.Count);
            _children.Add(node);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Prepends a node as the first child of <see cref="ParentNode"/>.
    /// </summary>
    /// <param name="node">The node to prepend.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="HtmlDomException">Thrown when <paramref name="node"/> already has a different parent.</exception>
    public void Prepend(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            EnsureNotAlreadyParented(node);
            _children.Insert(0, node);
            AttachNode(node, 0);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Inserts a node at the specified index, shifting subsequent children to the right.
    /// </summary>
    /// <param name="index">The zero-based index at which to insert.</param>
    /// <param name="node">The node to insert.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="index"/> is out of range.
    /// </exception>
    /// <exception cref="HtmlDomException">Thrown when <paramref name="node"/> already has a different parent.</exception>
    public void Insert(int index, HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            EnsureNotAlreadyParented(node);
            _children.Insert(index, node);
            AttachNode(node, index);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Inserts <paramref name="newNode"/> immediately before <paramref name="referenceNode"/> in the child list.
    /// </summary>
    /// <param name="newNode">The node to insert.</param>
    /// <param name="referenceNode">The existing child before which the new node is placed.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="newNode"/> or <paramref name="referenceNode"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlDomException">
    /// Thrown when <paramref name="referenceNode"/> is not a direct child of <see cref="ParentNode"/>,
    /// or when <paramref name="newNode"/> already has a different parent.
    /// </exception>
    public void InsertBefore(HtmlNode newNode, HtmlNode referenceNode)
    {
        ArgumentNullException.ThrowIfNull(newNode);
        ArgumentNullException.ThrowIfNull(referenceNode);

        _lock.EnterWriteLock();
        try
        {
            var idx = _children.IndexOf(referenceNode);
            if (idx < 0)
            {
                throw new HtmlDomException(
                    $"The reference node '{referenceNode.NodeName}' is not a child of '{ParentNode.NodeName}'."
                );
            }
            EnsureNotAlreadyParented(newNode);
            _children.Insert(idx, newNode);
            AttachNode(newNode, idx);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Inserts <paramref name="newNode"/> immediately after <paramref name="referenceNode"/> in the child list.
    /// </summary>
    /// <param name="newNode">The node to insert.</param>
    /// <param name="referenceNode">The existing child after which the new node is placed.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="newNode"/> or <paramref name="referenceNode"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlDomException">
    /// Thrown when <paramref name="referenceNode"/> is not a direct child of <see cref="ParentNode"/>,
    /// or when <paramref name="newNode"/> already has a different parent.
    /// </exception>
    public void InsertAfter(HtmlNode newNode, HtmlNode referenceNode)
    {
        ArgumentNullException.ThrowIfNull(newNode);
        ArgumentNullException.ThrowIfNull(referenceNode);

        _lock.EnterWriteLock();
        try
        {
            var idx = _children.IndexOf(referenceNode);
            if (idx < 0)
            {
                throw new HtmlDomException(
                    $"The reference node '{referenceNode.NodeName}' is not a child of '{ParentNode.NodeName}'."
                );
            }
            EnsureNotAlreadyParented(newNode);
            var insertAt = idx + 1;
            _children.Insert(insertAt, newNode);
            AttachNode(newNode, insertAt);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes the specified node from the child list and clears its parent/sibling links.
    /// </summary>
    /// <param name="node">The child node to remove.</param>
    /// <returns><see langword="true"/> if the node was found and removed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    public bool Remove(HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        _lock.EnterWriteLock();
        try
        {
            var removed = _children.Remove(node);
            if (removed)
            {
                DetachNode(node);
                UpdateSiblingLinks();
            }
            return removed;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes the child at the specified zero-based index.
    /// </summary>
    /// <param name="index">The zero-based index of the child to remove.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is out of range.</exception>
    public void RemoveAt(int index)
    {
        _lock.EnterWriteLock();
        try
        {
            var node = _children[index];
            _children.RemoveAt(index);
            DetachNode(node);
            UpdateSiblingLinks();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Removes all child nodes from the list, clearing parent and sibling links on each.
    /// </summary>
    public void Clear()
    {
        _lock.EnterWriteLock();
        try
        {
            foreach (var node in _children)
            {
                DetachNode(node);
            }
            _children.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    // -------------------------------------------------------------------------
    // Read-only query methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Determines whether the specified node is a direct child of <see cref="ParentNode"/>.
    /// </summary>
    /// <param name="node">The node to locate.</param>
    public bool Contains(HtmlNode node)
    {
        _lock.EnterReadLock();
        try
        {
            return _children.Contains(node);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns the zero-based index of the specified child node, or <c>-1</c> if not found.
    /// </summary>
    /// <param name="node">The child node to locate.</param>
    public int IndexOf(HtmlNode node)
    {
        _lock.EnterReadLock();
        try
        {
            return _children.IndexOf(node);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>
    /// Returns a live view of only the direct child elements (nodes of type <see cref="HtmlElement"/>).
    /// The returned collection is computed from the current state each time it is enumerated.
    /// </summary>
    public IEnumerable<HtmlElement> Elements()
    {
        _lock.EnterReadLock();
        List<HtmlNode> snapshot;
        try
        {
            snapshot = [.. _children];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.OfType<HtmlElement>();
    }

    /// <summary>
    /// Returns the first child node, or <see langword="null"/> if the list is empty.
    /// This is the live equivalent of the DOM <c>firstChild</c> property.
    /// </summary>
    public HtmlNode? FirstChild
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _children.Count > 0 ? _children[0] : null;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>
    /// Returns the last child node, or <see langword="null"/> if the list is empty.
    /// This is the live equivalent of the DOM <c>lastChild</c> property.
    /// </summary>
    public HtmlNode? LastChild
    {
        get
        {
            _lock.EnterReadLock();
            try
            {
                return _children.Count > 0 ? _children[_children.Count - 1] : null;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Enumeration
    // -------------------------------------------------------------------------

    /// <summary>Returns an enumerator over a point-in-time snapshot of the child list.</summary>
    public IEnumerator<HtmlNode> GetEnumerator()
    {
        _lock.EnterReadLock();
        List<HtmlNode> snapshot;
        try
        {
            snapshot = [.. _children];
        }
        finally
        {
            _lock.ExitReadLock();
        }

        return snapshot.GetEnumerator();
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Wires up <see cref="HtmlNode.ParentNode"/> on the newly inserted node.
    /// Called while the write lock is already held.
    /// </summary>
    private void AttachNode(HtmlNode node, int insertedAt)
    {
        _ = insertedAt; // position already reflected in _children by caller
        node.ParentNode = ParentNode;
    }

    /// <summary>
    /// Clears <see cref="HtmlNode.ParentNode"/> and sibling links on a node being removed.
    /// Called while the write lock is already held.
    /// </summary>
    private static void DetachNode(HtmlNode node)
    {
        node.ParentNode = null;
        node.PreviousSibling = null;
        node.NextSibling = null;
    }

    /// <summary>
    /// Rebuilds <see cref="HtmlNode.PreviousSibling"/> and <see cref="HtmlNode.NextSibling"/> for
    /// all children after any structural mutation.
    /// Called while the write lock is already held.
    /// </summary>
    private void UpdateSiblingLinks()
    {
        for (var i = 0; i < _children.Count; i++)
        {
            _children[i].PreviousSibling = i > 0 ? _children[i - 1] : null;
            _children[i].NextSibling = i < _children.Count - 1 ? _children[i + 1] : null;
        }
    }

    /// <summary>
    /// Throws <see cref="HtmlDomException"/> if <paramref name="node"/> already belongs to a
    /// different parent. A node that has no parent (or whose parent is the same as this list's owner)
    /// is allowed, supporting re-insertion within the same parent.
    /// Called while the write lock is already held.
    /// </summary>
    private void EnsureNotAlreadyParented(HtmlNode node)
    {
        if (node.ParentNode is not null && !ReferenceEquals(node.ParentNode, ParentNode))
        {
            throw new HtmlDomException($"Node '{node.NodeName}' already belongs to a different parent. Remove it first.");
        }
    }
}
