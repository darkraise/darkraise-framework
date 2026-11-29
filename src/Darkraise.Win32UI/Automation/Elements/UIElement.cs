using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>
/// Wraps an MSAA <c>IAccessible</c> object, or one simple child of it, for UI automation.
/// </summary>
/// <remarks>
/// Every element owns its own COM wrapper, so disposing one element never invalidates another. The getters return
/// null, <see cref="ElementRole.None"/>, <see cref="ElementState.None"/>, 0 or <see cref="AutoRect.Empty"/> when the
/// object fails the call or the element is disposed. Use an element on the thread that created it: the COM wrappers
/// do not marshal calls between apartments.
/// </remarks>
public sealed class UIElement : IDisposable
{
    const int DISP_E_MEMBERNOTFOUND = unchecked((int)0x80020003);
    const int E_NOTIMPL = unchecked((int)0x80004001);

    static readonly StrategyBasedComWrappers s_comWrappers = new();

    readonly IAccessible _acc;
    readonly int _childId;
    bool _disposed;

    UIElement(IAccessible acc, int childId)
    {
        _acc = acc;
        _childId = childId;
    }

    /// <summary>
    /// The element's path from its window's client root, for example <c>window "Save"/push button "Save"</c>, set by
    /// <see cref="UIElementFinder"/> on the elements it returns. Null for the elements of <see cref="FromWindow"/>,
    /// <see cref="FromPoint(int, int)"/>, <see cref="Children"/> and navigation, and for an element whose role, or an
    /// ancestor's, has no canonical name.
    /// </summary>
    public string? Path { get; internal set; }

    /// <summary>Gets the element name.</summary>
    public string? Name => !_disposed && _acc.get_accName(Self, out var name) >= 0 ? name : null;

    /// <summary>Gets the element value.</summary>
    public string? Value => !_disposed && _acc.get_accValue(Self, out var value) >= 0 ? value : null;

    /// <summary>Gets the element description.</summary>
    public string? Description => !_disposed && _acc.get_accDescription(Self, out var description) >= 0 ? description : null;

    /// <summary>Gets the element role.</summary>
    public ElementRole Role
    {
        get
        {
            var role = default(ComVariant);
            return !_disposed && TryReadInt(_acc.get_accRole(Self, ref role), role, out var value)
                ? (ElementRole)value
                : ElementRole.None;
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
            var state = default(ComVariant);
            return !_disposed && TryReadInt(_acc.get_accState(Self, ref state), state, out var value)
                ? (ElementState)(uint)value
                : ElementState.None;
        }
    }

    /// <summary>Gets the default action string.</summary>
    public string? DefaultAction => !_disposed && _acc.get_accDefaultAction(Self, out var action) >= 0 ? action : null;

    /// <summary>Gets the keyboard shortcut.</summary>
    public string? KeyboardShortcut => !_disposed && _acc.get_accKeyboardShortcut(Self, out var shortcut) >= 0 ? shortcut : null;

    /// <summary>Gets the element's bounding rectangle in screen coordinates.</summary>
    public AutoRect Rect =>
        !_disposed && _acc.accLocation(out var left, out var top, out var width, out var height, Self) >= 0
            ? new AutoRect(left, top, left + width, top + height)
            : AutoRect.Empty;

    /// <summary>Gets the window that contains this element, or <see cref="WindowHandle.Null"/> when MSAA cannot tell.</summary>
    public WindowHandle WndContainer
    {
        get
        {
            var accessible = AccessiblePointer();
            if (accessible == 0)
                return WindowHandle.Null;
            try
            {
                return NativeMethods.WindowFromAccessibleObject(accessible, out var hwnd) >= 0
                    ? new WindowHandle(hwnd)
                    : WindowHandle.Null;
            }
            finally
            {
                Marshal.Release(accessible);
            }
        }
    }

    /// <summary>Gets the child count. A simple child (an element with a child id) has none.</summary>
    public int ChildCount =>
        _childId == NativeConstants.CHILDID_SELF && !_disposed && _acc.get_accChildCount(out var count) >= 0 ? count : 0;

