using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    [DllImport("oleacc.dll")]
    internal static extern int AccessibleObjectFromWindow(
        nint hwnd,
        uint dwId,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppvObject
    );

    [DllImport("oleacc.dll")]
    internal static extern int AccessibleObjectFromPoint(
        POINT pt,
        [MarshalAs(UnmanagedType.Interface)] out object ppacc,
        out object pvarChild
    );

    [DllImport("oleacc.dll")]
    internal static extern int WindowFromAccessibleObject([MarshalAs(UnmanagedType.Interface)] object pacc, out nint phwnd);

    [DllImport("oleacc.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetRoleTextW(uint lRole, char[]? lpszRole, uint cchRoleMax);

    [DllImport("oleacc.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetStateTextW(uint lStateBit, char[]? lpszState, uint cchState);

    internal static readonly Guid IID_IAccessible = new("618736E0-3C3D-11CF-810C-00AA00389B71");
}

[ComImport]
[Guid("618736E0-3C3D-11CF-810C-00AA00389B71")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IAccessible
{
    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? get_accParent();

    int get_accChildCount();

    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? get_accChild([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accName([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accValue([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accDescription([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.Struct)]
    object? get_accRole([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.Struct)]
    object? get_accState([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accHelp([MarshalAs(UnmanagedType.Struct)] object varChild);

    int get_accHelpTopic(
        [MarshalAs(UnmanagedType.BStr)] out string pszHelpFile,
        [MarshalAs(UnmanagedType.Struct)] object varChild
    );

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accKeyboardShortcut([MarshalAs(UnmanagedType.Struct)] object varChild);

    [return: MarshalAs(UnmanagedType.Struct)]
    object? get_accFocus();

    [return: MarshalAs(UnmanagedType.Struct)]
    object? get_accSelection();

    [return: MarshalAs(UnmanagedType.BStr)]
    string? get_accDefaultAction([MarshalAs(UnmanagedType.Struct)] object varChild);

    void accSelect(int flagsSelect, [MarshalAs(UnmanagedType.Struct)] object varChild);

    void accLocation(
        out int pxLeft,
        out int pyTop,
        out int pcxWidth,
        out int pcyHeight,
        [MarshalAs(UnmanagedType.Struct)] object varChild
    );

    [return: MarshalAs(UnmanagedType.Struct)]
    object? accNavigate(int navDir, [MarshalAs(UnmanagedType.Struct)] object varStart);

    [return: MarshalAs(UnmanagedType.Struct)]
    object? accHitTest(int xLeft, int yTop);

    void accDoDefaultAction([MarshalAs(UnmanagedType.Struct)] object varChild);

    void set_accName([MarshalAs(UnmanagedType.Struct)] object varChild, [MarshalAs(UnmanagedType.BStr)] string szName);

    void set_accValue([MarshalAs(UnmanagedType.Struct)] object varChild, [MarshalAs(UnmanagedType.BStr)] string szValue);
}
