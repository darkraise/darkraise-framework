namespace Darkraise.Tests.Data.Guards.Acceptance.ExtBad;

// The first two reach the wrong provider and the wrong driver, the third is no extension type, the fourth is the control.
internal static class PostgresDbContextOptionsExtensions
{
    internal static void UsePostgres() => global::Darkraise.Tests.Data.Guards.Acceptance.ExtBad.Providers.MySql.Marker.Touch();
}

internal static class SqlServerDbContextOptionsExtensions
{
    internal static void UseSqlServer() => global::Darkraise.Tests.Data.Guards.Acceptance.ExtBad.Drivers.Sqlite.Marker.Touch();
}

internal static class OtherRootType
{
    internal static void Use() => global::Darkraise.Tests.Data.Guards.Acceptance.ExtBad.Providers.MySql.Marker.Touch();
}

internal static class SqliteDbContextOptionsExtensions
{
    internal static void UseSqlite() => global::Darkraise.Tests.Data.Guards.Acceptance.ExtBad.Drivers.Sqlite.Marker.Touch();
}
