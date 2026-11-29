using System.Diagnostics.CodeAnalysis;

[assembly: UnconditionalSuppressMessage(
    "Trimming",
    "IL2026",
    Scope = "member",
    Target = "M:Darkraise.Tests.Data.Guards.Fixtures.Global.Suppressed.Run",
    Justification = "fixture"
)]

namespace Darkraise.Tests.Data.Guards.Fixtures.Global;

// The member the assembly-level suppression above names: nothing on the member itself shows it.
internal static class Suppressed
{
    internal static void Run() { }
}
