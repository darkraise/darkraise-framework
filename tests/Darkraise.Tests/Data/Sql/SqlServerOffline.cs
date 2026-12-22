using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;

namespace Darkraise.Tests.Data.Sql;

// A SQL Server context that opens no connection: generation and model tests read its statements and model only.
internal static class SqlServerOffline
{
    public static DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >()
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseSqlServer("Server=offline.invalid;Database=offline;User ID=u;Password=p")
            .Options;
}
