using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Providers;

/// <summary>UI Automation provider ids and values (UIAutomationCore.h, UIAutomationClient.h).</summary>
internal static class UiaProviderIds
{
    public const int ProviderOptionsServerSideProvider = 0x2;
    public const int ProviderOptionsUseComThreading = 0x20;

    public const int ControlTypeProperty = 30003;
    public const int NameProperty = 30005;
    public const int HasKeyboardFocusProperty = 30008;
    public const int IsKeyboardFocusableProperty = 30009;
    public const int IsEnabledProperty = 30010;
    public const int IsPasswordProperty = 30019;
    public const int AutomationIdProperty = 30011;
    public const int ValueValueProperty = 30045;
    public const int ExpandCollapseStateProperty = 30070;
    public const int ToggleStateProperty = 30086;
    public const int IsOffscreenProperty = 30022;
    public const int FrameworkIdProperty = 30024;

    public const int InvokePattern = 10000;
    public const int SelectionPattern = 10001;
    public const int ValuePattern = 10002;
    public const int ScrollPattern = 10004;
    public const int ExpandCollapsePattern = 10005;
    public const int GridPattern = 10006;
    public const int GridItemPattern = 10007;
    public const int WindowPattern = 10009;
    public const int SelectionItemPattern = 10010;
    public const int TablePattern = 10012;
    public const int TableItemPattern = 10013;
    public const int TogglePattern = 10015;
    public const int ScrollItemPattern = 10017;

    public const int ButtonControlType = 50000;
    public const int CheckBoxControlType = 50002;
    public const int ComboBoxControlType = 50003;
    public const int EditControlType = 50004;
    public const int ListItemControlType = 50007;
    public const int ListControlType = 50008;
    public const int MenuControlType = 50009;
    public const int MenuItemControlType = 50011;
    public const int TextControlType = 50020;
    public const int CustomControlType = 50025;
    public const int GroupControlType = 50026;
    public const int DataGridControlType = 50028;
    public const int DataItemControlType = 50029;
    public const int WindowControlType = 50032;
    public const int HeaderControlType = 50034;
    public const int HeaderItemControlType = 50035;

    /// <summary><c>UIA_ScrollPatternNoScroll</c>: the scroll percent of an axis that does not scroll.</summary>
    public const double ScrollPatternNoScroll = -1;

    /// <summary><c>ScrollAmount</c> values.</summary>
    public const int ScrollLargeDecrement = 0;
    public const int ScrollSmallDecrement = 1;
    public const int ScrollNoAmount = 2;
    public const int ScrollLargeIncrement = 3;
    public const int ScrollSmallIncrement = 4;

    public const int NavigateParent = 0;
    public const int NavigateNextSibling = 1;
    public const int NavigatePreviousSibling = 2;
    public const int NavigateFirstChild = 3;
    public const int NavigateLastChild = 4;

    /// <summary>The first element of a fragment's runtime id: UI Automation prefixes the host window's part.</summary>
    public const int AppendRuntimeId = 3;

    public const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);
    public const int UIA_E_INVALIDOPERATION = unchecked((int)0x80131509);

    public const string FrameworkId = "Darkraise";
}

/// <summary>A bounding rectangle in physical screen pixels, as UI Automation's <c>UiaRect</c> lays it out.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct UiaRectangle(double Left, double Top, double Width, double Height);

