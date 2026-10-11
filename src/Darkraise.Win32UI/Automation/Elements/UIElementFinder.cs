using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Builder for finding UI elements using IAccessible.
/// </summary>
/// <remarks>
/// Searches accept a <see cref="CancellationToken"/>, checked before each element is inspected, so a cancelled
/// search ends with an <see cref="OperationCanceledException"/> instead of walking the rest of the tree.
/// </remarks>
public sealed class UIElementFinder
{
    readonly WindowHandle _window;
    ElementRole? _role;
    string? _name;
    string? _value;
    ElementState? _stateMask;
    ElementState? _stateValue;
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

    /// <summary>Maximum depth to search. Default 20.</summary>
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
    [RequiresUnreferencedCode(
        "Resolving MSAA accessible objects marshals COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving MSAA accessible objects relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public UIElement? Find(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(_window);
        if (root is null)
            return null;

        return FindFrom(root, cancellationToken);
    }

    /// <summary>Finds all matching elements.</summary>
    [RequiresUnreferencedCode(
        "Resolving MSAA accessible objects marshals COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving MSAA accessible objects relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public UIElement[] FindAll(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(_window);
        if (root is null)
            return [];

        return FindAllFrom(root, cancellationToken);
    }

    /// <summary>Waits for a matching element to appear.</summary>
    [RequiresUnreferencedCode(
        "Resolving MSAA accessible objects marshals COM interfaces through the oleacc P/Invokes, which is not compatible with trimming."
    )]
    [RequiresDynamicCode(
        "Resolving MSAA accessible objects relies on built-in COM interop, which is not supported with full ahead-of-time compilation."
    )]
    public UIElement Wait(double timeoutSeconds, CancellationToken cancellationToken = default)
    {
        var result = AutomationWait.WaitFor<UIElement>(timeoutSeconds, () => Find(cancellationToken), cancellationToken);
        return result ?? throw new TimeoutException($"UI element not found within {timeoutSeconds}s");
    }

    /// <summary>Searches the tree under <paramref name="root"/>, which this call owns and disposes unless it matches.</summary>
    internal UIElement? FindFrom(UIElement root, CancellationToken cancellationToken)
    {
        if (Matches(root))
            return root;

        try
        {
            return SearchChildren(root, 0, cancellationToken);
        }
        finally
        {
            root.Dispose(); // always dispose root — found element has its own IAccessible
        }
    }

    /// <summary>Collects matches under <paramref name="root"/>, which this call owns and disposes unless it matches.</summary>
    internal UIElement[] FindAllFrom(UIElement root, CancellationToken cancellationToken)
    {
        if (Matches(root))
            return [root];

        var results = new List<UIElement>();
        try
        {
            CollectChildren(root, 0, results, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            foreach (var element in results)
                element.Dispose();
            throw;
        }
        finally
        {
            root.Dispose(); // dispose root if it wasn't a match
        }
        return [.. results];
    }

    UIElement? SearchChildren(UIElement parent, int depth, CancellationToken cancellationToken)
    {
        if (depth >= _maxDepth)
            return null;

        foreach (var child in parent.Children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Matches(child))
                return child;
            var found = SearchChildren(child, depth + 1, cancellationToken);
            if (found is not null)
            {
                child.Dispose(); // dispose non-matching intermediate node
                return found;
            }
            child.Dispose(); // dispose non-matching leaf node
        }
        return null;
    }

    void CollectChildren(UIElement parent, int depth, List<UIElement> results, CancellationToken cancellationToken)
    {
        if (depth >= _maxDepth)
            return;

        foreach (var child in parent.Children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Matches(child))
                results.Add(child);
            else
            {
                CollectChildren(child, depth + 1, results, cancellationToken);
                child.Dispose(); // dispose non-matching intermediate node
            }
        }
    }

    bool Matches(UIElement element)
    {
        if (_role.HasValue && element.Role != _role.Value)
            return false;

        if (_name is not null && !WildcardMatcher.IsMatch(element.Name, _name, _matchFlags))
            return false;

        if (_value is not null && !WildcardMatcher.IsMatch(element.Value, _value, _matchFlags))
            return false;

        if (_stateMask.HasValue && _stateValue.HasValue)
        {
            var state = element.State;
            if ((state & _stateMask.Value) != _stateValue.Value)
                return false;
        }

        return true;
    }
}
