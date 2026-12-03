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
    public const int AutomationIdProperty = 30011;
    public const int IsOffscreenProperty = 30022;
    public const int FrameworkIdProperty = 30024;

    public const int InvokePattern = 10000;
    public const int SelectionPattern = 10001;
    public const int ValuePattern = 10002;
    public const int ExpandCollapsePattern = 10005;
    public const int SelectionItemPattern = 10010;
    public const int TogglePattern = 10015;

    public const int ButtonControlType = 50000;
    public const int CheckBoxControlType = 50002;
    public const int ComboBoxControlType = 50003;
    public const int EditControlType = 50004;
    public const int ListItemControlType = 50007;
    public const int ListControlType = 50008;
    public const int MenuControlType = 50009;
    public const int MenuItemControlType = 50011;
    public const int CustomControlType = 50025;
    public const int GroupControlType = 50026;
    public const int WindowControlType = 50032;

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
