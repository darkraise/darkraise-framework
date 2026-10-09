using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Windows;

/// <summary>
/// Lightweight struct wrapping a Win32 window handle (HWND).
/// Inspired by LibreAutomate's wnd type.
/// </summary>
public readonly partial struct WindowHandle : IEquatable<WindowHandle>
{
    readonly nint _handle;

    public WindowHandle(nint handle) => _handle = handle;

    /// <summary>The raw HWND value.</summary>
    public nint Handle => _handle;

    /// <summary>True if the handle is zero (null window).</summary>
    public bool IsNull => _handle == 0;

    /// <summary>True if this is a valid existing window.</summary>
    public bool IsAlive => _handle != 0 && NativeMethods.IsWindow(_handle);

    public static WindowHandle Null => default;

    public static implicit operator nint(WindowHandle w) => w._handle;

    public static implicit operator WindowHandle(nint h) => new(h);

    public static bool operator ==(WindowHandle a, WindowHandle b) => a._handle == b._handle;

    public static bool operator !=(WindowHandle a, WindowHandle b) => a._handle != b._handle;

    public bool Equals(WindowHandle other) => _handle == other._handle;

    public override bool Equals(object? obj) => obj is WindowHandle other && Equals(other);

    public override int GetHashCode() => _handle.GetHashCode();

    public override string ToString()
    {
        if (IsNull)
            return "0x0 (null)";
        var name = Name;
        var cls = ClassName;
        var prog = ProgramName;
        return $"0x{_handle:X} {cls} \"{name}\" {prog}";
    }
}
