using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>
/// An in-memory MSAA node served through a real COM callable wrapper, so an element over it takes the same paths as
/// an element over another application's object.
/// </summary>
[GeneratedComClass]
internal partial class FakeAccessible(string name, ElementRole role = ElementRole.PushButton) : IAccessible
{
    public const int S_OK = 0;
    public const int S_FALSE = 1;
    public const int E_FAIL = unchecked((int)0x80004005);
    public const int DISP_E_MEMBERNOTFOUND = unchecked((int)0x80020003);
    public const int E_NOTIMPL = unchecked((int)0x80004001);
    const int E_INVALIDARG = unchecked((int)0x80070057);

    static readonly StrategyBasedComWrappers s_wrappers = new();

    readonly List<FakeAccessible> _children = [];
    FakeAccessible? _parent;

    public ElementState State { get; set; }

    public int StateResult { get; set; } = S_OK;

    public int RoleResult { get; set; } = S_OK;

    /// <summary>
    /// When set, a failing <c>get_accRole</c> or <c>get_accState</c> still hands back this node as a
    /// <c>VT_DISPATCH</c> variant, as a server may that fills its out parameter before failing.
    /// </summary>
    public FakeAccessible? FilledOnFailure { get; set; }

    public int NameResult { get; set; } = S_OK;

    public string? Value { get; set; }

    public int SetValueResult { get; set; } = S_OK;

    public int DefaultActionResult { get; set; } = S_OK;

    public int SelectResult { get; set; } = S_OK;

    public int SimpleChildren { get; set; }

    /// <summary>What <c>accLocation</c> answers: left, top, width and height in screen pixels.</summary>
    public (int Left, int Top, int Width, int Height) Location { get; set; } = (10, 20, 30, 40);

    public List<string>? Visits { get; init; }

    public Action? OnNameRead { get; init; }

    public Action? OnStateRead { get; init; }

    public Action? OnRoleRead { get; init; }

    public Action<int>? OnChildRead { get; init; }

    public int ChildReads { get; private set; }

    public string NodeName => name;

    public IEnumerable<FakeAccessible> SelfAndDescendants =>
        _children.SelectMany(child => child.SelfAndDescendants).Prepend(this);

