using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Tests.Automation.Support;

[GeneratedComInterface]
[Guid("00020404-0000-0000-C000-000000000046")]
internal unsafe partial interface IEnumVARIANT
{
    [PreserveSig]
    int Next(uint celt, VARIANT* rgVar, uint* pCeltFetched);

    [PreserveSig]
    int Skip(uint celt);

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int Clone(out nint ppEnum);
}

/// <summary>
/// A node that also answers <c>IEnumVARIANT</c>, so <c>AccessibleChildren</c> takes the batched path, and enumerates its
/// children as numbers the way a server does that hands out child objects through <c>get_accChild</c>.
/// </summary>
[GeneratedComClass]
internal sealed partial class EnumeratingAccessible(string name, ElementRole role = ElementRole.PushButton)
    : FakeAccessible(name, role),
        IEnumVARIANT
{
    int _position;

    /// <summary>How many times <c>Next</c> was called, so a test can tell the batched path from the one-by-one one.</summary>
    public int NextCalls { get; private set; }

    public unsafe int Next(uint celt, VARIANT* rgVar, uint* pCeltFetched)
    {
        NextCalls++;
        _ = get_accChildCount(out var count);
        uint fetched = 0;
        while (fetched < celt && _position < count)
        {
            _position++;
            rgVar[fetched] = new VARIANT { Vt = (ushort)VarEnum.VT_I4, Data1 = _position };
            fetched++;
        }
        if (pCeltFetched != null)
            *pCeltFetched = fetched;
        return fetched == celt ? S_OK : S_FALSE;
    }

    public int Skip(uint celt)
    {
        _position += (int)celt;
        return S_OK;
    }

    public int Reset()
    {
        _position = 0;
        return S_OK;
    }

    public int Clone(out nint ppEnum)
    {
        ppEnum = 0;
        return E_NOTIMPL;
    }
}
