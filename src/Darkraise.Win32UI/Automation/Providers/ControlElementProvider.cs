using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Automation.Providers;

/// <summary>Counts provider objects, so a test can prove that a window no client reads creates none.</summary>
internal static class AutomationProviderStats
{
    internal static int CreatedCount;
}

/// <summary>
/// The UI Automation fragment of one <see cref="Control"/>. A control with patterns supplies a subclass through
/// <see cref="Control.CreateAutomationProvider"/> that overrides <see cref="ControlTypeId"/> and
/// <see cref="GetPatternProvider"/>; both run on the window's UI thread.
/// </summary>
[GeneratedComClass]
internal partial class ControlElementProvider : IRawElementProviderSimple, IRawElementProviderFragment, IExpandCollapseProvider
{
    readonly Window? _window;
    readonly nint _hwnd;

    internal ControlElementProvider(Control control)
    {
        Control = control;
        _window = AutomationTree.WindowOf(control);
        _hwnd = _window?.Handle ?? 0;
        Interlocked.Increment(ref AutomationProviderStats.CreatedCount);
        AutomationEvents.Watch(control);
    }

    protected Control Control { get; }

    /// <summary>The handle of the window the control belongs to.</summary>
    protected nint WindowHandle => _hwnd;

    /// <summary>The <c>UIA_*ControlTypeId</c> this control reports.</summary>
    protected internal virtual int ControlTypeId =>
        Control is ContainerControl ? UiaProviderIds.GroupControlType : UiaProviderIds.CustomControlType;

    /// <summary>The pattern provider's <c>IUnknown</c> with a reference the caller owns, or 0 for a pattern this
    /// control does not support.</summary>
    protected internal virtual nint GetPatternProvider(int patternId) => 0;

    /// <summary>Whether the control opens a popup: by default, a <see cref="DropdownMenu"/> it triggers.</summary>
    protected internal virtual bool CanExpand => Control.AutomationExpandTarget is not null;

    protected internal virtual bool IsExpanded => Control.AutomationExpandTarget?.IsOpen == true;

    protected internal virtual void SetExpanded(bool expanded)
    {
        if (Control.AutomationExpandTarget is { } popup)
            popup.IsOpen = expanded;
    }

    int IRawElementProviderSimple.get_ProviderOptions() =>
        OnUiThread(() => UiaProviderIds.ProviderOptionsServerSideProvider | UiaProviderIds.ProviderOptionsUseComThreading);

    unsafe nint IRawElementProviderSimple.GetPatternProvider(int patternId) =>
        OnUiThread(() =>
            GetPatternProvider(patternId) is var own and not 0 ? own
            : patternId == UiaProviderIds.ExpandCollapsePattern && CanExpand
                ? (nint)ComInterfaceMarshaller<IExpandCollapseProvider>.ConvertToUnmanaged(this)
            : 0
        );

    void IExpandCollapseProvider.Expand() => Expand(true);

    void IExpandCollapseProvider.Collapse() => Expand(false);

    int IExpandCollapseProvider.get_ExpandCollapseState() => OnUiThread(() => IsExpanded ? 1 : 0);

    void Expand(bool expanded) =>
        OnUiThread(() =>
        {
            if (!CanExpand || !AutomationTree.IsEnabled(Control))
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            if (IsExpanded != expanded)
                SetExpanded(expanded);
            return 0;
        });

    ComVariant IRawElementProviderSimple.GetPropertyValue(int propertyId) =>
        OnUiThread(() =>
            propertyId switch
            {
                UiaProviderIds.NameProperty => AutomationTree.NameOf(Control) is { } name ? ComVariant.Create(name) : default,
                UiaProviderIds.AutomationIdProperty => Control.AutomationId is { } id ? ComVariant.Create(id) : default,
                UiaProviderIds.ControlTypeProperty => ComVariant.Create(ControlTypeId),
                UiaProviderIds.FrameworkIdProperty => ComVariant.Create(UiaProviderIds.FrameworkId),
                UiaProviderIds.IsEnabledProperty => ComVariant.Create(AutomationTree.IsEnabled(Control)),
                UiaProviderIds.IsKeyboardFocusableProperty => ComVariant.Create(
                    Control.Focusable && AutomationTree.IsEnabled(Control) && AutomationTree.IsShown(Control)
                ),
                UiaProviderIds.HasKeyboardFocusProperty => ComVariant.Create(Control.IsFocused),
                UiaProviderIds.IsOffscreenProperty => ComVariant.Create(AutomationTree.IsOffscreen(Control, _window!)),
                UiaProviderIds.IsPasswordProperty => ComVariant.Create(Control is TextBox { IsPassword: true }),
                _ => default,
            }
        );

