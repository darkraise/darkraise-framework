using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>Console signal settings of the current process.</summary>
[SupportedOSPlatform("windows")]
public static class ConsoleControl
{
    /// <summary>
    /// Makes this process handle Ctrl+C again. A process inherits "ignore Ctrl+C" from a parent that set it, and then
    /// never sees Ctrl+C at all, even with a handler such as <c>Console.CancelKeyPress</c> registered.
    /// </summary>
    /// <returns>Whether Windows accepted the change.</returns>
    public static bool EnableCtrlC() => NativeMethods.SetConsoleCtrlHandler(0, false);
}