    // The references other code holds on this node's COM callable wrapper: getting the wrapper adds one, and the
    // release reports the count left.
    public int ReferenceCount => Marshal.Release(s_wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None));

    public static void AssertReleased(IEnumerable<FakeAccessible> nodes)
    {
        foreach (var node in nodes)
        {
            var references = node.ReferenceCount;
            Assert.True(references == 0, $"{node.NodeName} still has {references} COM references");
        }
    }

    public int Invocations { get; private set; }

    public List<int> SelectFlags { get; } = [];

    public FakeAccessible Add(params FakeAccessible[] children)
    {
        foreach (var child in children)
        {
            child._parent = this;
            _children.Add(child);
        }
        return this;
    }

    public UIElement ToElement()
    {
        var unknown = s_wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        try
        {
            return UIElement.FromComInstance(unknown)
                ?? throw new InvalidOperationException("The fake did not answer IAccessible.");
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public int GetTypeInfoCount(out uint pctinfo)
    {
        pctinfo = 0;
        return E_NOTIMPL;
    }

    public int GetTypeInfo(uint iTInfo, uint lcid, out nint ppTInfo)
    {
        ppTInfo = 0;
        return E_NOTIMPL;
    }

    public int GetIDsOfNames(in Guid riid, nint rgszNames, uint cNames, uint lcid, nint rgDispId) => E_NOTIMPL;

    public int Invoke(
        int dispIdMember,
        in Guid riid,
        uint lcid,
        ushort wFlags,
        nint pDispParams,
        nint pVarResult,
        nint pExcepInfo,
        nint puArgErr
    ) => E_NOTIMPL;

    public int get_accParent(out nint ppdispParent)
    {
        ppdispParent = _parent is null ? 0 : Dispatch(_parent);
        return _parent is null ? S_FALSE : S_OK;
    }

    public int get_accChildCount(out int pcountChildren)
    {
        pcountChildren = _children.Count + SimpleChildren;
        return S_OK;
    }

    public int get_accChild(ComVariant varChild, out nint ppdispChild)
    {
        ppdispChild = 0;
        var index = Id(varChild);
        ChildReads++;
        OnChildRead?.Invoke(index);
        if (index < 1 || index > _children.Count + SimpleChildren)
            return E_INVALIDARG;
        if (index > _children.Count)
            return S_FALSE;
        ppdispChild = Dispatch(_children[index - 1]);
        return S_OK;
    }

    public int get_accName(ComVariant varChild, out string? pszName)
    {
        var id = Id(varChild);
        var text = id == 0 ? name : $"{name}.{id}";
        Visits?.Add(text);
        OnNameRead?.Invoke();
        pszName = NameResult == S_OK ? text : null;
        return NameResult;
    }

    public int get_accValue(ComVariant varChild, out string? pszValue)
    {
        pszValue = Value;
        return Value is null ? S_FALSE : S_OK;
    }

    public int get_accDescription(ComVariant varChild, out string? pszDescription)
    {
        pszDescription = null;
        return S_FALSE;
    }

    public int get_accRole(ComVariant varChild, ref ComVariant pvarRole)
    {
        OnRoleRead?.Invoke();
        pvarRole = default;
        if (RoleResult < 0)
        {
            pvarRole = FailureFill();
            return RoleResult;
        }
        pvarRole = ComVariant.Create((int)(Id(varChild) == 0 ? role : ElementRole.ListItem));
        return S_OK;
    }

    public int get_accState(ComVariant varChild, ref ComVariant pvarState)
    {
        OnStateRead?.Invoke();
        pvarState = default;
        if (StateResult < 0)
        {
            pvarState = FailureFill();
            return StateResult;
        }
        pvarState = ComVariant.Create(unchecked((int)State));
        return S_OK;
    }

    ComVariant FailureFill() =>
        FilledOnFailure is null ? default : ComVariant.CreateRaw(VarEnum.VT_DISPATCH, Dispatch(FilledOnFailure));

    public int get_accHelp(ComVariant varChild, out string? pszHelp)
    {
        pszHelp = null;
        return S_FALSE;
    }

    public int get_accHelpTopic(out string? pszHelpFile, ComVariant varChild, out int pidTopic)
    {
        pszHelpFile = null;
        pidTopic = 0;
        return S_FALSE;
    }

    public int get_accKeyboardShortcut(ComVariant varChild, out string? pszKeyboardShortcut)
    {
        pszKeyboardShortcut = null;
        return S_FALSE;
    }

    public int get_accFocus(out ComVariant pvarChild)
    {
        pvarChild = default;
        return S_FALSE;
    }

    public int get_accSelection(out ComVariant pvarChildren)
    {
        pvarChildren = default;
        return S_FALSE;
    }

    public int get_accDefaultAction(ComVariant varChild, out string? pszDefaultAction)
    {
        pszDefaultAction = "Press";
        return S_OK;
    }

    public int accSelect(int flagsSelect, ComVariant varChild)
    {
        SelectFlags.Add(flagsSelect);
        return SelectResult;
    }

    public int accLocation(out int pxLeft, out int pyTop, out int pcxWidth, out int pcyHeight, ComVariant varChild)
    {
        (pxLeft, pyTop, pcxWidth, pcyHeight) = Location;
        return S_OK;
    }

    public int accNavigate(int navDir, ComVariant varStart, out ComVariant pvarEndUpAt)
    {
        pvarEndUpAt = default;
        return S_FALSE;
    }

    public int accHitTest(int xLeft, int yTop, out ComVariant pvarChild)
    {
        pvarChild = default;
        return S_FALSE;
    }

    public int accDoDefaultAction(ComVariant varChild)
    {
        Invocations++;
        return DefaultActionResult;
    }

    public int put_accName(ComVariant varChild, string? szName) => E_NOTIMPL;

    public int put_accValue(ComVariant varChild, string? szValue)
    {
        if (SetValueResult == S_OK)
            Value = szValue;
        return SetValueResult;
    }

    static int Id(ComVariant child) => child.VarType == VarEnum.VT_I4 ? child.As<int>() : 0;

    static nint Dispatch(FakeAccessible node)
    {
        var unknown = s_wrappers.GetOrCreateComInterfaceForObject(node, CreateComInterfaceFlags.None);
        try
        {
            var iid = NativeMethods.IID_IAccessible;
            return Marshal.QueryInterface(unknown, in iid, out var accessible) >= 0 ? accessible : 0;
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }
}
