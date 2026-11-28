namespace Darkraise.Tests.Data.Guards.Fixtures.LayersOther;

// A namespace beside the Layers root whose name starts with the root's: it is not part of the module.
internal static class Marker
{
    internal static void Touch() { }
}

// Were this namespace scanned as part of the root, this call would be reported.
internal static class Calls
{
    internal static void ToEntities() => global::Darkraise.Tests.Data.Guards.Fixtures.Core.Entities.Marker.Touch();
}