    nint IRawElementProviderSimple.get_HostRawElementProvider() => OnUiThread(() => (nint)0);

    IRawElementProviderFragment? IRawElementProviderFragment.Navigate(int direction) =>
        OnUiThread(() => AutomationTree.Navigate(Control, _window!, direction));

    nint IRawElementProviderFragment.GetRuntimeId() => OnUiThread(() => AutomationTree.RuntimeId(Control));

    UiaRectangle IRawElementProviderFragment.get_BoundingRectangle() =>
        OnUiThread(() => AutomationTree.ScreenBounds(Control, _window!));

    nint IRawElementProviderFragment.GetEmbeddedFragmentRoots() => OnUiThread(() => (nint)0);

    void IRawElementProviderFragment.SetFocus() =>
        OnUiThread(() =>
        {
            if (!Control.Focusable || !AutomationTree.IsEnabled(Control))
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            _window!.SetFocus(Control, focusVisible: true);
            return 0;
        });

    IRawElementProviderFragmentRoot? IRawElementProviderFragment.get_FragmentRoot() =>
        OnUiThread(() => (IRawElementProviderFragmentRoot?)_window!.AutomationRoot);

    /// <summary>Runs <paramref name="call"/> on the window's UI thread once the control is still in its tree.</summary>
    protected T OnUiThread<T>(Func<T> call)
    {
        if (_window is null)
            throw UiThreadInvoker.ElementNotAvailable();
        return UiThreadInvoker.Invoke(
            _hwnd,
            () =>
            {
                if (_window.Handle != _hwnd || !AutomationTree.IsAttached(Control, _window))
                    throw UiThreadInvoker.ElementNotAvailable();
                return call();
            }
        );
    }
}

/// <summary>A <see cref="Button"/>: the Button control type and the Invoke pattern.</summary>
[GeneratedComClass]
internal sealed partial class ButtonElementProvider(Button button) : ControlElementProvider(button), IInvokeProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.ButtonControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.InvokePattern ? (nint)ComInterfaceMarshaller<IInvokeProvider>.ConvertToUnmanaged(this) : 0;

    // The click is queued rather than run inside the call: a click that opens a modal loop would otherwise hold
    // the client until the call times out.
    void IInvokeProvider.Invoke() =>
        OnUiThread(() =>
        {
            if (!AutomationTree.IsEnabled(button))
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            UiThreadInvoker.Post(WindowHandle, button.PerformClick);
            return 0;
        });
}

/// <summary>A <see cref="CheckBox"/>: the CheckBox control type and the Toggle pattern.</summary>
[GeneratedComClass]
internal sealed partial class CheckBoxElementProvider(CheckBox checkBox) : ControlElementProvider(checkBox), IToggleProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.CheckBoxControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.TogglePattern ? (nint)ComInterfaceMarshaller<IToggleProvider>.ConvertToUnmanaged(this) : 0;

    // Through the click path, so read-only, busy and three-state cycling behave as they do for the pointer.
    void IToggleProvider.Toggle() =>
        OnUiThread(() =>
        {
            if (!AutomationTree.IsEnabled(checkBox) || checkBox.IsReadOnly || checkBox.IsBusy)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            checkBox.OnClick();
            return 0;
        });

    int IToggleProvider.get_ToggleState() =>
        OnUiThread(() =>
            checkBox.IsIndeterminate ? 2
            : checkBox.IsChecked ? 1
            : 0
        );
}

/// <summary>A <see cref="TextBox"/>: the Edit control type and the Value pattern.</summary>
[GeneratedComClass]
internal sealed partial class TextBoxElementProvider(TextBox textBox) : ControlElementProvider(textBox), IValueProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.EditControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.ValuePattern ? (nint)ComInterfaceMarshaller<IValueProvider>.ConvertToUnmanaged(this) : 0;

    void IValueProvider.SetValue(string value) =>
        OnUiThread(() =>
        {
            if (!AutomationTree.IsEnabled(textBox) || textBox.IsReadOnly)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
            textBox.ReplaceTextAsInput(value);
            return 0;
        });

    // A password box can be typed into but never read back, as a native password edit behaves.
    string IValueProvider.get_Value() => OnUiThread(() => textBox.IsPassword ? "" : textBox.Text);

    bool IValueProvider.get_IsReadOnly() => OnUiThread(() => textBox.IsReadOnly || !AutomationTree.IsEnabled(textBox));
}

/// <summary>A control whose only automation trait is its control type.</summary>
[GeneratedComClass]
internal sealed partial class TypedElementProvider(Control control, int controlTypeId) : ControlElementProvider(control)
{
    protected internal override int ControlTypeId => controlTypeId;
}

