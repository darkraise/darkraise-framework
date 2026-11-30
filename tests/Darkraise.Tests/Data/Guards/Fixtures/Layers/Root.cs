namespace Darkraise.Tests.Data.Guards.Fixtures.Layers;

internal static class Marker
{
    internal static void Touch() { }
}

// One call into every other fixture namespace; the layer table decides which of them are violations.
internal static class Calls
{
    internal static void ToDrivers() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Drivers.Marker.Touch();

    internal static void ToDriversPostgres() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Drivers.Postgres.Marker.Touch();

    internal static void ToDriversMySql() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Drivers.MySql.Marker.Touch();

    internal static void ToSql() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Sql.Marker.Touch();

    internal static void ToMetadata() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Metadata.Marker.Touch();

    internal static void ToMetadataBuilders() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Metadata.Builders.Marker.Touch();

    internal static void ToChangeTracking() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.ChangeTracking.Marker.Touch();

    internal static void ToQuery() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Query.Marker.Touch();

    internal static void ToProviders() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Providers.Marker.Touch();

    internal static void ToProvidersPostgres() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Providers.Postgres.Marker.Touch();

    internal static void ToProvidersMySql() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Providers.MySql.Marker.Touch();

    internal static void ToMigrations() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Migrations.Marker.Touch();

    internal static void ToLogging() => global::Darkraise.Tests.Data.Guards.Fixtures.Core.Logging.Marker.Touch();

    internal static void ToDependencyInjection() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Core.DependencyInjection.Marker.Touch();

    internal static void ToEntities() => global::Darkraise.Tests.Data.Guards.Fixtures.Core.Entities.Marker.Touch();
}

// An options extension type may reach its own provider and driver, and no other.
internal static class PostgresDbContextOptionsExtensions
{
    internal static void ToProvidersPostgres() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Providers.Postgres.Marker.Touch();

    internal static void ToDriversPostgres() =>
        global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Drivers.Postgres.Marker.Touch();

    internal static void ToProvidersMySql() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Providers.MySql.Marker.Touch();

    internal static void ToDriversMySql() => global::Darkraise.Tests.Data.Guards.Fixtures.Layers.Drivers.MySql.Marker.Touch();
}