[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal partial interface IRawElementProviderSimple
{
    int get_ProviderOptions();

    /// <summary>The pattern provider's <c>IUnknown</c> with a reference the caller owns, or 0.</summary>
    nint GetPatternProvider(int patternId);

    [return: MarshalUsing(typeof(ComVariantPassThrough))]
    ComVariant GetPropertyValue(int propertyId);

    /// <summary>The host provider with a reference the caller owns, or 0.</summary>
    nint get_HostRawElementProvider();
}

[GeneratedComInterface]
[Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
internal partial interface IInvokeProvider
{
    void Invoke();
}

[GeneratedComInterface]
[Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892")]
internal partial interface IToggleProvider
{
    void Toggle();

    /// <summary><c>ToggleState</c>: 0 off, 1 on, 2 indeterminate.</summary>
    int get_ToggleState();
}

[GeneratedComInterface]
[Guid("d847d3a5-cab0-4a98-8c32-ecb45c59ad24")]
internal partial interface IExpandCollapseProvider
{
    void Expand();

    void Collapse();

    /// <summary><c>ExpandCollapseState</c>: 0 collapsed, 1 expanded.</summary>
    int get_ExpandCollapseState();
}

[GeneratedComInterface]
[Guid("fb8b03af-3bdf-48d4-bd36-1a65793be168")]
internal partial interface ISelectionProvider
{
    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    nint GetSelection();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_CanSelectMultiple();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_IsSelectionRequired();
}

[GeneratedComInterface]
[Guid("2acad808-b2d4-452d-a407-91ff1ad167b2")]
internal partial interface ISelectionItemProvider
{
    void Select();

    void AddToSelection();

    void RemoveFromSelection();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_IsSelected();

    IRawElementProviderSimple? get_SelectionContainer();
}

[GeneratedComInterface]
[Guid("987df77b-db06-4d77-8f8a-86a9c3bb90b9")]
internal partial interface IWindowProvider
{
    /// <summary><c>WindowVisualState</c>: 0 normal, 1 maximized, 2 minimized.</summary>
    void SetVisualState(int state);

    void Close();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool WaitForInputIdle(int milliseconds);

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_CanMaximize();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_CanMinimize();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_IsModal();

    int get_WindowVisualState();

    int get_WindowInteractionState();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_IsTopmost();
}

[GeneratedComInterface]
[Guid("b17d6187-0907-464b-a168-0ef17a1572b1")]
internal partial interface IGridProvider
{
    IRawElementProviderSimple? GetItem(int row, int column);

    int get_RowCount();

    int get_ColumnCount();
}

[GeneratedComInterface]
[Guid("d02541f1-fb81-4d64-ae32-f520f8a6dbd1")]
internal partial interface IGridItemProvider
{
    int get_Row();

    int get_Column();

    int get_RowSpan();

    int get_ColumnSpan();

    IRawElementProviderSimple? get_ContainingGrid();
}

[GeneratedComInterface]
[Guid("9c860395-97b3-490a-b52a-858cc22af166")]
internal partial interface ITableProvider
{
    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    nint GetRowHeaders();

    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    nint GetColumnHeaders();

    /// <summary><c>RowOrColumnMajor</c>: 0 row major, 1 column major, 2 indeterminate.</summary>
    int get_RowOrColumnMajor();
}

[GeneratedComInterface]
[Guid("b9734fa6-771f-4d78-9c90-2517999349cd")]
internal partial interface ITableItemProvider
{
    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    nint GetRowHeaderItems();

    /// <summary>A <c>SAFEARRAY</c> of <c>IRawElementProviderSimple</c> the caller owns.</summary>
    nint GetColumnHeaderItems();
}

[GeneratedComInterface]
[Guid("2360c714-4bf1-4b26-ba65-9b21316127eb")]
internal partial interface IScrollItemProvider
{
    void ScrollIntoView();
}

[GeneratedComInterface]
[Guid("b38b8077-1fc3-42a5-8cae-d40c2215055a")]
internal partial interface IScrollProvider
{
    /// <summary>Each amount is a <c>ScrollAmount</c>.</summary>
    void Scroll(int horizontalAmount, int verticalAmount);

    void SetScrollPercent(double horizontalPercent, double verticalPercent);

    double get_HorizontalScrollPercent();

    double get_VerticalScrollPercent();

    double get_HorizontalViewSize();

    double get_VerticalViewSize();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_HorizontallyScrollable();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_VerticallyScrollable();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("c7935180-6fb3-4201-b174-7df73adbf64a")]
internal partial interface IValueProvider
{
    void SetValue(string value);

    [return: MarshalUsing(typeof(BStrStringMarshaller))]
    string get_Value();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool get_IsReadOnly();
}

[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
internal partial interface IRawElementProviderFragment
{
    IRawElementProviderFragment? Navigate(int direction);

    /// <summary>A <c>SAFEARRAY</c> of ints the caller owns, or 0 for an element hosted by a window.</summary>
    nint GetRuntimeId();

    UiaRectangle get_BoundingRectangle();

    nint GetEmbeddedFragmentRoots();

    void SetFocus();

    IRawElementProviderFragmentRoot? get_FragmentRoot();
}

[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
internal partial interface IRawElementProviderFragmentRoot
{
    IRawElementProviderFragment? ElementProviderFromPoint(double x, double y);

    IRawElementProviderFragment? GetFocus();
}