/// <summary>A <see cref="ComboBox"/>: expands its dropdown, whose rows are the selectable items.</summary>
[GeneratedComClass]
internal sealed partial class ComboBoxElementProvider(ComboBox combo) : ControlElementProvider(combo), ISelectionProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.ComboBoxControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.SelectionPattern
            ? (nint)ComInterfaceMarshaller<ISelectionProvider>.ConvertToUnmanaged(this)
            : 0;

    protected internal override bool CanExpand => !combo.IsReadOnly && !combo.IsBusy;

    protected internal override bool IsExpanded => combo.IsOpen;

    protected internal override void SetExpanded(bool expanded) => combo.SetOpenFromAutomation(expanded);

    // The rows exist only while the dropdown is open, so a closed combo box reports no selected row.
    nint ISelectionProvider.GetSelection() =>
        OnUiThread(() =>
            AutomationTree.ProviderArray([
                .. combo.IsOpen && combo.DropdownList is { } list
                    ? FragmentElementProvider
                        .FragmentsOf(list)
                        .Where(f => f.IsSelected?.Invoke() == true)
                        .Select(f => FragmentElementProvider.ProviderFor(list, f)!)
                    : [],
            ])
        );

    bool ISelectionProvider.get_CanSelectMultiple() => OnUiThread(() => false);

    bool ISelectionProvider.get_IsSelectionRequired() => OnUiThread(() => false);
}

/// <summary>The panel of a <see cref="SidebarSection"/>'s items: a List whose items select one page at a time.</summary>
[GeneratedComClass]
internal sealed partial class SidebarListElementProvider(Panel host) : ControlElementProvider(host), ISelectionProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.ListControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.SelectionPattern
            ? (nint)ComInterfaceMarshaller<ISelectionProvider>.ConvertToUnmanaged(this)
            : 0;

    nint ISelectionProvider.GetSelection() =>
        OnUiThread(() =>
            AutomationTree.ProviderArray([
                .. AutomationTree
                    .ChildrenOf(host, AutomationTree.WindowOf(host)!)
                    .OfType<SidebarItem>()
                    .Where(item => item.IsActive)
                    .Select(item => item.AutomationProvider),
            ])
        );

    bool ISelectionProvider.get_CanSelectMultiple() => OnUiThread(() => false);

    // The active page may sit in another section, so this list can have none selected.
    bool ISelectionProvider.get_IsSelectionRequired() => OnUiThread(() => false);
}

/// <summary>A <see cref="SidebarItem"/>: a ListItem that is selected while its page is active.</summary>
[GeneratedComClass]
internal sealed partial class SidebarItemElementProvider(SidebarItem item) : ControlElementProvider(item), ISelectionItemProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.ListItemControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.SelectionItemPattern
            ? (nint)ComInterfaceMarshaller<ISelectionItemProvider>.ConvertToUnmanaged(this)
            : 0;

    // Queued through the click path: navigation may stop on a dialog, whose modal loop would hold the client.
    void ISelectionItemProvider.Select() =>
        OnUiThread(() =>
        {
            RequireEnabled();
            if (!item.IsActive)
                UiThreadInvoker.Post(WindowHandle, item.OnClick);
            return 0;
        });

    void ISelectionItemProvider.AddToSelection() =>
        OnUiThread(() =>
        {
            RequireEnabled();
            if (item.IsActive)
                return 0;
            if (item.Parent is ContainerControl list && list.Children.OfType<SidebarItem>().Any(other => other.IsActive))
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            UiThreadInvoker.Post(WindowHandle, item.OnClick);
            return 0;
        });

    void ISelectionItemProvider.RemoveFromSelection() =>
        OnUiThread(() =>
        {
            RequireEnabled();
            return item.IsActive ? throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)! : 0;
        });

    bool ISelectionItemProvider.get_IsSelected() => OnUiThread(() => item.IsActive);

    IRawElementProviderSimple? ISelectionItemProvider.get_SelectionContainer() =>
        OnUiThread(() => (IRawElementProviderSimple?)item.Parent?.AutomationProvider);

    void RequireEnabled()
    {
        if (!AutomationTree.IsEnabled(item))
            throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_ELEMENTNOTENABLED)!;
    }
}

/// <summary>
/// Raises UI Automation events. Every raise asks <see cref="ClientsAreListening"/> first, and every one but focus goes
/// only to a control that already has a provider: a control no client has reached has no element to report on.
/// </summary>
internal static unsafe class AutomationEvents
{
    const int AutomationFocusChangedEvent = 20005;
    const int ElementSelectedEvent = 20012;
    const int ChildrenInvalidated = 2;

