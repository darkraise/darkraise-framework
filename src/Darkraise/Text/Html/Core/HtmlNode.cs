namespace Darkraise.Text.Html.Core;

/// <summary>
/// Abstract base class for all nodes in an HTML document object model (DOM) tree.
/// </summary>
public abstract class HtmlNode
{
    // Doubly-linked list pointers maintained by the parent.
    internal HtmlNode? _previousSibling;
    internal HtmlNode? _nextSibling;
    internal HtmlNode? _firstChild;
    internal HtmlNode? _lastChild;
    internal HtmlNode? _parentNode;
    internal HtmlDocument? _ownerDocument;

    // Child count kept in sync by the mutation helpers below.
    private int _childCount;

    /// <summary>The web runtime's own data for this node (its style, box or script wrapper); the DOM never reads it.</summary>
    internal object? RuntimeData;

    /// <summary>Where the parser read this node from; unknown for a node created in code.</summary>
    internal HtmlSourcePosition SourcePosition;

    /// <summary>The observer of this node's document, or null.</summary>
    internal IHtmlMutationObserver? Observer => (this as HtmlDocument ?? OwnerDocument)?.MutationObserver;

    // -------------------------------------------------------------------------
    // Identity
    // -------------------------------------------------------------------------

    /// <summary>Gets the type of this node.</summary>
    public abstract HtmlNodeType NodeType { get; }

    /// <summary>
    /// Gets the qualified name of this node.
    /// <list type="bullet">
    ///   <item><description><see cref="HtmlElement"/>: the upper-case tag name.</description></item>
    ///   <item><description><see cref="HtmlTextNode"/>: the literal string <c>#text</c>.</description></item>
    ///   <item><description><see cref="HtmlComment"/>: the literal string <c>#comment</c>.</description></item>
    ///   <item><description><see cref="HtmlDocument"/>: the literal string <c>#document</c>.</description></item>
    ///   <item><description><see cref="HtmlDocumentType"/>: the doctype name.</description></item>
    ///   <item><description><see cref="HtmlAttribute"/>: the attribute name.</description></item>
    /// </list>
    /// </summary>
    public abstract string NodeName { get; }

    /// <summary>
    /// Gets or sets the value of this node, if applicable.
    /// Returns <see langword="null"/> for nodes that do not carry a value (e.g. <see cref="HtmlElement"/>).
    /// </summary>
    public abstract string? NodeValue { get; set; }

    // -------------------------------------------------------------------------
    // Tree relationships
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the parent node of this node, or <see langword="null"/> if the node is the root.
    /// The internal setter is used by collection helpers to maintain tree linkage.
    /// </summary>
    public HtmlNode? ParentNode
    {
        get => _parentNode;
        internal set => _parentNode = value;
    }

    /// <summary>
    /// Gets the <see cref="HtmlDocument"/> that owns this node, or <see langword="null"/> for detached nodes
    /// and for the document itself. An <see cref="HtmlAttribute"/> belongs to the document of its owner element.
    /// </summary>
    public virtual HtmlDocument? OwnerDocument => _ownerDocument;

    /// <summary>Gets the first child node, or <see langword="null"/> if this node has no children.</summary>
    public HtmlNode? FirstChild => _firstChild;

    /// <summary>Gets the last child node, or <see langword="null"/> if this node has no children.</summary>
    public HtmlNode? LastChild => _lastChild;

    /// <summary>
    /// Gets the immediately following sibling node, or <see langword="null"/>.
    /// The internal setter is used by collection helpers to maintain sibling linkage.
    /// </summary>
    public HtmlNode? NextSibling
    {
        get => _nextSibling;
        internal set => _nextSibling = value;
    }

    /// <summary>
    /// Gets the immediately preceding sibling node, or <see langword="null"/>.
    /// The internal setter is used by collection helpers to maintain sibling linkage.
    /// </summary>
    public HtmlNode? PreviousSibling
    {
        get => _previousSibling;
        internal set => _previousSibling = value;
    }

    /// <summary>
    /// Gets a live, ordered enumeration of all direct child nodes.
    /// </summary>
    public IEnumerable<HtmlNode> ChildNodes
    {
        get
        {
            var node = _firstChild;
            while (node is not null)
            {
                yield return node;
                node = node._nextSibling;
            }
        }
    }

