namespace Darkraise.Win32UIGuiVerify;

/// <summary>
/// One on-screen verification. Throw (see <see cref="Verify"/>) to fail; return to pass.
/// Deliberately not an xUnit test: these need a real HWND, a real DWM frame and a real message
/// pump, which the xUnit suite forbids (<c>NativeWindow.DisallowHandleCreation</c>).
/// </summary>
internal interface IGuiCheck
{
    string Name { get; }

    void Run(GuiCheckContext ctx);
}
