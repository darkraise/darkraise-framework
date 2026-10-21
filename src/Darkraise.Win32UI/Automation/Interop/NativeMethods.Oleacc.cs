using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Automation.Interop;

internal static partial class NativeMethods
{
    [LibraryImport("oleacc.dll")]
    internal static partial int AccessibleObjectFromWindow(nint hwnd, uint dwId, in Guid riid, out nint ppvObject);

    [LibraryImport("oleacc.dll")]
    internal static partial int AccessibleObjectFromPoint(
        POINT pt,
        out nint ppacc,
        [MarshalUsing(typeof(ComVariantPassThrough))] out ComVariant pvarChild
    );

    [LibraryImport("oleacc.dll")]
    internal static partial int WindowFromAccessibleObject(nint pacc, out nint phwnd);

    [LibraryImport("oleacc.dll")]
    internal static unsafe partial int AccessibleChildren(
        nint paccContainer,
        int iChildStart,
        int cChildren,
        ComVariant* rgvarChildren,
        out int pcObtained
    );

    [DllImport("oleacc.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetRoleTextW(uint lRole, char[]? lpszRole, uint cchRoleMax);

    [DllImport("oleacc.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetStateTextW(uint lStateBit, char[]? lpszState, uint cchState);

    internal static readonly Guid IID_IAccessible = new("618736E0-3C3D-11CF-810C-00AA00389B71");
    internal static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    internal static readonly Guid IID_IEnumVARIANT = new("00020404-0000-0000-C000-000000000046");
}

[StructLayout(LayoutKind.Sequential)]
internal struct VARIANT
{
    public ushort Vt;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public nint Data1;
    public nint Data2;
}

// A ComVariant crosses a generated stub on its own only when runtime marshalling is disabled for the whole assembly,
// which this one cannot do (its DllImports rely on it); copying its bits to the identical VARIANT layout is the same
// call.
[CustomMarshaller(typeof(ComVariant), MarshalMode.Default, typeof(ComVariantPassThrough))]
internal static class ComVariantPassThrough
{
    public static VARIANT ConvertToUnmanaged(ComVariant managed) => Unsafe.BitCast<ComVariant, VARIANT>(managed);

    public static ComVariant ConvertToManaged(VARIANT unmanaged) => Unsafe.BitCast<VARIANT, ComVariant>(unmanaged);
}

[GeneratedComInterface]
[Guid("618736E0-3C3D-11CF-810C-00AA00389B71")]
internal partial interface IAccessible
{
    // IDispatch's slots, declared so the IAccessible methods land at their vtable positions; never called.
    [PreserveSig]
    int GetTypeInfoCount(out uint pctinfo);

    [PreserveSig]
    int GetTypeInfo(uint iTInfo, uint lcid, out nint ppTInfo);

    [PreserveSig]
    int GetIDsOfNames(in Guid riid, nint rgszNames, uint cNames, uint lcid, nint rgDispId);

    [PreserveSig]
    int Invoke(
        int dispIdMember,
        in Guid riid,
        uint lcid,
        ushort wFlags,
        nint pDispParams,
        nint pVarResult,
        nint pExcepInfo,
        nint puArgErr
    );

    [PreserveSig]
    int get_accParent(out nint ppdispParent);

    [PreserveSig]
    int get_accChildCount(out int pcountChildren);

    [PreserveSig]
    int get_accChild([MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild, out nint ppdispChild);

    [PreserveSig]
    int get_accName(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszName
    );

    [PreserveSig]
    int get_accValue(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszValue
    );

    [PreserveSig]
    int get_accDescription(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszDescription
    );

    // ref, not out: the generated stub skips locals init, so the native variant behind an out parameter starts as
    // stack garbage and a server that fails without writing it hands that back; ref copies the caller's empty one in.
    [PreserveSig]
    int get_accRole(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(ComVariantPassThrough))] ref ComVariant pvarRole
    );

    [PreserveSig]
    int get_accState(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(ComVariantPassThrough))] ref ComVariant pvarState
    );

    [PreserveSig]
    int get_accHelp(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszHelp
    );

    [PreserveSig]
    int get_accHelpTopic(
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszHelpFile,
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        out int pidTopic
    );

    [PreserveSig]
    int get_accKeyboardShortcut(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszKeyboardShortcut
    );

    [PreserveSig]
    int get_accFocus([MarshalUsing(typeof(ComVariantPassThrough))] out ComVariant pvarChild);

    [PreserveSig]
    int get_accSelection([MarshalUsing(typeof(ComVariantPassThrough))] out ComVariant pvarChildren);

    [PreserveSig]
    int get_accDefaultAction(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] out string? pszDefaultAction
    );

    [PreserveSig]
    int accSelect(int flagsSelect, [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild);

    [PreserveSig]
    int accLocation(
        out int pxLeft,
        out int pyTop,
        out int pcxWidth,
        out int pcyHeight,
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild
    );

    [PreserveSig]
    int accNavigate(
        int navDir,
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varStart,
        [MarshalUsing(typeof(ComVariantPassThrough))] out ComVariant pvarEndUpAt
    );

    [PreserveSig]
    int accHitTest(int xLeft, int yTop, [MarshalUsing(typeof(ComVariantPassThrough))] out ComVariant pvarChild);

    [PreserveSig]
    int accDoDefaultAction([MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild);

    [PreserveSig]
    int put_accName(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] string? szName
    );

    [PreserveSig]
    int put_accValue(
        [MarshalUsing(typeof(ComVariantPassThrough))] ComVariant varChild,
        [MarshalUsing(typeof(BStrStringMarshaller))] string? szValue
    );
}