    /// <summary>Gets the number of direct child nodes.</summary>
    public int ChildCount => _childCount;

    /// <summary>Returns <see langword="true"/> if this node has at least one child node.</summary>
    public bool HasChildNodes => _firstChild is not null;

    // -------------------------------------------------------------------------
    // Content
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the concatenated text content of this node and all its descendants,
    /// with HTML markup stripped.
    /// </summary>
    public abstract string InnerText { get; }

    /// <summary>
    /// Gets the HTML markup representing the content of this node (its children),
    /// not including the node's own opening and closing tags. Text and attribute values are escaped, except text
    /// inside raw-text elements such as <c>script</c>; a tree of any nesting depth is written.
    /// </summary>
    public abstract string InnerHtml { get; }

    /// <summary>
    /// Gets the full HTML markup representing this node and all its descendants,
    /// including its own opening and closing tags. Text and attribute values are escaped, except text inside
    /// <c>script</c>, <c>style</c> and <c>xmp</c>; a tree of any nesting depth is written.
    /// </summary>
    public abstract string OuterHtml { get; }

    // -------------------------------------------------------------------------
    // Mutation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Appends <paramref name="newChild"/> as the last child of this node.
    /// If <paramref name="newChild"/> already belongs to a parent, it is first removed from that parent.
    /// </summary>
    /// <param name="newChild">The node to append.</param>
    /// <returns>The appended node.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="newChild"/> is <see langword="null"/>.</exception>
    /// <exception cref="HtmlDomException">
    /// When <paramref name="newChild"/> is this node or an ancestor, or either node is an <see cref="HtmlAttribute"/>.
    /// </exception>
    public HtmlNode AppendChild(HtmlNode newChild)
    {
        ArgumentNullException.ThrowIfNull(newChild);

        ValidateInsertion(newChild);
        if (newChild is HtmlDocumentFragment fragment)
        {
            MoveChildrenOf(fragment, before: null);
            return newChild;
        }

        newChild._parentNode?.RemoveChild(newChild);
        AdoptNode(newChild);
        Observer?.Changing(this);

        if (_lastChild is null)
        {
            _firstChild = newChild;
            _lastChild = newChild;
            newChild._previousSibling = null;
            newChild._nextSibling = null;
        }
        else
        {
            _lastChild._nextSibling = newChild;
            newChild._previousSibling = _lastChild;
            newChild._nextSibling = null;
            _lastChild = newChild;
        }

        newChild._parentNode = this;
        _childCount++;
        ChildMoved(newChild);
        Observer?.ChildInserted(this, newChild);
        return newChild;
    }

    /// <summary>
    /// Inserts <paramref name="newChild"/> before <paramref name="referenceChild"/> in this node's child list.
    /// If <paramref name="referenceChild"/> is <see langword="null"/>, the node is appended at the end.
    /// </summary>
    /// <param name="newChild">The node to insert.</param>
    /// <param name="referenceChild">The existing child before which <paramref name="newChild"/> is inserted.</param>
    /// <returns>The inserted node.</returns>
    public HtmlNode InsertBefore(HtmlNode newChild, HtmlNode? referenceChild)
    {
        ArgumentNullException.ThrowIfNull(newChild);

        if (referenceChild is null)
        {
            return AppendChild(newChild);
        }

        if (!ReferenceEquals(referenceChild._parentNode, this))
        {
            throw new HtmlDomException("The reference child is not a child of this node.");
        }

        ValidateInsertion(newChild);
        if (newChild is HtmlDocumentFragment fragment)
        {
            MoveChildrenOf(fragment, referenceChild);
            return newChild;
        }

        newChild._parentNode?.RemoveChild(newChild);
        AdoptNode(newChild);
        Observer?.Changing(this);

        var prev = referenceChild._previousSibling;
        newChild._nextSibling = referenceChild;
        newChild._previousSibling = prev;
        referenceChild._previousSibling = newChild;

        if (prev is null)
        {
            _firstChild = newChild;
        }
        else
        {
            prev._nextSibling = newChild;
        }

        newChild._parentNode = this;
        _childCount++;
        ChildMoved(newChild);
        Observer?.ChildInserted(this, newChild);
        return newChild;
    }

