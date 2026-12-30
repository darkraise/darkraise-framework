using System.Runtime.CompilerServices;
using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting;

// In production an exception that is no script's stops the scripts and is reported. Here it is a fault of ours to find: it
// reaches the test that met it.
internal static class ScriptFaults
{
    [ModuleInitializer]
    internal static void Surface() => ScriptEngine.ContainsFaultsByDefault = false;
}
