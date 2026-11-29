using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>
/// Finds the element under a point by descending a window's MSAA client tree, numbering the children exactly as
/// <see cref="UIElementFinder"/> does, so <see cref="UIElementFinder.WithPath"/> on the same window reaches the pick.
/// </summary>
internal static class ElementDescent
{
    // Some MSAA servers report an ancestor among an element's children; the cap ends such a cycle.
    const int MaxSteps = 64;

    internal sealed record Child(UIElement Element, ElementRole Role, string? Name, string? Path, bool Hidden);

    /// <summary>The element under <paramref name="point"/> in <paramref name="window"/>'s client tree; null without a client object.</summary>
    internal static PickedElement? At(nint window, AutoPoint point, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(new WindowHandle(window));
        return root is null ? null : From(root, window, point, cancellationToken);
    }

    /// <summary>The element under <paramref name="point"/> below <paramref name="root"/>, which this call owns and disposes.</summary>
    internal static PickedElement? From(UIElement root, nint window, AutoPoint point, CancellationToken cancellationToken)
    {
        if (Descend(root, point, cancellationToken) is not { } found)
            return null;
        using (found.Element)
            return new PickedElement(
                new WindowHandle(window),
                ElementRoleNames.Name(found.Role)!,
                found.Name ?? "",
                found.Path!,
                found.Element.Rect
            );
    }

    /// <summary>
    /// The live element under <paramref name="point"/>, its <see cref="UIElement.Path"/> set, which the caller owns;
    /// null without a client object or a nameable role.
    /// </summary>
    internal static Child? Take(nint window, AutoPoint point, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = UIElement.FromWindow(new WindowHandle(window));
        return root is null ? null : Descend(root, point, cancellationToken);
    }

    // Takes ownership of root; every element but the one returned is disposed.
    static Child? Descend(UIElement root, AutoPoint point, CancellationToken cancellationToken)
    {
        var current = root;
        var handedOver = false;
        try
        {
            if (!current.TryReadIdentity(out var role, out var name, out _, cancellationToken))
                return null;
            var path = "";
            for (var step = 0; step < MaxSteps; step++)
            {
                var next = Step(current, path, point, cancellationToken);
                if (next is null)
                    break;
                current.Dispose();
                (current, role, name, path) = (next.Element, next.Role, next.Name, next.Path!);
            }
            // A point on a child window's border lies in its MSAA window object but not in the control inside it.
            if (role == ElementRole.Window && SingleVisibleChild(current, path, cancellationToken) is { } only)
            {
                current.Dispose();
                (current, role, name, path) = (only.Element, only.Role, only.Name, only.Path!);
            }
            if (ElementRoleNames.Name(role) is null)
                return null;
            current.Path = path;
            handedOver = true;
            return new Child(current, role, name, path, Hidden: false);
        }
        finally
        {
            if (!handedOver)
                current.Dispose();
        }
    }

    // The visible child whose rect holds the point, the smallest first, then the first in child order; null when none.
    static Child? Step(UIElement parent, string parentPath, AutoPoint point, CancellationToken cancellationToken)
    {
        var children = ReadChildren(parent, parentPath, cancellationToken);
        Child? best = null;
        Child? returned = null;
        try
        {
            var bestArea = long.MaxValue;
            foreach (var child in children)
            {
                if (child.Hidden || child.Path is null)
                    continue;
                if (AreaAt(child, point, cancellationToken) is { } area && area < bestArea)
                {
                    best = child;
                    bestArea = area;
                }
            }
            returned = best;
            return returned;
        }
        finally
        {
            // Only a child actually returned leaves this method undisposed, so a failure part-way releases them all.
            foreach (var child in children)
            {
                if (!ReferenceEquals(child, returned))
                    child.Element.Dispose();
            }
        }
    }

    // The area a child counts with: its own when its rect holds the point; for a child with an empty rect, the
    // smallest of its visible children that hold the point; null otherwise.
    static long? AreaAt(Child child, AutoPoint point, CancellationToken cancellationToken)
    {
        var rect = child.Element.Rect;
        if (rect.Width > 0 && rect.Height > 0)
            return rect.Contains(point) ? Area(rect) : null;
        var grandchildren = ReadChildren(child.Element, child.Path!, cancellationToken);
        try
        {
            long? smallest = null;
            foreach (var grandchild in grandchildren)
            {
                if (grandchild.Hidden)
                    continue;
                var inner = grandchild.Element.Rect;
                if (inner.Width > 0 && inner.Height > 0 && inner.Contains(point) && (smallest is null || Area(inner) < smallest))
                    smallest = Area(inner);
            }
            return smallest;
        }
        finally
        {
            foreach (var grandchild in grandchildren)
                grandchild.Element.Dispose();
        }
    }

    static Child? SingleVisibleChild(UIElement element, string path, CancellationToken cancellationToken)
    {
        var children = ReadChildren(element, path, cancellationToken);
        var visible = children.Where(child => !child.Hidden && child.Path is not null).ToList();
        var only = visible.Count == 1 ? visible[0] : null;
        foreach (var child in children)
        {
            if (!ReferenceEquals(child, only))
                child.Element.Dispose();
        }
        return only;
    }

    // The children whose identity reads, each with its path. A child whose identity does not read is disposed and
    // takes no occurrence number; a hidden one takes one, as UIElementFinder numbers them. Without readState no child
    // is hidden and a state that does not read drops nothing, so numbering can differ from UIElementFinder's only for
    // a child whose state alone fails to read.
    internal static List<Child> ReadChildren(
        UIElement parent,
        string parentPath,
        CancellationToken cancellationToken,
        bool readState = true
    )
    {
        var elements = parent.ReadChildren(cancellationToken);
        var children = new List<Child>(elements.Length);
        var next = 0;
        try
        {
            var occurrences = new Dictionary<(ElementRole, string), int>();
            for (; next < elements.Length; next++)
            {
                var element = elements[next];
                var state = ElementState.None;
                var read = readState
                    ? element.TryReadIdentity(out var role, out var name, out state, cancellationToken)
                    : element.TryReadRoleAndName(out role, out name, cancellationToken);
                if (!read)
                {
                    element.Dispose();
                    continue;
                }
                var key = (role, name ?? "");
                var occurrence = occurrences.TryGetValue(key, out var seen) ? seen + 1 : 1;
                occurrences[key] = occurrence;
                var hidden = (state & (ElementState.Invisible | ElementState.Offscreen)) != 0;
                element.Path = ElementPath.Append(parentPath, role, name ?? "", occurrence);
                children.Add(new Child(element, role, name, element.Path, hidden));
            }
            return children;
        }
        catch (Exception)
        {
            foreach (var child in children)
                child.Element.Dispose();
            for (var i = next; i < elements.Length; i++)
                elements[i].Dispose();
            throw;
        }
    }

    static long Area(AutoRect rect) => (long)rect.Width * rect.Height;
}