    /// <summary>
    /// Removes <paramref name="child"/> from this node's child list.
    /// </summary>
    /// <param name="child">The child node to remove.</param>
    /// <returns>The removed node.</returns>
    /// <exception cref="HtmlDomException">When <paramref name="child"/> is not a child of this node.</exception>
    public HtmlNode RemoveChild(HtmlNode child)
    {
        ArgumentNullException.ThrowIfNull(child);

        if (!ReferenceEquals(child._parentNode, this))
        {
            throw new HtmlDomException("The node to remove is not a child of this node.");
        }

        Observer?.Changing(this);
        var prev = child._previousSibling;
        var next = child._nextSibling;

        if (prev is not null)
        {
            prev._nextSibling = next;
        }
        else
        {
            _firstChild = next;
        }

        if (next is not null)
        {
            next._previousSibling = prev;
        }
        else
        {
            _lastChild = prev;
        }

        child._parentNode = null;
        child._previousSibling = null;
        child._nextSibling = null;
        _childCount--;
        ChildMoved(child);
        Observer?.ChildRemoved(this, child, prev);
        return child;
    }

    /// <summary>
    /// Replaces <paramref name="oldChild"/> with <paramref name="newChild"/> in this node's child list.
    /// </summary>
    /// <param name="newChild">The replacement node.</param>
    /// <param name="oldChild">The child to be replaced.</param>
    /// <returns>The removed old child.</returns>
    public HtmlNode ReplaceChild(HtmlNode newChild, HtmlNode oldChild)
    {
        ArgumentNullException.ThrowIfNull(newChild);

        ArgumentNullException.ThrowIfNull(oldChild);

        if (!ReferenceEquals(oldChild._parentNode, this))
        {
            throw new HtmlDomException("The old child is not a child of this node.");
        }

        InsertBefore(newChild, oldChild);
        RemoveChild(oldChild);
        return oldChild;
    }

    // -------------------------------------------------------------------------
    // Cloning
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a copy of this node.
    /// </summary>
    /// <param name="deep">
    /// When <see langword="true"/>, the entire subtree is cloned recursively.
    /// When <see langword="false"/>, only this node is cloned without children.
    /// </param>
    public abstract HtmlNode Clone(bool deep = true);

    // -------------------------------------------------------------------------
    // Traversal
    // -------------------------------------------------------------------------

    /// <summary>
    /// Enumerates all ancestor nodes, starting from the immediate parent and moving toward the root.
    /// </summary>
    public IEnumerable<HtmlNode> Ancestors()
    {
        var node = _parentNode;
        while (node is not null)
        {
            yield return node;
            node = node._parentNode;
        }
    }