    /// <summary>
    /// Gets the parent element; for a simple child, the object that owns it.
    /// </summary>
    /// <remarks>
    /// The returned <see cref="UIElement"/> must be disposed by the caller.
    /// </remarks>
    public UIElement? Parent
    {
        get
        {
            if (_disposed)
                return null;
            if (_childId != NativeConstants.CHILDID_SELF)
                return WithChildId(NativeConstants.CHILDID_SELF);
            if (_acc.get_accParent(out var parent) < 0 || parent == 0)
                return null;
            try
            {
                return FromComInstance(parent);
            }
            finally
            {
                Marshal.Release(parent);
            }
        }
    }

    /// <summary>
    /// Gets child elements.
    /// </summary>
    /// <remarks>
    /// The children come from <c>AccessibleChildren</c> when the object supports <c>IEnumVARIANT</c>, or one by one from
    /// <c>get_accChild</c> when it does not or that gives none;
    /// a child the object fails to hand out is left out. The caller is responsible for disposing every element in the
    /// returned array.
    /// </remarks>
    public UIElement[] Children => ReadChildren(CancellationToken.None);

    /// <summary>Performs the default action.</summary>
    /// <exception cref="AutomationException">The element has no default action, or refused it.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void Invoke() => ThrowUnlessDone(Accessible.accDoDefaultAction(Self), "perform its default action");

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
    /// <exception cref="AutomationException">The element has no value to set, or refused it.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void SetValue(string value) => ThrowUnlessDone(Accessible.put_accValue(Self, value), "take the value");

    /// <summary>Selects the element.</summary>
    /// <exception cref="AutomationException">The element cannot be selected, or refused it.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void Select() =>
        ThrowUnlessDone(Accessible.accSelect(NativeConstants.SELFLAG_TAKESELECTION, Self), "take the selection");

    /// <summary>Sets focus on the element.</summary>
    /// <exception cref="AutomationException">The element cannot take the focus, or refused it.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void Focus() => ThrowUnlessDone(Accessible.accSelect(NativeConstants.SELFLAG_TAKEFOCUS, Self), "take the focus");

    /// <summary>
    /// Gets the next sibling element.
    /// </summary>
    /// <remarks>
    /// The sibling is found among the parent's children by COM identity, so it is null when the parent hands out a new
    /// object each time, as the standard window proxies do. The returned <see cref="UIElement"/> must be disposed by the
    /// caller.
    /// </remarks>
    public UIElement? NextSibling => Sibling(1);

