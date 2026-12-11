using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Tests.Data.Sql;

// A MySQL context that opens no connection: generation and model tests read its statements and model only.
internal static class MySqlOffline
{
    public static DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(MySqlGuidFormat guidFormat = MySqlGuidFormat.Char36)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseMySql("Server=offline.invalid;Database=offline;User ID=u;Guid Format=" + guidFormat)
            .Options;
}
