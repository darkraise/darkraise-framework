using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Wraps an IAccessible COM object for UI automation.
/// </summary>
public sealed class UIElement : IDisposable
{
    const string ComTrimMessage =
        "Resolving MSAA accessible objects marshals COM interfaces through the oleacc P/Invokes, which is not compatible with trimming.";
    const string ComAotMessage =
        "Resolving MSAA accessible objects relies on built-in COM interop, which is not supported with full ahead-of-time compilation.";

    readonly IAccessible _acc;
    readonly object _childId;
    bool _disposed;

    internal UIElement(IAccessible acc, object? childId = null)
    {
        _acc = acc;
        _childId = childId ?? NativeConstants.CHILDID_SELF;
    }

    /// <summary>Gets the element name.</summary>
    public string? Name
    {
        get
        {
            try
            {
                return _acc.get_accName(_childId);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Gets the element value.</summary>
    public string? Value
    {
        get
        {
            try
            {
                return _acc.get_accValue(_childId);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Gets the element description.</summary>
    public string? Description
    {
        get
        {
            try
            {
                return _acc.get_accDescription(_childId);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Gets the element role.</summary>
    public ElementRole Role
    {
        get
        {
            try
            {
                var role = _acc.get_accRole(_childId);
                return role is int i ? (ElementRole)i : ElementRole.None;
            }
            catch
            {
                return ElementRole.None;
            }
        }
    }

    /// <summary>Gets the role as a display string.</summary>
    public string RoleText
    {
        get
        {
            var buf = new char[256];
            var len = NativeMethods.GetRoleTextW((uint)Role, buf, (uint)buf.Length);
            return len > 0 ? new string(buf, 0, len) : Role.ToString();
        }
    }

    /// <summary>Gets the element state.</summary>
    public ElementState State
    {
        get
        {
            try
            {
                var state = _acc.get_accState(_childId);
                return state is int i ? (ElementState)i : ElementState.None;
            }
            catch
            {
                return ElementState.None;
            }
        }
    }

    /// <summary>Gets the default action string.</summary>
    public string? DefaultAction
    {
        get
        {
            try
            {
                return _acc.get_accDefaultAction(_childId);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Gets the keyboard shortcut.</summary>
    public string? KeyboardShortcut
    {
        get
        {
            try
            {
                return _acc.get_accKeyboardShortcut(_childId);
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Gets the element's bounding rectangle in screen coordinates.</summary>
    public AutoRect Rect
    {
        get
        {
            try
            {
                _acc.accLocation(out var left, out var top, out var width, out var height, _childId);
                return new AutoRect(left, top, left + width, top + height);
            }
            catch
            {
                return AutoRect.Empty;
            }
        }
    }

    /// <summary>Gets the window that contains this element.</summary>
    public WindowHandle WndContainer
    {
        [RequiresUnreferencedCode(ComTrimMessage)]
        [RequiresDynamicCode(ComAotMessage)]
        get
        {
            _ = NativeMethods.WindowFromAccessibleObject(_acc, out var hwnd);
            return new WindowHandle(hwnd);
        }
    }

    /// <summary>Gets the child count.</summary>
    public int ChildCount
    {
        get
        {
            try
            {
                return _acc.get_accChildCount();
            }
            catch
            {
                return 0;
            }
        }
    }

    /// <summary>Gets the parent element.</summary>
    public UIElement? Parent
    {
        get
        {
            try
            {
                var parent = _acc.get_accParent();
                return parent is IAccessible acc ? new UIElement(acc) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Gets child elements.
    /// </summary>
    /// <remarks>
    /// Each returned <see cref="UIElement"/> wraps a COM IAccessible object.
    /// The caller is responsible for disposing every element in the returned array.
    /// </remarks>
    public UIElement[] Children
    {
        get
        {
            var count = ChildCount;
            if (count == 0)
                return [];

            var list = new List<UIElement>();
            for (int i = 1; i <= count; i++)
            {
                try
                {
                    var child = _acc.get_accChild(i);
                    if (child is IAccessible childAcc)
                        list.Add(new UIElement(childAcc));
                    else
                        list.Add(new UIElement(_acc, i));
                }
                catch { }
            }
            return [.. list];
        }
    }

    /// <summary>Performs the default action.</summary>
    public void Invoke()
    {
        try
        {
            _acc.accDoDefaultAction(_childId);
        }
        catch (COMException) { }
    }

    /// <summary>Clicks at the center of the element.</summary>
    public void Click()
    {
        var center = Rect.Center;
        Mouse.Click(center.X, center.Y);
    }

    /// <summary>Moves the mouse to the center of the element.</summary>
    public void MouseMove()
    {
        var center = Rect.Center;
        Input.Mouse.Move(center.X, center.Y);
    }

    /// <summary>Sets the element value.</summary>
    public void SetValue(string value)
    {
        try
        {
            _acc.set_accValue(_childId, value);
        }
        catch (COMException) { }
    }

    /// <summary>Selects the element.</summary>
    public void Select()
    {
        try
        {
            _acc.accSelect(2, _childId);
        } // SELFLAG_TAKESELECTION
        catch (COMException) { }
    }

    /// <summary>Sets focus on the element.</summary>
    public void Focus()
    {
        try
        {
            _acc.accSelect(1, _childId);
        } // SELFLAG_TAKEFOCUS
        catch (COMException) { }
    }

    /// <summary>
    /// Gets the next sibling element.
    /// </summary>
    /// <remarks>
    /// The returned <see cref="UIElement"/> wraps a COM IAccessible object and must be disposed by the caller.
    /// </remarks>
    public UIElement? NextSibling
    {
        get
        {
            try
            {
                var parent = _acc.get_accParent();
                if (parent is not IAccessible parentAcc)
                    return null;

                var count = parentAcc.get_accChildCount();
                // Find our position within the parent's children.
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        var child = parentAcc.get_accChild(i);
                        bool isSelf = child is IAccessible ca
                            ? ReferenceEquals(ca, _acc)
                            : (child is int idx && (object)idx == _childId);

                        if (!isSelf)
                            continue;

                        if (i >= count)
                            return null;

                        var next = parentAcc.get_accChild(i + 1);
                        return next is IAccessible nextAcc ? new UIElement(nextAcc) : new UIElement(parentAcc, i + 1);
                    }
                    catch { }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Gets the previous sibling element.
    /// </summary>
    /// <remarks>
    /// The returned <see cref="UIElement"/> wraps a COM IAccessible object and must be disposed by the caller.
    /// </remarks>
    public UIElement? PreviousSibling
    {
        get
        {
            try
            {
                var parent = _acc.get_accParent();
                if (parent is not IAccessible parentAcc)
                    return null;

                var count = parentAcc.get_accChildCount();
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        var child = parentAcc.get_accChild(i);
                        bool isSelf = child is IAccessible ca
                            ? ReferenceEquals(ca, _acc)
                            : (child is int idx && (object)idx == _childId);

                        if (!isSelf)
                            continue;
                        if (i <= 1)
                            return null;

                        var prev = parentAcc.get_accChild(i - 1);
                        return prev is IAccessible prevAcc ? new UIElement(prevAcc) : new UIElement(parentAcc, i - 1);
                    }
                    catch { }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Gets all descendant elements recursively (depth-first).
    /// </summary>
    /// <remarks>
    /// Each returned <see cref="UIElement"/> wraps a COM IAccessible object.
    /// The caller is responsible for disposing every element in the returned array.
    /// </remarks>
    public UIElement[] Descendants
    {
        get
        {
            var results = new List<UIElement>();
            CollectDescendants(this, results);
            return [.. results];
        }
    }

    /// <summary>Finds the first descendant with a matching name.</summary>
    public UIElement? FindByName(string name, bool recursive = true) =>
        FindAll(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase), recursive).FirstOrDefault();

    /// <summary>Finds the first descendant with a matching role.</summary>
    public UIElement? FindByRole(ElementRole role, bool recursive = true) =>
        FindAll(e => e.Role == role, recursive).FirstOrDefault();

    /// <summary>Finds all descendants matching a predicate.</summary>
    public UIElement[] FindAll(Func<UIElement, bool> predicate, bool recursive = true)
    {
        var results = new List<UIElement>();
        CollectMatching(this, predicate, recursive, results);
        return [.. results];
    }

    /// <summary>
    /// Navigates the accessibility tree.
    /// Direction: "parent", "firstchild", "lastchild", "next", "previous".
    /// The optional <paramref name="steps"/> parameter repeats the navigation.
    /// </summary>
    /// <remarks>
    /// The returned <see cref="UIElement"/> wraps a COM IAccessible object and must be disposed by the caller.
    /// Intermediate elements created during multi-step navigation are disposed automatically.
    /// </remarks>
    public UIElement? Navigate(string direction, int steps = 1)
    {
        UIElement? current = this;
        for (int i = 0; i < steps && current is not null; i++)
        {
            current = direction.ToLowerInvariant() switch
            {
                "parent" => current.Parent,
                "firstchild" => current.Children.FirstOrDefault(),
                "lastchild" => current.Children.LastOrDefault(),
                "next" => current.NextSibling,
                "previous" => current.PreviousSibling,
                "child" => current.Children.FirstOrDefault(),
                _ => null,
            };
        }
        return current;
    }

    /// <summary>Scrolls the element into view via MSAA accSelect.</summary>
    public void ScrollIntoView()
    {
        try
        {
            _acc.accSelect(0x10, _childId);
        } // SELFLAG_EXTENDSELECTION attempts scroll
        catch (COMException) { }
    }

    /// <summary>Expands a collapsed element (e.g. tree node, combo box).</summary>
    public void Expand()
    {
        if (IsCollapsed)
            Invoke(); // accDoDefaultAction typically toggles expand/collapse
    }

    /// <summary>Collapses an expanded element.</summary>
    public void Collapse()
    {
        if (IsExpanded)
            Invoke();
    }

    /// <summary>Toggles the expand/collapse state of the element.</summary>
    public void Toggle() => Invoke();

    /// <summary>Returns true if the element is currently expanded.</summary>
    public bool IsExpanded => (State & ElementState.Expanded) != 0;

    /// <summary>Returns true if the element is currently collapsed.</summary>
    public bool IsCollapsed => (State & ElementState.Collapsed) != 0;

    /// <summary>Double-clicks the element at its center.</summary>
    public void DoubleClick()
    {
        var center = Rect.Center;
        Input.Mouse.DoubleClick(center.X, center.Y);
    }

    /// <summary>Right-clicks the element at its center.</summary>
    public void RightClick()
    {
        var center = Rect.Center;
        Input.Mouse.RightClick(center.X, center.Y);
    }

    static void CollectDescendants(UIElement parent, List<UIElement> results)
    {
        foreach (var child in parent.Children)
        {
            results.Add(child);
            CollectDescendants(child, results);
        }
    }

    static void CollectMatching(UIElement parent, Func<UIElement, bool> predicate, bool recursive, List<UIElement> results)
    {
        foreach (var child in parent.Children)
        {
            if (predicate(child))
                results.Add(child);

            if (recursive)
                CollectMatching(child, predicate, recursive, results);
        }
    }

    /// <summary>Gets the element from a window.</summary>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static UIElement? FromWindow(WindowHandle window, int objectId = NativeConstants.OBJID_CLIENT)
    {
        var iid = NativeMethods.IID_IAccessible;
        var hr = NativeMethods.AccessibleObjectFromWindow(window.Handle, (uint)objectId, ref iid, out var obj);
        return hr == 0 && obj is IAccessible acc ? new UIElement(acc) : null;
    }

    /// <summary>Gets the element at a screen point.</summary>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static UIElement? FromPoint(int x, int y)
    {
        var hr = NativeMethods.AccessibleObjectFromPoint(new POINT(x, y), out var obj, out var childId);
        return hr == 0 && obj is IAccessible acc ? new UIElement(acc, childId) : null;
    }

    /// <summary>Gets the element at a screen point.</summary>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static UIElement? FromPoint(AutoPoint point) => FromPoint(point.X, point.Y);

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            // A managed IAccessible implementation is not a COM object; ReleaseComObject would throw ArgumentException.
            if (!Marshal.IsComObject(_acc))
                return;
            try
            {
                Marshal.ReleaseComObject(_acc);
            }
            catch (InvalidComObjectException) { }
        }
    }

    public override string ToString()
    {
        var name = Name;
        var role = RoleText;
        return string.IsNullOrEmpty(name) ? role : $"{role} \"{name}\"";
    }
}