    /// <summary>Whether any client listens for events; tests replace it and restore it.</summary>
    internal static Func<bool> ClientsAreListening = NativeMethods.UiaClientsAreListening;

    /// <summary>The events handed to UI Automation so far.</summary>
    internal static int RaisedCount;

    /// <summary>
    /// Subscribes a new provider to the changes its control reports through events, so they are raised for as long as
    /// the provider, which lives as long as the control, exists.
    /// </summary>
    internal static void Watch(Control control)
    {
        switch (control)
        {
            case CheckBox checkBox:
                checkBox.CheckedChanged += _ =>
                    PropertyChanged(
                        checkBox,
                        UiaProviderIds.ToggleStateProperty,
                        () =>
                            ComVariant.Create(
                                checkBox.IsIndeterminate ? 2
                                : checkBox.IsChecked ? 1
                                : 0
                            )
                    );
                break;
            case TextBox textBox:
                // A password's text is never broadcast.
                textBox.TextChanged += text =>
                {
                    if (!textBox.IsPassword)
                        PropertyChanged(textBox, UiaProviderIds.ValueValueProperty, () => ComVariant.Create(text));
                };
                break;
            case SegmentedControl segments:
                segments.SelectionChanged += _ => ElementSelected(segments);
                break;
            case DataGrid grid:
                grid.SelectionChanged += _ => ElementSelected(grid);
                break;
        }
    }

    /// <summary>Focus moved to <paramref name="control"/>. This creates its provider: a client reads the newly focused
    /// element at once.</summary>
    internal static void FocusChanged(Control control)
    {
        if (!ClientsAreListening() || AutomationTree.WindowOf(control) is null)
            return;
        Raise(control.AutomationProvider, pointer => NativeMethods.UiaRaiseAutomationEvent(pointer, AutomationFocusChangedEvent));
    }

    /// <summary>The children of <paramref name="parent"/>, controls or painted parts, changed.</summary>
    internal static void ChildrenChanged(Control parent)
    {
        if (!ClientsAreListening())
            return;
        IRawElementProviderSimple? provider = parent is Window window
            ? window.ExistingAutomationRoot
            : parent.ExistingAutomationProvider;
        if (provider is null)
            return;
        // The root's runtime id comes from its window handle, which UI Automation fills in itself.
        int[] runtimeId = parent is Window ? [] : [UiaProviderIds.AppendRuntimeId, parent.AutomationKey];
        Raise(
            provider,
            pointer =>
            {
                fixed (int* ids = runtimeId)
                    return NativeMethods.UiaRaiseStructureChangedEvent(pointer, ChildrenInvalidated, ids, runtimeId.Length);
            }
        );
    }

    internal static void PropertyChanged(Control control, int propertyId, bool value) =>
        PropertyChanged(control, propertyId, () => ComVariant.Create(value));

    internal static void PropertyChanged(Control control, int propertyId, int value) =>
        PropertyChanged(control, propertyId, () => ComVariant.Create(value));

    internal static void NameChanged(Control control) =>
        PropertyChanged(control, UiaProviderIds.NameProperty, () => ComVariant.Create(AutomationTree.NameOf(control) ?? ""));

    /// <summary>A client says <paramref name="text"/>, for <paramref name="control"/>, though the focus does not move.</summary>
    internal static void Announce(Control control, string text, bool interrupts)
    {
        const int Other = 4;
        const int All = 2;
        const int ImportantMostRecent = 1;
        if (!ClientsAreListening() || AutomationTree.WindowOf(control) is null || !AutomationTree.IsShown(control))
            return;
        if (Announced is { } heard)
        {
            heard(control, text);
            return;
        }
        IRawElementProviderSimple provider = control is Window window ? window.AutomationRoot : control.AutomationProvider;
        Raise(
            provider,
            pointer =>
                NativeMethods.UiaRaiseNotificationEvent(pointer, Other, interrupts ? ImportantMostRecent : All, text, "Darkraise")
        );
    }

    /// <summary>Hears the announcements in place of UI Automation, for a test.</summary>
    internal static Action<Control, string>? Announced;

    /// <summary>The new value is built only once a client listens; the old one is left empty, which UI Automation
    /// allows.</summary>
    static void PropertyChanged(Control control, int propertyId, Func<ComVariant> newValue)
    {
        if (!ClientsAreListening() || control.ExistingAutomationProvider is not { } provider)
            return;
        var value = newValue();
        try
        {
            Raise(
                provider,
                pointer =>
                    NativeMethods.UiaRaiseAutomationPropertyChangedEvent(
                        pointer,
                        propertyId,
                        default,
                        ComVariantPassThrough.ConvertToUnmanaged(value)
                    )
            );
        }
        finally
        {
            value.Dispose();
        }
    }

