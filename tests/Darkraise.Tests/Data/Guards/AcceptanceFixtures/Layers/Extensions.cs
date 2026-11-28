namespace Darkraise.Tests.Data.Guards.Acceptance.Layers;

// The one exception of the layer table: each type wires its own provider and driver in, and nothing else.

internal static class PostgresDbContextOptionsExtensions
{
    internal static void UsePostgres()
    {
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.Postgres.Marker.Touch();
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.Postgres.Marker.Touch();
    }
}

internal static class MySqlDbContextOptionsExtensions
{
    internal static void UseMySql()
    {
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.MySql.Marker.Touch();
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.MySql.Marker.Touch();
    }
}

internal static class SqlServerDbContextOptionsExtensions
{
    internal static void UseSqlServer()
    {
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.SqlServer.Marker.Touch();
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.SqlServer.Marker.Touch();
    }
}

internal static class SqliteDbContextOptionsExtensions
{
    internal static void UseSqlite()
    {
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Providers.Sqlite.Marker.Touch();
        global::Darkraise.Tests.Data.Guards.Acceptance.Layers.Drivers.Sqlite.Marker.Touch();
    }
}
