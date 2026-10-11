using System.Runtime.CompilerServices;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests;

// Runs once at assembly load, before any test creates an engine: every engine built without an explicit
// RecoveryDirectory lands in a per-process temp directory instead of the real recovery root.
internal static class TestRecoveryRootInitializer
{
    [ModuleInitializer]
    internal static void RedirectRecoveryRoot() => TestRecoveryRoot.Redirect();
}