    /// <summary>The selected painted part of <paramref name="owner"/> changed.</summary>
    internal static void ElementSelected(Control owner)
    {
        if (!ClientsAreListening() || owner.ExistingAutomationProvider is null)
            return;
        AutomationFragment? selected;
        try
        {
            selected = FragmentElementProvider
                .FragmentsOf(owner)
                .FirstOrDefault(part => part.ParentKey == -1 && part.IsSelected?.Invoke() == true);
        }
        catch (Exception)
        {
            // The parts read the consumer's own cell getters. One that throws must not undo the selection that is only
            // being reported here; the same getter still fails where the grid draws or sorts the cell.
            return;
        }
        if (selected is not null)
            Raise(
                new FragmentElementProvider(owner, selected.RuntimeKey),
                pointer => NativeMethods.UiaRaiseAutomationEvent(pointer, ElementSelectedEvent)
            );
    }

    // The HRESULT is dropped: an event no client takes is not a failure of the change that raised it.
    static void Raise(IRawElementProviderSimple provider, Func<nint, int> raise)
    {
        var pointer = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider);
        try
        {
            Interlocked.Increment(ref RaisedCount);
            _ = raise(pointer);
        }
        catch (EntryPointNotFoundException)
        {
            // A Windows older than the event.
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }
}

/// <summary>
/// A <see cref="ModalDialog"/>: the Window control type and the Window pattern. It is modal and cannot be resized, and
/// Close runs the dialog's Escape path, so a dialog Escape cannot close refuses it.
/// </summary>
[GeneratedComClass]
internal sealed partial class ModalDialogElementProvider(ModalDialog dialog) : ControlElementProvider(dialog), IWindowProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.WindowControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId == UiaProviderIds.WindowPattern ? (nint)ComInterfaceMarshaller<IWindowProvider>.ConvertToUnmanaged(this) : 0;

    void IWindowProvider.SetVisualState(int state) =>
        OnUiThread(() => state == 0 ? 0 : throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!);

    // Queued like a click: a Closing handler may open another dialog.
    void IWindowProvider.Close() =>
        OnUiThread(() =>
        {
            if (!dialog.CanCloseAsEscape)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            UiThreadInvoker.Post(WindowHandle, dialog.CloseAsEscape);
            return 0;
        });

    bool IWindowProvider.WaitForInputIdle(int milliseconds) => OnUiThread(() => true);

    bool IWindowProvider.get_CanMaximize() => OnUiThread(() => false);

    bool IWindowProvider.get_CanMinimize() => OnUiThread(() => false);

    bool IWindowProvider.get_IsModal() => OnUiThread(() => true);

    // WindowVisualState Normal.
    int IWindowProvider.get_WindowVisualState() => OnUiThread(() => 0);

    // WindowInteractionState ReadyForUserInteraction, or Running while it is busy.
    int IWindowProvider.get_WindowInteractionState() => OnUiThread(() => dialog.IsBusy ? 0 : 2);

    bool IWindowProvider.get_IsTopmost() => OnUiThread(() => true);
}

