using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Providers;

/// <summary>
/// The UI Automation fragment root of one <see cref="Window"/>. Its window answers <c>WM_GETOBJECT</c> with it; the
/// window's HWND host provider supplies the position, the parent and the siblings, so this root reports only its
/// children, which <see cref="AutomationTree"/> lists.
/// </summary>
[GeneratedComClass]
internal sealed partial class WindowElementProvider
    : IRawElementProviderSimple,
        IRawElementProviderFragment,
        IRawElementProviderFragmentRoot
{
    readonly Window _window;
    readonly nint _hwnd;
    volatile bool _disconnected;

    internal WindowElementProvider(Window window)
    {
        _window = window;
        _hwnd = window.Handle;
    }

    public int get_ProviderOptions() =>
        OnUiThread(() => UiaProviderIds.ProviderOptionsServerSideProvider | UiaProviderIds.ProviderOptionsUseComThreading);

    public nint GetPatternProvider(int patternId) => OnUiThread(() => (nint)0);

    public ComVariant GetPropertyValue(int propertyId) =>
        OnUiThread(() =>
            propertyId switch
            {
                UiaProviderIds.FrameworkIdProperty => ComVariant.Create(UiaProviderIds.FrameworkId),
                UiaProviderIds.NameProperty => ComVariant.Create(_window.Title),
                UiaProviderIds.ControlTypeProperty => ComVariant.Create(UiaProviderIds.WindowControlType),
                _ => default,
            }
        );

    public nint get_HostRawElementProvider() =>
        OnUiThread(() =>
        {
            Marshal.ThrowExceptionForHR(NativeMethods.UiaHostProviderFromHwnd(_hwnd, out var host));
            return host;
        });

    public IRawElementProviderFragment? Navigate(int direction) =>
        OnUiThread(() =>
            direction is UiaProviderIds.NavigateFirstChild or UiaProviderIds.NavigateLastChild
                ? AutomationTree.Navigate(_window, _window, direction)
                : null
        );

    public nint GetRuntimeId() => OnUiThread(() => (nint)0);

    public UiaRectangle get_BoundingRectangle() => OnUiThread(() => default(UiaRectangle));

    public nint GetEmbeddedFragmentRoots() => OnUiThread(() => (nint)0);

    public void SetFocus() => OnUiThread(() => 0);

    public IRawElementProviderFragmentRoot? get_FragmentRoot() => OnUiThread(() => (IRawElementProviderFragmentRoot?)this);

    public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y) =>
        OnUiThread(() => AutomationTree.ProviderOf(AutomationTree.ControlAt(_window, x, y), _window) ?? this);

    public IRawElementProviderFragment? GetFocus() =>
        OnUiThread(() =>
            _window.FocusedControl is { } focused
            && focused is not Window
            && AutomationTree.IsAttached(focused, _window)
            && AutomationTree.IsShown(focused)
                ? focused.AutomationProvider
                : null
        );

    /// <summary>Answers a <c>WM_GETOBJECT</c> that asked for the UI Automation root; called on the window's thread.</summary>
    internal unsafe nint Answer(nint wParam, nint lParam)
    {
        var provider = ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(this);
        try
        {
            return NativeMethods.UiaReturnRawElementProvider(_hwnd, wParam, lParam, (nint)provider);
        }
        finally
        {
            ComInterfaceMarshaller<IRawElementProviderSimple>.Free(provider);
        }
    }

    /// <summary>
    /// Tells UI Automation the window is going: every later call on this provider reports
    /// <see cref="UiThreadInvoker.UIA_E_ELEMENTNOTAVAILABLE"/>. Called on the window's thread from <c>WM_DESTROY</c>.
    /// </summary>
    internal unsafe void Disconnect()
    {
        _disconnected = true;
        NativeMethods.UiaReturnRawElementProvider(_hwnd, 0, 0, 0);
        var provider = ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(this);
        try
        {
            // A failure leaves nothing to do: the window is going either way.
            _ = NativeMethods.UiaDisconnectProvider((nint)provider);
        }
        finally
        {
            ComInterfaceMarshaller<IRawElementProviderSimple>.Free(provider);
        }
    }

    T OnUiThread<T>(Func<T> call)
    {
        if (_disconnected)
            throw UiThreadInvoker.ElementNotAvailable();
        return UiThreadInvoker.Invoke(
            _hwnd,
            () =>
            {
                if (_disconnected || _window.Handle != _hwnd)
                    throw UiThreadInvoker.ElementNotAvailable();
                return call();
            }
        );
    }
}
