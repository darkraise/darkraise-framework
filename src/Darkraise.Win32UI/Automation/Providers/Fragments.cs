using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Automation.Providers;

/// <summary>The UI Automation patterns an <see cref="AutomationFragment"/> answers for.</summary>
[Flags]
public enum AutomationPatterns
{
    None = 0,
    Invoke = 1,
    SelectionItem = 2,
    Toggle = 4,
    ScrollItem = 8,
    GridItem = 16,
    TableItem = 32,
}

/// <summary>
/// One painted part of a control (a segment, a page button, a row) as UI Automation sees it. <c>RuntimeKey</c>
/// identifies the part while it exists and is never -1; a part that is replaced gets a new key, so a client holding
/// the old element is told it is gone. <c>ControlTypeId</c> is the <c>UIA_*ControlTypeId</c> it reports,
/// <c>Bounds</c> its rectangle in the owner control's local coordinates, and <c>ParentKey</c> the key of the part it
/// is a child of, or -1 for the owner control. A GridItem part is a cell at <c>GridRow</c>, <c>GridColumn</c> of the owner
/// control, and its TableItem column headers are the owner's HeaderItem parts with the same <c>GridColumn</c>.
/// </summary>
public sealed record AutomationFragment(
    int RuntimeKey,
    int ControlTypeId,
    string Name,
    Rectangle Bounds,
    AutomationPatterns Patterns,
    Action? Invoke,
    Func<bool>? IsSelected,
    Action? Select,
    Func<bool>? IsToggled = null,
    Action? Toggle = null,
    Action? ScrollIntoView = null,
    int GridRow = -1,
    int GridColumn = -1,
    int ParentKey = -1
);

/// <summary>A control whose painted parts UI Automation lists after its child controls.</summary>
public interface IAutomationFragmentSource
{
    /// <summary>Every part, flat, in tree order; read on the UI thread whenever a client asks.</summary>
    IReadOnlyList<AutomationFragment> GetAutomationFragments();
}