/// <summary>
/// A <see cref="DataGrid"/>: the DataGrid control type with Grid, Table, Selection and Scroll. Its rows and cells are
/// painted parts, and only the realised rows are listed, so <see cref="IGridProvider.GetItem"/> scrolls a row into view
/// before it answers. Selection reports the selected rows that are realised.
/// </summary>
[GeneratedComClass]
internal sealed partial class DataGridElementProvider(DataGrid grid)
    : ControlElementProvider(grid),
        IGridProvider,
        ITableProvider,
        ISelectionProvider,
        IScrollProvider
{
    protected internal override int ControlTypeId => UiaProviderIds.DataGridControlType;

    protected internal override unsafe nint GetPatternProvider(int patternId) =>
        patternId switch
        {
            UiaProviderIds.GridPattern => (nint)ComInterfaceMarshaller<IGridProvider>.ConvertToUnmanaged(this),
            UiaProviderIds.TablePattern => (nint)ComInterfaceMarshaller<ITableProvider>.ConvertToUnmanaged(this),
            UiaProviderIds.SelectionPattern => (nint)ComInterfaceMarshaller<ISelectionProvider>.ConvertToUnmanaged(this),
            UiaProviderIds.ScrollPattern => (nint)ComInterfaceMarshaller<IScrollProvider>.ConvertToUnmanaged(this),
            _ => 0,
        };

    IRawElementProviderSimple? IGridProvider.GetItem(int row, int column) =>
        OnUiThread(() =>
        {
            if (row < 0 || row >= grid.AutomationRowCount || column < 0 || column >= grid.Columns.Count)
                throw new ArgumentException($"No cell at row {row}, column {column}.");
            grid.ScrollIntoViewFromAutomation(row);
            return (IRawElementProviderSimple?)
                FragmentElementProvider.ProviderFor(
                    grid,
                    Parts().FirstOrDefault(part => part.GridRow == row && part.GridColumn == column)
                );
        });

    int IGridProvider.get_RowCount() => OnUiThread(() => grid.AutomationRowCount);

    int IGridProvider.get_ColumnCount() => OnUiThread(() => grid.Columns.Count);

    nint ITableProvider.GetRowHeaders() => OnUiThread(() => AutomationTree.ProviderArray([]));

    nint ITableProvider.GetColumnHeaders() =>
        OnUiThread(() => ProvidersOf(part => part.ControlTypeId == UiaProviderIds.HeaderItemControlType));

    // Row major: a row is one item, read across its cells.
    int ITableProvider.get_RowOrColumnMajor() => OnUiThread(() => 0);

    nint ISelectionProvider.GetSelection() =>
        OnUiThread(() =>
            ProvidersOf(part => part.ControlTypeId == UiaProviderIds.DataItemControlType && part.IsSelected?.Invoke() == true)
        );

    bool ISelectionProvider.get_CanSelectMultiple() => OnUiThread(() => grid.SelectionMode == DataGridSelectionMode.Multiple);

    bool ISelectionProvider.get_IsSelectionRequired() => OnUiThread(() => false);

    void IScrollProvider.Scroll(int horizontalAmount, int verticalAmount) =>
        OnUiThread(() =>
        {
            if (horizontalAmount != UiaProviderIds.ScrollNoAmount)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            grid.ScrollFromAutomation(verticalAmount);
            return 0;
        });

    void IScrollProvider.SetScrollPercent(double horizontalPercent, double verticalPercent) =>
        OnUiThread(() =>
        {
            if (horizontalPercent != UiaProviderIds.ScrollPatternNoScroll)
                throw Marshal.GetExceptionForHR(UiaProviderIds.UIA_E_INVALIDOPERATION)!;
            if (verticalPercent == UiaProviderIds.ScrollPatternNoScroll)
                return 0;
            if (verticalPercent is < 0 or > 100)
                throw new ArgumentException($"Scroll percent {verticalPercent} is outside 0 to 100.");
            grid.SetScrollPercentFromAutomation(verticalPercent);
            return 0;
        });

    double IScrollProvider.get_HorizontalScrollPercent() => OnUiThread(() => UiaProviderIds.ScrollPatternNoScroll);

    double IScrollProvider.get_VerticalScrollPercent() => OnUiThread(() => grid.AutomationScrollPercent);

    double IScrollProvider.get_HorizontalViewSize() => OnUiThread(() => 100.0);

    double IScrollProvider.get_VerticalViewSize() => OnUiThread(() => grid.AutomationViewPercent);

    bool IScrollProvider.get_HorizontallyScrollable() => OnUiThread(() => false);

    bool IScrollProvider.get_VerticallyScrollable() => OnUiThread(() => grid.AutomationCanScroll);

    IReadOnlyList<AutomationFragment> Parts() => FragmentElementProvider.FragmentsOf(grid);

    nint ProvidersOf(Func<AutomationFragment, bool> match) =>
        AutomationTree.ProviderArray([
            .. Parts().Where(match).Select(part => (IRawElementProviderSimple)FragmentElementProvider.ProviderFor(grid, part)!),
        ]);
}

/// <summary>
/// The automation view of a window's retained control tree, read on the window's UI thread. Hidden controls and
/// their subtrees are left out. Overlays (modal dialogs, toasts, drawers, and the menus and popovers that own a
/// popup HWND) are children of the window's root wherever they sit in the tree. A control's painted parts
/// (<see cref="IAutomationFragmentSource"/>) follow its child controls.
/// </summary>
internal static class AutomationTree
{
    /// <summary>The window whose tree <paramref name="control"/> belongs to, or null when it is detached.</summary>
    internal static Window? WindowOf(Control control)
    {
        if (control.IsDisposed)
            return null;
        var node = control;
        while (node.Parent is { } parent)
            node = parent;
        if (node is Window window)
            return window;
        return node.OwnerWindow is { } owner && IsOpenPopup(owner, node) ? owner : null;
    }

    internal static bool IsAttached(Control control, Window window) => ReferenceEquals(WindowOf(control), window);

    static bool IsOpenPopup(Window window, Control control) =>
        window.InputRouter?.OpenOverlays.Any(overlay => ReferenceEquals(overlay, control)) == true;

