using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Builder for finding UI elements using IAccessible.
/// </summary>
/// <remarks>
/// <para>The search walks the window's client tree top-down, reads each element's role, name and state once, and gives
/// every element it returns a <see cref="UIElement.Path"/>. An element whose role, state or name cannot be read is
/// skipped with everything under it, and so, unless <see cref="VisibleOnly"/> is off, is an invisible or offscreen one.
/// <see cref="FindAll(CancellationToken)"/> returns every match in tree order, matches below matches included.</para>
/// <para>Searches accept a <see cref="CancellationToken"/>, checked between the calls into the application, so a
/// cancelled search ends with an <see cref="OperationCanceledException"/> instead of walking the rest of the tree. A
/// single call into a hung application cannot be interrupted. Every element the search creates and does not return is
/// disposed, whether it ends normally or by an exception.</para>
/// </remarks>
public sealed class UIElementFinder
{
    readonly WindowHandle _window;
    ElementRole? _role;
    string? _name;
    string? _value;
    ElementState? _stateMask;
    ElementState? _stateValue;
    string? _path;
    bool _visibleOnly = true;
    int _maxDepth = 20;
    FindWindowOptions _matchFlags;

    public UIElementFinder(WindowHandle window)
    {
        _window = window;
    }

    /// <summary>Filter by role.</summary>
    public UIElementFinder WithRole(ElementRole role)
    {
        _role = role;
        return this;
    }

    /// <summary>Filter by name (supports wildcards).</summary>
    public UIElementFinder WithName(string name)
    {
        _name = name;
        return this;
    }

    /// <summary>Filter by value.</summary>
    public UIElementFinder WithValue(string value)
    {
        _value = value;
        return this;
    }

    /// <summary>Filter by state flags that must be set.</summary>
    public UIElementFinder WithState(ElementState state)
    {
        _stateMask = state;
        _stateValue = state;
        return this;
    }