    /// <summary>
    /// Gets the previous sibling element.
    /// </summary>
    /// <remarks>
    /// The sibling is found among the parent's children by COM identity, so it is null when the parent hands out a new
    /// object each time, as the standard window proxies do. The returned <see cref="UIElement"/> must be disposed by the
    /// caller.
    /// </remarks>
    public UIElement? PreviousSibling => Sibling(-1);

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
        KeepOne(FindAll(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase), recursive), first: true);

    /// <summary>Finds the first descendant with a matching role.</summary>
    public UIElement? FindByRole(ElementRole role, bool recursive = true) =>
        KeepOne(FindAll(e => e.Role == role, recursive), first: true);

    /// <summary>Finds all descendants matching a predicate.</summary>
    /// <remarks>The caller disposes every returned element; the others are disposed here, also when the predicate throws.</remarks>
    public UIElement[] FindAll(Func<UIElement, bool> predicate, bool recursive = true)
    {
        var results = new List<UIElement>();
        try
        {
            CollectMatching(this, predicate, recursive, results);
        }
        catch (Exception)
        {
            foreach (var element in results)
                element.Dispose();
            throw;
        }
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
            var next = direction.ToLowerInvariant() switch
            {
                "parent" => current.Parent,
                "firstchild" or "child" => KeepOne(current.Children, first: true),
                "lastchild" => KeepOne(current.Children, first: false),
                "next" => current.NextSibling,
                "previous" => current.PreviousSibling,
                _ => null,
            };
            if (!ReferenceEquals(current, this))
                current.Dispose();
            current = next;
        }
        return current;
    }

    /// <summary>
    /// Scrolls the element into view by giving it the focus (<c>accSelect</c> with <c>SELFLAG_TAKEFOCUS</c>), which a
    /// list or tree scrolls to; an object that refuses is left as it is.
    /// </summary>
    public void ScrollIntoView()
    {
        if (!_disposed)
            _ = _acc.accSelect(NativeConstants.SELFLAG_TAKEFOCUS, Self);
    }

    /// <summary>Expands a collapsed element (e.g. tree node, combo box).</summary>
    /// <exception cref="AutomationException">The element refused its default action.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void Expand()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsCollapsed)
            Invoke(); // accDoDefaultAction typically toggles expand/collapse
    }

    /// <summary>Collapses an expanded element.</summary>
    /// <exception cref="AutomationException">The element refused its default action.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
    public void Collapse()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsExpanded)
            Invoke();
    }

    /// <summary>Toggles the expand/collapse state of the element.</summary>
    /// <exception cref="AutomationException">The element refused its default action.</exception>
    /// <exception cref="ObjectDisposedException">The element is disposed.</exception>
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

    // A child that matches is the caller's; one that does not is disposed once searched. When something throws, the
    // children not yet handed over are disposed here and the collected ones by FindAll.
    static void CollectMatching(UIElement parent, Func<UIElement, bool> predicate, bool recursive, List<UIElement> results)
    {
        var children = parent.Children;
        var next = 0;
        try
        {
            for (; next < children.Length; next++)
            {
                var child = children[next];
                var matched = predicate(child);
                if (matched)
                    results.Add(child);

                if (recursive)
                    CollectMatching(child, predicate, recursive, results);
                if (!matched)
                    child.Dispose();
            }
        }
        catch (Exception)
        {
            for (var i = next; i < children.Length; i++)
                children[i].Dispose();
            throw;
        }
    }

    // One end of elements, the others disposed.
    static UIElement? KeepOne(UIElement[] elements, bool first)
    {
        if (elements.Length == 0)
            return null;
        var kept = first ? elements[0] : elements[^1];
        foreach (var element in elements)
        {
            if (!ReferenceEquals(element, kept))
                element.Dispose();
        }
        return kept;
    }

    /// <summary>Gets the element from a window.</summary>
    public static UIElement? FromWindow(WindowHandle window, int objectId = NativeConstants.OBJID_CLIENT)
    {
        var iid = NativeMethods.IID_IAccessible;
        if (
            NativeMethods.AccessibleObjectFromWindow(window.Handle, (uint)objectId, in iid, out var accessible) < 0
            || accessible == 0
        )
            return null;
        try
        {
            return FromComInstance(accessible);
        }
        finally
        {
            Marshal.Release(accessible);
        }
    }

    /// <summary>Gets the element at a screen point.</summary>
    public static UIElement? FromPoint(int x, int y)
    {
        if (NativeMethods.AccessibleObjectFromPoint(new POINT(x, y), out var accessible, out var child) < 0)
            return null;
        try
        {
            return accessible == 0
                ? null
                : FromComInstance(accessible, child.VarType == VarEnum.VT_I4 ? child.As<int>() : NativeConstants.CHILDID_SELF);
        }
        finally
        {
            child.Dispose();
            if (accessible != 0)
                Marshal.Release(accessible);
        }
    }

    /// <summary>Gets the element at a screen point.</summary>
    public static UIElement? FromPoint(AutoPoint point) => FromPoint(point.X, point.Y);

    /// <summary>
    /// Wraps the <c>IAccessible</c> of <paramref name="unknown"/> in a new element with a wrapper of its own; the
    /// caller keeps, and later releases, its own reference. Null for 0 or an object without <c>IAccessible</c>.
    /// </summary>
    internal static UIElement? FromComInstance(nint unknown, int childId = NativeConstants.CHILDID_SELF)
    {
        if (unknown == 0)
            return null;
        var iid = NativeMethods.IID_IAccessible;
        if (Marshal.QueryInterface(unknown, in iid, out var accessible) < 0 || accessible == 0)
            return null;
        try
        {
            var wrapper = (IAccessible)
                s_comWrappers.GetOrCreateObjectForComInstance(accessible, CreateObjectFlags.UniqueInstance);
            return new UIElement(wrapper, childId);
        }
        finally
        {
            Marshal.Release(accessible);
        }
    }

    /// <summary>
    /// Reads the state, the role and the name with one call each, checking <paramref name="cancellationToken"/> before
    /// each. False when one of the calls fails; a name the object has not got (<c>S_FALSE</c>) or does not support
    /// (<c>DISP_E_MEMBERNOTFOUND</c>, <c>E_NOTIMPL</c>) reads as null, and a role or state that is not a 32-bit integer
    /// as 0.
    /// </summary>
    internal bool TryReadIdentity(
        out ElementRole role,
        out string? name,
        out ElementState state,
        CancellationToken cancellationToken
    )
    {
        role = ElementRole.None;
        name = null;
        state = ElementState.None;
        if (_disposed)
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        var stateValue = default(ComVariant);
        if (!TryReadInt(_acc.get_accState(Self, ref stateValue), stateValue, out var stateBits))
            return false;
        if (!TryReadRoleAndName(out role, out name, cancellationToken))
            return false;
        state = (ElementState)(uint)stateBits;
        return true;
    }

    /// <summary><see cref="TryReadIdentity"/> without the state: one call fewer into the target per element.</summary>
    internal bool TryReadRoleAndName(out ElementRole role, out string? name, CancellationToken cancellationToken)
    {
        role = ElementRole.None;
        name = null;
        if (_disposed)
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        var roleValue = default(ComVariant);
        if (!TryReadInt(_acc.get_accRole(Self, ref roleValue), roleValue, out var roleNumber))
            return false;
        cancellationToken.ThrowIfCancellationRequested();
        var hr = _acc.get_accName(Self, out var text);
        if (hr < 0 && hr != DISP_E_MEMBERNOTFOUND && hr != E_NOTIMPL)
            return false;
        role = (ElementRole)roleNumber;
        name = hr >= 0 ? text : null;
        return true;
    }

    /// <summary>
    /// <see cref="Children"/>, checking <paramref name="cancellationToken"/> before reading the child count, before
    /// reading the children and before each child is wrapped; the children made so far are disposed when it is
    /// cancelled. No single call into the object is interrupted: an object with <c>IEnumVARIANT</c> hands over every
    /// child in one batched <c>AccessibleChildren</c> call, and one without it is read one <c>get_accChild</c> at a time.
    /// </summary>
    internal UIElement[] ReadChildren(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var count = ChildCount;
        if (count <= 0)
            return [];
        var self = AccessiblePointer();
        if (self == 0)
            return [];
        var children = new List<UIElement>(count);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Enumerates(self) || !CollectAccessibleChildren(self, count, children, cancellationToken))
                CollectByIndex(self, count, children, cancellationToken);
            return [.. children];
        }
        catch (Exception)
        {
            foreach (var child in children)
                child.Dispose();
            throw;
        }
        finally
        {
            Marshal.Release(self);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ((ComObject)(object)_acc).FinalRelease();
    }

    public override string ToString()
    {
        var name = Name;
        var role = RoleText;
        return string.IsNullOrEmpty(name) ? role : $"{role} \"{name}\"";
    }

    ComVariant Self => ComVariant.Create(_childId);

    IAccessible Accessible => _disposed ? throw new ObjectDisposedException(nameof(UIElement)) : _acc;

    // S_FALSE counts as a refusal: the standard proxies answer it for a control that has no such action.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Usage",
        "CA2201",
        Justification = "The inner COMException carries the HRESULT; Marshal.GetExceptionForHR returns null for S_FALSE"
    )]
    static void ThrowUnlessDone(int hr, string action)
    {
        if (hr == 0)
            return;
        var code = $"HRESULT 0x{hr:X8}";
        throw new AutomationException($"The element did not {action} ({code}).", new COMException(code, hr));
    }

    UIElement? WithChildId(int childId)
    {
        var self = AccessiblePointer();
        if (self == 0)
            return null;
        try
        {
            return FromComInstance(self, childId);
        }
        finally
        {
            Marshal.Release(self);
        }
    }

    UIElement? Sibling(int step)
    {
        using var parent = Parent;
        if (parent is null)
            return null;
        var siblings = parent.Children;
        var index = IndexAmong(siblings);
        var target = index + step;
        var sibling = index >= 0 && target >= 0 && target < siblings.Length ? siblings[target] : null;
        foreach (var other in siblings)
        {
            if (!ReferenceEquals(other, sibling))
                other.Dispose();
        }
        return sibling;
    }

    int IndexAmong(UIElement[] siblings)
    {
        var identity = IdentityPointer();
        if (identity == 0)
            return -1;
        try
        {
            for (var i = 0; i < siblings.Length; i++)
            {
                if (siblings[i]._childId == _childId && siblings[i].HasIdentity(identity))
                    return i;
            }
            return -1;
        }
        finally
        {
            Marshal.Release(identity);
        }
    }

    bool HasIdentity(nint identity)
    {
        var own = IdentityPointer();
        if (own == 0)
            return false;
        Marshal.Release(own);
        return own == identity;
    }

    // Owned pointers the caller releases, or 0: the object's IAccessible, and its IUnknown (its COM identity).
    nint AccessiblePointer() => QueryWrapped(NativeMethods.IID_IAccessible);

    nint IdentityPointer() => QueryWrapped(NativeMethods.IID_IUnknown);

    nint QueryWrapped(Guid iid)
    {
        if (_disposed || !ComWrappers.TryGetComInstance(_acc, out var unknown))
            return 0;
        try
        {
            return Marshal.QueryInterface(unknown, in iid, out var pointer) >= 0 ? pointer : 0;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    // Without IEnumVARIANT, AccessibleChildren loops get_accChild inside one call, where no token can be checked.
    static bool Enumerates(nint self)
    {
        var iid = NativeMethods.IID_IEnumVARIANT;
        if (Marshal.QueryInterface(self, in iid, out var enumerator) < 0)
            return false;
        Marshal.Release(enumerator);
        return true;
    }

    static unsafe bool CollectAccessibleChildren(
        nint self,
        int count,
        List<UIElement> children,
        CancellationToken cancellationToken
    )
    {
        var buffer = new ComVariant[count];
        int obtained;
        fixed (ComVariant* first = buffer)
        {
            if (NativeMethods.AccessibleChildren(self, 0, count, first, out obtained) < 0)
                return false;
        }
        try
        {
            for (var i = 0; i < obtained; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var element = buffer[i].VarType switch
                {
                    VarEnum.VT_DISPATCH => FromComInstance(buffer[i].GetRawDataRef<nint>()),
                    VarEnum.VT_I4 => FromComInstance(self, buffer[i].As<int>()),
                    _ => null,
                };
                if (element is not null)
                    children.Add(element);
            }
        }
        finally
        {
            for (var i = 0; i < obtained; i++)
                buffer[i].Dispose();
        }
        return obtained > 0;
    }

    void CollectByIndex(nint self, int count, List<UIElement> children, CancellationToken cancellationToken)
    {
        for (var index = 1; index <= count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_acc.get_accChild(ComVariant.Create(index), out var dispatch) < 0)
                continue;
            if (dispatch == 0)
            {
                if (FromComInstance(self, index) is { } simple)
                    children.Add(simple);
                continue;
            }
            try
            {
                if (FromComInstance(dispatch) is { } element)
                    children.Add(element);
            }
            finally
            {
                Marshal.Release(dispatch);
            }
        }
    }

    // False only when the call failed; a value that is not a 32-bit integer reads as 0. The variant is cleared either
    // way, since a server may fill it and still fail.
    static bool TryReadInt(int hr, ComVariant variant, out int value)
    {
        try
        {
            value = hr >= 0 && variant.VarType == VarEnum.VT_I4 ? variant.As<int>() : 0;
            return hr >= 0;
        }
        finally
        {
            variant.Dispose();
        }
    }
}