    /// <summary>Whether the control and every ancestor up to its window are visible.</summary>
    internal static bool IsShown(Control control)
    {
        for (Control? node = control; node is not null; node = node.Parent)
            if (!node.Visible || node.IsDisposed)
                return false;
        return true;
    }

    internal static bool IsEnabled(Control control)
    {
        for (Control? node = control; node is not null; node = node.Parent)
            if (!node.Enabled)
                return false;
        return true;
    }

    /// <summary>The caption UI Automation reports: the explicit name, the control's own text, or its field's label.</summary>
    internal static string? NameOf(Control control)
    {
        if (control.AutomationName is { } explicitName)
            return explicitName;
        var own = control switch
        {
            Button button => button.Text,
            Label label => label.Text,
            FilterChip chip => chip.Text,
            CheckBox checkBox => checkBox.Text,
            RadioButton radio => radio.Text,
            Toggle toggle => toggle.Text,
            SidebarItem item => item.Label,
            ModalDialog dialog => dialog.Title,
            NotificationCard card => string.Join(' ', new[] { card.Title, card.Message }.Where(part => part.Length > 0)),
            _ => null,
        };
        if (!string.IsNullOrEmpty(own))
            return own;
        for (var node = control.Parent; node is not null and not Window; node = node.Parent)
            if (node is Field { Label.Length: > 0 } field)
                return field.Label;
        return null;
    }

    internal static IRawElementProviderFragment? Navigate(Control control, Window window, int direction) =>
        direction switch
        {
            UiaProviderIds.NavigateParent => ProviderOf(ParentOf(control, window), window),
            UiaProviderIds.NavigateNextSibling => NextSibling(control, window),
            UiaProviderIds.NavigatePreviousSibling => ProviderOf(Sibling(control, window, -1), window),
            UiaProviderIds.NavigateFirstChild => ChildrenOf(control, window) is [var first, ..]
                ? ProviderOf(first, window)
                : FragmentElementProvider.ProviderFor(control, TopFragments(control).FirstOrDefault()),
            UiaProviderIds.NavigateLastChild => TopFragments(control).LastOrDefault() is { } part
                ? FragmentElementProvider.ProviderFor(control, part)
            : ChildrenOf(control, window) is [.., var last] ? ProviderOf(last, window)
            : null,
            _ => null,
        };

    static IEnumerable<AutomationFragment> TopFragments(Control control) =>
        FragmentElementProvider.FragmentsOf(control).Where(fragment => fragment.ParentKey == -1);

    /// <summary>The next listed control, or after the last one its parent's first painted part.</summary>
    static IRawElementProviderFragment? NextSibling(Control control, Window window)
    {
        if (ParentOf(control, window) is not { } parent)
            return null;
        var siblings = ChildrenOf(parent, window);
        var index = siblings.IndexOf(control);
        if (index < 0)
            return null;
        return index + 1 < siblings.Count
            ? ProviderOf(siblings[index + 1], window)
            : FragmentElementProvider.ProviderFor(parent, TopFragments(parent).FirstOrDefault());
    }

    internal static IRawElementProviderFragment? ProviderOf(Control? control, Window window) =>
        control switch
        {
            null => null,
            Window => window.AutomationRoot,
            _ => control.AutomationProvider,
        };

    /// <summary>The controls UI Automation lists under <paramref name="control"/>, in order.</summary>
    internal static List<Control> ChildrenOf(Control control, Window window)
    {
        var children = new List<Control>();
        if (control is Window)
        {
            foreach (var child in window.Children)
                if (IsListed(child))
                    children.Add(child);
            foreach (var child in window.Children)
                if (IsListed(child) && child is ContainerControl container)
                    CollectNestedOverlays(container, children);
            if (window.InputRouter is { } router)
                foreach (var overlay in router.OpenOverlays)
                    if (overlay is Control { Parent: null } popup && IsListed(popup) && !children.Contains(popup))
                        children.Add(popup);
        }
        else if (control is ContainerControl container)
        {
            foreach (var child in container.Children)
                if (IsListed(child) && !child.IsTopmostOverlay)
                    children.Add(child);
        }
        return children;
    }

    static bool IsListed(Control control) => control.Visible && !control.IsDisposed;

    static void CollectNestedOverlays(ContainerControl container, List<Control> into)
    {
        foreach (var child in container.Children)
        {
            if (!IsListed(child))
                continue;
            if (child.IsTopmostOverlay)
                into.Add(child);
            if (child is ContainerControl nested)
                CollectNestedOverlays(nested, into);
        }
    }

    static Control? ParentOf(Control control, Window window) =>
        control switch
        {
            Window => null,
            { Parent: null } or { IsTopmostOverlay: true } => window,
            _ => control.Parent,
        };