    /// <summary>
    /// Starts the search at the element <paramref name="path"/> names, walked from the window's client root; the empty
    /// path is the root itself. Nothing is found when a segment does not resolve or the path does not parse. The other
    /// criteria are checked against the reached element first, then its descendants.
    /// </summary>
    public UIElementFinder WithPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        _path = path;
        return this;
    }

    /// <summary>
    /// Whether an element whose state is <see cref="ElementState.Invisible"/> or <see cref="ElementState.Offscreen"/>
    /// is skipped, neither matched nor searched below, the starting element included. Default true.
    /// </summary>
    public UIElementFinder VisibleOnly(bool visibleOnly)
    {
        _visibleOnly = visibleOnly;
        return this;
    }

    /// <summary>
    /// How many levels below the starting element are searched; its children are level 1. The starting element is the
    /// window's client root, or the element <see cref="WithPath"/> reaches, whose path does not count. Default 20.
    /// </summary>
    public UIElementFinder MaxDepth(int depth)
    {
        _maxDepth = depth;
        return this;
    }

    /// <summary>Set matching flags (case-sensitive, regex, etc.).</summary>
    public UIElementFinder MatchFlags(FindWindowOptions flags)
    {
        _matchFlags = flags;
        return this;
    }

    /// <summary>Finds the first matching element.</summary>
    public UIElement? Find(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(_window);
        if (root is null)
            return null;

        return FindFrom(root, cancellationToken);
    }

    /// <summary>Finds all matching elements, in tree order.</summary>
    public UIElement[] FindAll(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(_window);
        if (root is null)
            return [];

        return FindAllFrom(root, cancellationToken);
    }

    /// <summary>
    /// Finds at most <paramref name="limit"/> matching elements, in tree order, ending the walk at the last one.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is less than 1.</exception>
    public UIElement[] FindAll(int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(_window);
        if (root is null)
            return [];

        return FindAllFrom(root, cancellationToken, limit);
    }

    /// <summary>Waits for a matching element to appear.</summary>
    public UIElement Wait(double timeoutSeconds, CancellationToken cancellationToken = default)
    {
        var result = AutomationWait.WaitFor<UIElement>(timeoutSeconds, () => Find(cancellationToken), cancellationToken);
        return result ?? throw new TimeoutException($"UI element not found within {timeoutSeconds}s");
    }

    /// <summary>Searches the tree under <paramref name="root"/>, which this call owns and disposes unless it is returned.</summary>
    internal UIElement? FindFrom(UIElement root, CancellationToken cancellationToken)
    {
        UIElement? start = null;
        try
        {
            start = Start(root, cancellationToken, out var role, out var name, out var state);
            if (start is null)
                return null;
            if (Matches(start, role, name, state))
            {
                var found = start;
                start = null;
                return found;
            }
            return SearchChildren(start, 0, cancellationToken);
        }
        finally
        {
            start?.Dispose();
        }
    }

    /// <summary>Collects the matches under <paramref name="root"/>, which this call owns and disposes unless it is returned.</summary>
    internal UIElement[] FindAllFrom(UIElement root, CancellationToken cancellationToken, int limit = int.MaxValue)
    {
        var results = new List<UIElement>();
        UIElement? start = null;
        try
        {
            start = Start(root, cancellationToken, out var role, out var name, out var state);
            if (start is null)
                return [];
            var origin = start;
            if (Matches(origin, role, name, state))
            {
                results.Add(origin);
                start = null;
            }
            CollectChildren(origin, 0, results, limit, cancellationToken);
            return [.. results];
        }
        catch (Exception)
        {
            foreach (var element in results)
                element.Dispose();
            throw;
        }
        finally
        {
            start?.Dispose();
        }
    }

    // Takes ownership of root. Returns the element the search starts at, with its role, name and state, or null when
    // that element is skipped or the path does not resolve; every other element it made is disposed, also on an
    // exception.
    UIElement? Start(
        UIElement root,
        CancellationToken cancellationToken,
        out ElementRole role,
        out string? name,
        out ElementState state
    )
    {
        role = ElementRole.None;
        name = null;
        state = ElementState.None;
        UIElement? current = root;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<ElementPath.Segment>? segments = _path is null ? [] : ElementPath.Parse(_path);
            if (segments is null || !current.TryReadIdentity(out role, out name, out state, cancellationToken) || Hidden(state))
                return null;

            current.Path = "";
            foreach (var segment in segments)
            {
                var next = Step(current, segment, cancellationToken, out role, out name, out state);
                current.Dispose();
                current = next;
                if (current is null)
                    return null;
            }
            var reached = current;
            current = null;
            return reached;
        }
        finally
        {
            current?.Dispose();
        }
    }

    // The child of parent that segment names, read once and given its path, or null.
    UIElement? Step(
        UIElement parent,
        ElementPath.Segment segment,
        CancellationToken cancellationToken,
        out ElementRole role,
        out string? name,
        out ElementState state
    )
    {
        role = ElementRole.None;
        name = null;
        state = ElementState.None;
        var children = parent.ReadChildren(cancellationToken);
        var next = 0;
        try
        {
            var seen = 0;
            for (; next < children.Length; next++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = children[next];
                if (
                    child.TryReadIdentity(out role, out name, out state, cancellationToken)
                    && role == segment.Role
                    && (name ?? "") == segment.Name
                    && ++seen == segment.Occurrence
                )
                {
                    next++;
                    if (Hidden(state))
                    {
                        child.Dispose();
                        return null;
                    }
                    child.Path = ElementPath.Append(parent.Path, role, segment.Name, segment.Occurrence);
                    return child;
                }
                child.Dispose();
            }
            return null;
        }
        finally
        {
            for (var i = next; i < children.Length; i++)
                children[i].Dispose();
        }
    }

    UIElement? SearchChildren(UIElement parent, int depth, CancellationToken cancellationToken)
    {
        if (depth >= _maxDepth)
            return null;
        var children = parent.ReadChildren(cancellationToken);
        var next = 0;
        try
        {
            var occurrences = new Dictionary<(ElementRole, string), int>();
            for (; next < children.Length; next++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = children[next];
                if (!Admit(child, parent.Path, occurrences, out var role, out var name, out var state, cancellationToken))
                {
                    child.Dispose();
                    continue;
                }
                if (Matches(child, role, name, state))
                {
                    next++;
                    return child;
                }
                var found = SearchChildren(child, depth + 1, cancellationToken);
                child.Dispose();
                if (found is not null)
                {
                    next++;
                    return found;
                }
            }
            return null;
        }
        finally
        {
            for (var i = next; i < children.Length; i++)
                children[i].Dispose();
        }
    }

    // A matching child joins results and is still searched below; a child that does not match is disposed once
    // searched. When something throws, the children not yet handed over are disposed here and results by FindAllFrom
    // (disposing twice is harmless).
    void CollectChildren(UIElement parent, int depth, List<UIElement> results, int limit, CancellationToken cancellationToken)
    {
        if (depth >= _maxDepth || results.Count >= limit)
            return;
        var children = parent.ReadChildren(cancellationToken);
        var next = 0;
        try
        {
            var occurrences = new Dictionary<(ElementRole, string), int>();
            for (; next < children.Length && results.Count < limit; next++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = children[next];
                if (!Admit(child, parent.Path, occurrences, out var role, out var name, out var state, cancellationToken))
                {
                    child.Dispose();
                    continue;
                }
                var matched = Matches(child, role, name, state);
                if (matched)
                    results.Add(child);
                CollectChildren(child, depth + 1, results, limit, cancellationToken);
                if (!matched)
                    child.Dispose();
            }
        }
        finally
        {
            for (var i = next; i < children.Length; i++)
                children[i].Dispose();
        }
    }

    // Reads child once and names it; false when it cannot be read or is skipped. A child that cannot be read takes no
    // occurrence number; a hidden one does, so a path does not depend on VisibleOnly.
    bool Admit(
        UIElement child,
        string? parentPath,
        Dictionary<(ElementRole, string), int> occurrences,
        out ElementRole role,
        out string? name,
        out ElementState state,
        CancellationToken cancellationToken
    )
    {
        if (!child.TryReadIdentity(out role, out name, out state, cancellationToken))
            return false;
        var key = (role, name ?? "");
        var occurrence = occurrences.TryGetValue(key, out var seen) ? seen + 1 : 1;
        occurrences[key] = occurrence;
        child.Path = ElementPath.Append(parentPath, role, name ?? "", occurrence);
        return !Hidden(state);
    }

    bool Hidden(ElementState state) => _visibleOnly && (state & (ElementState.Invisible | ElementState.Offscreen)) != 0;

    bool Matches(UIElement element, ElementRole role, string? name, ElementState state)
    {
        if (_role.HasValue && role != _role.Value)
            return false;

        if (_name is not null && !WildcardMatcher.IsMatch(name, _name, _matchFlags))
            return false;

        if (_value is not null && !WildcardMatcher.IsMatch(element.Value, _value, _matchFlags))
            return false;

        if (_stateMask.HasValue && _stateValue.HasValue && (state & _stateMask.Value) != _stateValue.Value)
            return false;

        return true;
    }
}