    /// <summary>
    /// Enumerates all descendant nodes in document order (depth-first, pre-order).
    /// </summary>
    public IEnumerable<HtmlNode> Descendants()
    {
        var node = _firstChild;
        while (node is not null)
        {
            yield return node;

            if (node._firstChild is not null)
            {
                node = node._firstChild;
            }
            else
            {
                while (node is not null && !ReferenceEquals(node, this))
                {
                    if (node._nextSibling is not null)
                    {
                        node = node._nextSibling;
                        break;
                    }

                    node = node._parentNode;
                }

                if (node is null || ReferenceEquals(node, this))
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Enumerates all descendant <see cref="HtmlElement"/> nodes in document order.
    /// </summary>
    public IEnumerable<HtmlElement> DescendantElements()
    {
        foreach (var node in Descendants())
        {
            if (node is HtmlElement element)
            {
                yield return element;
            }
        }
    }

    // -------------------------------------------------------------------------
    // XPath queries
    // -------------------------------------------------------------------------

    /// <summary>
    /// Selects all nodes matching the given XPath 1.0 expression relative to this node.
    /// </summary>
    /// <param name="xpath">
    /// An XPath 1.0 expression. Must not be <see langword="null"/>.
    /// </param>
    /// <returns>
    /// A (possibly empty) read-only list of <see cref="HtmlNode"/> instances that matched
    /// the expression.  When the expression evaluates to a non-node-set value, an empty list
    /// is returned.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public virtual IReadOnlyList<HtmlNode> SelectNodes(string xpath) => XPath.XPathEvaluator.Default.SelectNodes(xpath, this);

    /// <summary>
    /// Selects the first node matching the given XPath 1.0 expression relative to this node,
    /// or <see langword="null"/> if no node matches.
    /// </summary>
    /// <param name="xpath">
    /// An XPath 1.0 expression. Must not be <see langword="null"/>.
    /// </param>
    /// <returns>
    /// The first matching <see cref="HtmlNode"/>, or <see langword="null"/> when the result
    /// is empty or the expression does not evaluate to a node-set.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="xpath"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlException">
    /// Thrown when the expression cannot be parsed or evaluation fails.
    /// </exception>
    public virtual HtmlNode? SelectSingleNode(string xpath) => XPath.XPathEvaluator.Default.SelectSingleNode(xpath, this);

    // -------------------------------------------------------------------------
    // Internal helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Sets the owner document for this node and all its descendants, and that document's
    /// <see cref="HtmlDocument.ContentsDocument"/> for the contents of the templates among them.
    /// </summary>
    internal void SetOwnerDocument(HtmlDocument? document)
    {
        // Iterative traversal to avoid stack overflow on deeply nested trees
        var contentsDocument = document?.ContentsDocument ?? document;
        var stack = new Stack<(HtmlNode Node, HtmlDocument? Document)>();
        stack.Push((this, document));
        while (stack.Count > 0)
        {
            var (current, owner) = stack.Pop();
            current._ownerDocument = owner;
            // All of a content is of one document, so a template that moves within a page's costs nothing for what it holds.
            if (
                current is HtmlElement { CreatedTemplateContent: { } content }
                && !ReferenceEquals(content._ownerDocument, contentsDocument)
            )
            {
                stack.Push((content, contentsDocument));
            }

            if (current is HtmlElement { ShadowRoot: { } shadow })
            {
                stack.Push((shadow, owner));
                if (owner is not null)
                {
                    owner.HasShadowTrees = true;
                }
            }

            var child = current._firstChild;
            while (child is not null)
            {
                stack.Push((child, owner));
                child = child._nextSibling;
            }
        }
    }

    // Which nodes the slots of a shadow tree show changes with the children of its host, and with the slots in it.
    private void ChildMoved(HtmlNode child)
    {
        if (_ownerDocument is not { HasShadowTrees: true })
            return;
        (this as HtmlElement)?.ShadowRoot?.ForgetAssigned();
        if (child is not HtmlElement element)
            return;
        if (
            HtmlShadowRoot.IsSlot(element)
            || element._firstChild is not null && element.DescendantElements().Any(HtmlShadowRoot.IsSlot)
        )
            ForgetSlotsOfTree();
    }

    internal bool LocalNameIs(string name) => this is HtmlElement element && element.LocalName == name;

    // Lets go of the slots known of the shadow tree this is in, if it is in one.
    private protected void ForgetSlotsOfTree()
    {
        var root = this;
        while (root._parentNode is { } parent)
        {
            root = parent;
        }

        (root as HtmlShadowRoot)?.ForgetSlots();
    }

    private void MoveChildrenOf(HtmlDocumentFragment fragment, HtmlNode? before)
    {
        while (fragment._firstChild is { } child)
        {
            if (before is null)
            {
                AppendChild(child);
            }
            else
            {
                InsertBefore(child, before);
            }
        }
    }

    private void AdoptNode(HtmlNode node)
    {
        var targetDocument = this is HtmlDocument doc ? doc : _ownerDocument;
        if (!ReferenceEquals(node._ownerDocument, targetDocument))
        {
            node.SetOwnerDocument(targetDocument);
        }
    }

    private void ValidateInsertion(HtmlNode newChild)
    {
        if (this is HtmlAttribute)
        {
            throw new HtmlDomException("An attribute cannot have child nodes.");
        }

        if (newChild is HtmlAttribute)
        {
            throw new HtmlDomException("An attribute cannot be inserted as a child node.");
        }

        if (ReferenceEquals(newChild, this))
        {
            throw new HtmlDomException("A node cannot be inserted into itself.");
        }

        // Walk ancestors to detect cycle.
        var ancestor = _parentNode;
        while (ancestor is not null)
        {
            if (ReferenceEquals(ancestor, newChild))
            {
                throw new HtmlDomException("A node cannot be inserted into one of its own descendants.");
            }

            ancestor = ancestor._parentNode;
        }
    }
}
