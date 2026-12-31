using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Automation.Providers;

namespace Darkraise.Win32UI.Tests;

// A system without UI Automation has no client of it. Every container asks for one when a child comes or goes, so that no test of
// a view would run on the Linux dev host otherwise. On Windows the system is asked.
internal static class NoAutomationClients
{
    [ModuleInitializer]
    internal static void Answer()
    {
        if (!OperatingSystem.IsWindows())
            AutomationEvents.ClientsAreListening = () => false;
    }
}
