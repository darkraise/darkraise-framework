using System.Runtime.CompilerServices;
using Darkraise.Scripting;

namespace Darkraise.Win32UI.Tests;

// As in the core suite: an exception that is no script's reaches the test that met it, instead of stopping the scripts.
internal static class WebViewScriptFaults
{
    [ModuleInitializer]
    internal static void Surface() => ScriptEngine.ContainsFaultsByDefault = false;
}
