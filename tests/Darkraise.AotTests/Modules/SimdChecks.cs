namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    internal static void Register(List<Check> checks)
    {
        RegisterPrimitives(checks);
        RegisterColorRows(checks);
        RegisterCompositing(checks);
        RegisterDevelopRows(checks);
        RegisterSpatial(checks);
        RegisterDetail(checks);
        RegisterCoarse(checks);
    }
}