    static Control? Sibling(Control control, Window window, int step)
    {
        if (ParentOf(control, window) is not { } parent)
            return null;
        var siblings = ChildrenOf(parent, window);
        var index = siblings.IndexOf(control);
        if (index < 0)
            return null;
        index += step;
        return index >= 0 && index < siblings.Count ? siblings[index] : null;
    }

    /// <summary>The control's rectangle in physical screen pixels.</summary>
    internal static UiaRectangle ScreenBounds(Control control, Window window) =>
        ScreenBounds(control, window, new Rectangle(0, 0, control.Width, control.Height));

    /// <summary>A rectangle in <paramref name="control"/>'s local coordinates, in physical screen pixels.</summary>
    internal static UiaRectangle ScreenBounds(Control control, Window window, Rectangle local)
    {
        var (host, x, y, scaleX, scaleY) = CoordinateMapper.ToHwndClient(control);
        if (host == 0)
            return default;
        var scale = host == window.Handle ? window.DpiScale : DpiUtil.ScaleFor(host);
        var origin = new POINT();
        NativeMethods.ClientToScreen(host, ref origin);
        return new UiaRectangle(
            origin.X + (x + local.X * scaleX) * scale,
            origin.Y + (y + local.Y * scaleY) * scale,
            local.Width * scaleX * scale,
            local.Height * scaleY * scale
        );
    }

    /// <summary>Hidden, or wholly outside its host window's client area.</summary>
    internal static bool IsOffscreen(Control control, Window window)
    {
        if (!IsShown(control))
            return true;
        var (host, _, _, _, _) = CoordinateMapper.ToHwndClient(control);
        if (host == 0 || !NativeMethods.GetClientRect(host, out var client))
            return true;
        var bounds = ScreenBounds(control, window);
        var origin = new POINT();
        NativeMethods.ClientToScreen(host, ref origin);
        double left = bounds.Left - origin.X,
            top = bounds.Top - origin.Y;
        return bounds.Width <= 0
            || bounds.Height <= 0
            || left >= client.Right
            || top >= client.Bottom
            || left + bounds.Width <= client.Left
            || top + bounds.Height <= client.Top;
    }

    /// <summary>The deepest listed control under a screen point, or null when none is.</summary>
    internal static Control? ControlAt(Window window, double x, double y)
    {
        Control? found = null;
        var children = ChildrenOf(window, window);
        while (true)
        {
            Control? hit = null;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                var bounds = ScreenBounds(children[i], window);
                if (x >= bounds.Left && x < bounds.Left + bounds.Width && y >= bounds.Top && y < bounds.Top + bounds.Height)
                {
                    hit = children[i];
                    break;
                }
            }
            if (hit is null)
                return found;
            found = hit;
            children = ChildrenOf(hit, window);
        }
    }

    /// <summary>A <c>SAFEARRAY</c> of ints the caller owns: <see cref="UiaProviderIds.AppendRuntimeId"/>, then the
    /// control's key.</summary>
    internal static nint RuntimeId(Control control) => RuntimeId([UiaProviderIds.AppendRuntimeId, control.AutomationKey]);

    /// <summary>The runtime id of the painted part <paramref name="key"/> of <paramref name="owner"/>.</summary>
    internal static nint RuntimeId(Control owner, int key) =>
        RuntimeId([UiaProviderIds.AppendRuntimeId, owner.AutomationKey, key]);

    static unsafe nint RuntimeId(ReadOnlySpan<int> ids)
    {
        var array = NativeMethods.SafeArrayCreateVector(NativeMethods.VT_I4, 0, (uint)ids.Length);
        if (array == 0)
            throw Marshal.GetExceptionForHR(unchecked((int)0x8007000E))!;
        int* data;
        Marshal.ThrowExceptionForHR(NativeMethods.SafeArrayAccessData(array, (void**)&data));
        ids.CopyTo(new Span<int>(data, ids.Length));
        _ = NativeMethods.SafeArrayUnaccessData(array);
        return array;
    }

    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    internal static unsafe nint ProviderArray(IReadOnlyList<IRawElementProviderSimple> providers)
    {
        var array = NativeMethods.SafeArrayCreateVector(NativeMethods.VT_UNKNOWN, 0, (uint)providers.Count);
        if (array == 0)
            throw Marshal.GetExceptionForHR(unchecked((int)0x8007000E))!;
        nint* data;
        Marshal.ThrowExceptionForHR(NativeMethods.SafeArrayAccessData(array, (void**)&data));
        // Each element takes the reference ConvertToUnmanaged returns; destroying the array releases it.
        for (var i = 0; i < providers.Count; i++)
            data[i] = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(providers[i]);
        _ = NativeMethods.SafeArrayUnaccessData(array);
        return array;
    }
}
