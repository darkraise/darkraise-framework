namespace Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.SqlServer;

// A stand-in namespace of the layer table: Layers.Providers.SqlServer.
internal static class Marker
{
    internal static void Touch() { }
}

// One method per namespace of the table, each making one reference by a call.
internal static class Caller
{
    internal static void To_Drivers() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.Marker.Touch();

    internal static void To_DriversPostgres() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.Postgres.Marker.Touch();

    internal static void To_DriversMySql() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.MySql.Marker.Touch();

    internal static void To_DriversSqlServer() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.SqlServer.Marker.Touch();

    internal static void To_DriversSqlite() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.Sqlite.Marker.Touch();

    internal static void To_Sql() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Sql.Marker.Touch();

    internal static void To_Metadata() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Metadata.Marker.Touch();

    internal static void To_MetadataBuilders() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Metadata.Builders.Marker.Touch();

    internal static void To_ChangeTracking() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.ChangeTracking.Marker.Touch();

    internal static void To_Query() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Query.Marker.Touch();

    internal static void To_Providers() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.Marker.Touch();

    internal static void To_ProvidersPostgres() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.Postgres.Marker.Touch();

    internal static void To_ProvidersMySql() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.MySql.Marker.Touch();

    internal static void To_ProvidersSqlServer() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.SqlServer.Marker.Touch();

    internal static void To_ProvidersSqlite() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.Sqlite.Marker.Touch();

    internal static void To_Root() => global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Marker.Touch();

    internal static void To_Logging() => global::Darkraise.Tests.Data.Guards.Acceptance.Core.Logging.Marker.Touch();

    internal static void To_DependencyInjection() =>
        global::Darkraise.Tests.Data.Guards.Acceptance.Core.DependencyInjection.Marker.Touch();

    internal static void To_Entities() => global::Darkraise.Tests.Data.Guards.Acceptance.Core.Entities.Marker.Touch();
}