/// <summary>
/// The UI Automation element of one <see cref="AutomationFragment"/>. It holds only the owner and the key: every call
/// reads the owner's current parts, so a part that has gone answers <c>UIA_E_ELEMENTNOTAVAILABLE</c>.
/// </summary>
[GeneratedComClass]
internal sealed partial class FragmentElementProvider
    : IRawElementProviderSimple,
        IRawElementProviderFragment,
        IInvokeProvider,
        ISelectionItemProvider,
        IToggleProvider,
        IScrollItemProvider,
        IGridItemProvider,
        ITableItemProvider
{
    readonly Control _owner;
    readonly Window? _window;
    readonly nint _hwnd;
    readonly int _key;

    internal FragmentElementProvider(Control owner, int key)
    {
        _owner = owner;
        _key = key;
        _window = AutomationTree.WindowOf(owner);
        _hwnd = _window?.Handle ?? 0;
        Interlocked.Increment(ref AutomationProviderStats.CreatedCount);
    }

    int IRawElementProviderSimple.get_ProviderOptions() =>
        OnUiThread(_ => UiaProviderIds.ProviderOptionsServerSideProvider | UiaProviderIds.ProviderOptionsUseComThreading);

    unsafe nint IRawElementProviderSimple.GetPatternProvider(int patternId) =>
        OnUiThread(fragment =>
            patternId switch
            {
                UiaProviderIds.InvokePattern when fragment.Patterns.HasFlag(AutomationPatterns.Invoke) => (nint)
                    ComInterfaceMarshaller<IInvokeProvider>.ConvertToUnmanaged(this),
                UiaProviderIds.SelectionItemPattern when fragment.Patterns.HasFlag(AutomationPatterns.SelectionItem) => (nint)
                    ComInterfaceMarshaller<ISelectionItemProvider>.ConvertToUnmanaged(this),
                UiaProviderIds.TogglePattern when fragment.Patterns.HasFlag(AutomationPatterns.Toggle) => (nint)
                    ComInterfaceMarshaller<IToggleProvider>.ConvertToUnmanaged(this),
                UiaProviderIds.ScrollItemPattern when fragment.Patterns.HasFlag(AutomationPatterns.ScrollItem) => (nint)
                    ComInterfaceMarshaller<IScrollItemProvider>.ConvertToUnmanaged(this),
                UiaProviderIds.GridItemPattern when fragment.Patterns.HasFlag(AutomationPatterns.GridItem) => (nint)
                    ComInterfaceMarshaller<IGridItemProvider>.ConvertToUnmanaged(this),
                UiaProviderIds.TableItemPattern when fragment.Patterns.HasFlag(AutomationPatterns.TableItem) => (nint)
                    ComInterfaceMarshaller<ITableItemProvider>.ConvertToUnmanaged(this),
                _ => 0,
            }
        );

    ComVariant IRawElementProviderSimple.GetPropertyValue(int propertyId) =>
        OnUiThread(fragment =>
            propertyId switch
            {
                UiaProviderIds.NameProperty => ComVariant.Create(fragment.Name),
                UiaProviderIds.ControlTypeProperty => ComVariant.Create(fragment.ControlTypeId),
                UiaProviderIds.FrameworkIdProperty => ComVariant.Create(UiaProviderIds.FrameworkId),
                UiaProviderIds.IsEnabledProperty => ComVariant.Create(AutomationTree.IsEnabled(_owner)),
                UiaProviderIds.IsKeyboardFocusableProperty => ComVariant.Create(false),
                UiaProviderIds.HasKeyboardFocusProperty => ComVariant.Create(false),
                UiaProviderIds.IsOffscreenProperty => ComVariant.Create(AutomationTree.IsOffscreen(_owner, _window!)),
                _ => default,
            }
        );

    nint IRawElementProviderSimple.get_HostRawElementProvider() => OnUiThread(_ => (nint)0);

    IRawElementProviderFragment? IRawElementProviderFragment.Navigate(int direction) =>
        OnUiThread(fragment =>
        {
            var fragments = FragmentsOf(_owner);
            switch (direction)
            {
                case UiaProviderIds.NavigateParent:
                    return fragment.ParentKey == -1
                        ? _owner.AutomationProvider
                        : ProviderFor(_owner, fragments.FirstOrDefault(f => f.RuntimeKey == fragment.ParentKey));
                case UiaProviderIds.NavigateNextSibling:
                case UiaProviderIds.NavigatePreviousSibling:
                    var siblings = fragments.Where(f => f.ParentKey == fragment.ParentKey).ToList();
                    var index = siblings.FindIndex(f => f.RuntimeKey == _key);
                    index += direction == UiaProviderIds.NavigateNextSibling ? 1 : -1;
                    if (index >= 0 && index < siblings.Count)
                        return ProviderFor(_owner, siblings[index]);
                    // The owner lists its child controls before its top-level parts.
                    return index < 0 && fragment.ParentKey == -1
                        ? AutomationTree.ProviderOf(AutomationTree.ChildrenOf(_owner, _window!).LastOrDefault(), _window!)
                        : null;
                case UiaProviderIds.NavigateFirstChild:
                    return ProviderFor(_owner, fragments.FirstOrDefault(f => f.ParentKey == _key));
                case UiaProviderIds.NavigateLastChild:
                    return ProviderFor(_owner, fragments.LastOrDefault(f => f.ParentKey == _key));
                default:
                    return null;
            }
        });

    nint IRawElementProviderFragment.GetRuntimeId() => OnUiThread(_ => AutomationTree.RuntimeId(_owner, _key));

    UiaRectangle IRawElementProviderFragment.get_BoundingRectangle() =>
        OnUiThread(fragment => AutomationTree.ScreenBounds(_owner, _window!, fragment.Bounds));

    nint IRawElementProviderFragment.GetEmbeddedFragmentRoots() => OnUiThread(_ => (nint)0);

    // A part is not a tab stop of its own; focusing it focuses the control that paints it.
    void IRawElementProviderFragment.SetFocus() =>
        OnUiThread(_ =>
        {
            if (!_owner.Focusable || !AutomationTree.IsEnabled(_owner))
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            _window!.SetFocus(_owner, focusVisible: true);
            return 0;
        });

    IRawElementProviderFragmentRoot? IRawElementProviderFragment.get_FragmentRoot() =>
        OnUiThread(_ => (IRawElementProviderFragmentRoot?)_window!.AutomationRoot);

    // Queued like a button's click, so an action that opens a modal loop does not hold the client.
    void IInvokeProvider.Invoke() =>
        OnUiThread(fragment =>
        {
            var invoke = RequireEnabled(fragment.Invoke);
            UiThreadInvoker.Post(_hwnd, invoke);
            return 0;
        });

    void ISelectionItemProvider.Select() =>
        OnUiThread(fragment =>
        {
            RequireEnabled(fragment.Select)();
            return 0;
        });

    // The owners so far select one part at a time, so adding to a selection held by another part is refused.
    void ISelectionItemProvider.AddToSelection() =>
        OnUiThread(fragment =>
        {
            var select = RequireEnabled(fragment.Select);
            if (fragment.IsSelected?.Invoke() == true)
                return 0;
            if (
                FragmentsOf(_owner)
                    .Any(f => f.RuntimeKey != _key && f.ParentKey == fragment.ParentKey && f.IsSelected?.Invoke() == true)
            )
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            select();
            return 0;
        });

    void ISelectionItemProvider.RemoveFromSelection() =>
        OnUiThread(fragment =>
        {
            RequireEnabled(fragment.Select);
            if (fragment.IsSelected?.Invoke() == true)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            return 0;
        });

    bool ISelectionItemProvider.get_IsSelected() => OnUiThread(fragment => fragment.IsSelected?.Invoke() == true);

    IRawElementProviderSimple? ISelectionItemProvider.get_SelectionContainer() =>
        OnUiThread(_ => (IRawElementProviderSimple?)_owner.AutomationProvider);

    void IToggleProvider.Toggle() =>
        OnUiThread(fragment =>
        {
            RequireEnabled(fragment.Toggle)();
            return 0;
        });

    int IToggleProvider.get_ToggleState() => OnUiThread(fragment => fragment.IsToggled?.Invoke() == true ? 1 : 0);

    void IScrollItemProvider.ScrollIntoView() =>
        OnUiThread(fragment =>
        {
            (fragment.ScrollIntoView ?? throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!)();
            return 0;
        });

    int IGridItemProvider.get_Row() => OnUiThread(fragment => fragment.GridRow);

    int IGridItemProvider.get_Column() => OnUiThread(fragment => fragment.GridColumn);

    int IGridItemProvider.get_RowSpan() => OnUiThread(_ => 1);

    int IGridItemProvider.get_ColumnSpan() => OnUiThread(_ => 1);

    IRawElementProviderSimple? IGridItemProvider.get_ContainingGrid() =>
        OnUiThread(_ => (IRawElementProviderSimple?)_owner.AutomationProvider);

    nint ITableItemProvider.GetRowHeaderItems() => OnUiThread(_ => AutomationTree.ProviderArray([]));

    nint ITableItemProvider.GetColumnHeaderItems() =>
        OnUiThread(fragment =>
            AutomationTree.ProviderArray([
                .. FragmentsOf(_owner)
                    .Where(header =>
                        header.ControlTypeId == UiaProviderIds.HeaderItemControlType && header.GridColumn == fragment.GridColumn
                    )
                    .Select(header => ProviderFor(_owner, header)!),
            ])
        );

    T RequireEnabled<T>(T? action)
        where T : Delegate
    {
        if (action is null || !AutomationTree.IsEnabled(_owner))
            throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
        return action;
    }

    internal static IReadOnlyList<AutomationFragment> FragmentsOf(Control owner) =>
        owner is IAutomationFragmentSource source ? source.GetAutomationFragments() : [];

    internal static FragmentElementProvider? ProviderFor(Control owner, AutomationFragment? fragment) =>
        fragment is null ? null : new FragmentElementProvider(owner, fragment.RuntimeKey);

    /// <summary>Runs <paramref name="call"/> on the UI thread with the part's current state, once the owner is still
    /// in its window's tree and still has the part.</summary>
    T OnUiThread<T>(Func<AutomationFragment, T> call)
    {
        if (_window is null)
            throw UiThreadInvoker.ElementNotAvailable();
        return UiThreadInvoker.Invoke(
            _hwnd,
            () =>
            {
                if (_window.Handle != _hwnd || !AutomationTree.IsAttached(_owner, _window))
                    throw UiThreadInvoker.ElementNotAvailable();
                var fragment = FragmentsOf(_owner).FirstOrDefault(f => f.RuntimeKey == _key);
                return fragment is null ? throw UiThreadInvoker.ElementNotAvailable() : call(fragment);
            }
        );
    }
}

/// <summary>A List whose painted parts are single-select ListItems (segments, a combo box's dropdown rows).</summary>
[GeneratedComClass]
internal sealed partial class FragmentListElementProvider(Control owner, bool selectionRequired)
    : ControlElementProvider(owner),
        ISelectionProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.ListControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.SelectionPattern
            ? (nint)ComInterfaceMarshaller<ISelectionProvider>.ConvertToUnmanaged(this)
            : 0;

    nint ISelectionProvider.GetSelection() =>
        OnUiThread(() =>
            AutomationTree.ProviderArray([
                .. FragmentElementProvider
                    .FragmentsOf(Control)
                    .Where(f => f.IsSelected?.Invoke() == true)
                    .Select(f => FragmentElementProvider.ProviderFor(Control, f)!),
            ])
        );

    bool ISelectionProvider.get_CanSelectMultiple() => OnUiThread(() => false);

    bool ISelectionProvider.get_IsSelectionRequired() => OnUiThread(() => selectionRequired);
}
