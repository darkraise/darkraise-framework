namespace Darkraise.Win32UI.Core;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

// ────────────────────────────────────────────────────────────────
// IDropTarget — oleidl.h. Vtable after IUnknown(3): DragEnter, DragOver, DragLeave, Drop.
// pdwEffect is [in, out] on all three that take it: the source proposes, the target narrows.
// POINTL is byte-identical to POINT (two LONGs), so the existing struct stands in for it.
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("00000122-0000-0000-C000-000000000046")]
internal partial interface IDropTarget
{
    [PreserveSig]
    int DragEnter(IDataObject? pDataObj, uint grfKeyState, POINT pt, ref uint pdwEffect);

    [PreserveSig]
    int DragOver(uint grfKeyState, POINT pt, ref uint pdwEffect);

    [PreserveSig]
    int DragLeave();

    [PreserveSig]
    int Drop(IDataObject? pDataObj, uint grfKeyState, POINT pt, ref uint pdwEffect);
}

// ────────────────────────────────────────────────────────────────
// IDataObject — objidl.h. Only GetData is called here, but every slot is declared so the vtable
// this interface projects onto a real data object has the right shape.
// ────────────────────────────────────────────────────────────────

[GeneratedComInterface]
[Guid("0000010e-0000-0000-C000-000000000046")]
internal partial interface IDataObject
{
    [PreserveSig]
    int GetData(in FORMATETC pformatetcIn, out STGMEDIUM pmedium);

    [PreserveSig]
    int GetDataHere(in FORMATETC pformatetc, ref STGMEDIUM pmedium);

    [PreserveSig]
    int QueryGetData(in FORMATETC pformatetc);

    [PreserveSig]
    int GetCanonicalFormatEtc(in FORMATETC pformatetcIn, out FORMATETC pformatetcOut);

    [PreserveSig]
    int SetData(in FORMATETC pformatetc, in STGMEDIUM pmedium, int fRelease);

    [PreserveSig]
    int EnumFormatEtc(uint dwDirection, out IntPtr ppenumFormatEtc);

    [PreserveSig]
    int DAdvise(in FORMATETC pformatetc, uint advf, IntPtr pAdvSink, out uint pdwConnection);

    [PreserveSig]
    int DUnadvise(uint dwConnection);

    [PreserveSig]
    int EnumDAdvise(out IntPtr ppenumAdvise);
}

[StructLayout(LayoutKind.Sequential)]
internal struct FORMATETC
{
    public ushort cfFormat;
    public IntPtr ptd;
    public uint dwAspect;
    public int lindex;
    public uint tymed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct STGMEDIUM
{
    public uint tymed;

    /// <summary>The <c>hGlobal</c> arm of the union; for TYMED_HGLOBAL this is the HDROP.</summary>
    public IntPtr unionMember;

    public IntPtr pUnkForRelease;
}
