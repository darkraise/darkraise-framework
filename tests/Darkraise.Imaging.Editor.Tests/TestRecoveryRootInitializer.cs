using System.Runtime.CompilerServices;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Editor.Tests;

// Runs once at assembly load, before any test builds an engine. Every engine locks a session directory under
// its recovery root, and this suite configures no application name, so without the redirect each test engine
// would leave one under %LOCALAPPDATA%\darkraise-imaging\recovery. The engine test hosts install the same
// redirect.
internal static class TestRecoveryRootInitializer
{
    internal static string RecoveryRootVariable => TestRecoveryRoot.Variable;

    [ModuleInitializer]
    internal static void RedirectRecoveryRoot() => TestRecoveryRoot.Redirect();
}
