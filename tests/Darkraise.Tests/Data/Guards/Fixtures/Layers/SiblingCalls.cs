namespace Darkraise.Tests.Data.Guards.Fixtures.Layers;

// Calls into namespaces that only share a prefix with the root and with the logging namespace.
internal static class SiblingCalls
{
    internal static void ToLayersOther() => global::Darkraise.Tests.Data.Guards.Fixtures.LayersOther.Marker.Touch();

    internal static void ToLoggingOther() => global::Darkraise.Tests.Data.Guards.Fixtures.Core.LoggingOther.Marker.Touch();
}
