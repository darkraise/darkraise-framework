using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Benchmarks;

// The MySQL orm rows over OrmRows, connecting as the MySQL driver rows do (SslMode=None, AllowPublicKeyRetrieval).
internal static class MySqlOrmRows
{
    public const string ColdStartId = "data.mysql.orm.coldstart";
    public const string ByKeyId = "data.mysql.orm.bykey";
    public const string ListId = "data.mysql.orm.list";
    public const string ListTrackedId = "data.mysql.orm.list-tracked";
    public const string PageId = "data.mysql.orm.page";
    public const string ProjectionId = "data.mysql.orm.projection";
    public const string InsertId = "data.mysql.orm.insert";
    public const string UpdateId = "data.mysql.orm.update";
    public const string ProjectionWideId = "data.mysql.orm.projection-wide";
    public const string BlobId = "data.mysql.orm.blob";

    private static readonly OrmProvider Provider = new(
        "mysql",
        static connectionFile => new MySqlSource(MySqlDriverRows.Options(connectionFile)),
        Options<BenchContext>,
        Options<BenchInsertContext>,
        Options<BenchBlobContext>
    );

    public static Task<RowResult> ColdStartAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ColdStartAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> ByKeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ByKeyAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> ListAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ListAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> ListTrackedAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ListTrackedAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> PageAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.PageAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> ProjectionAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ProjectionAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.InsertAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> UpdateAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.UpdateAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> ProjectionWideAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.ProjectionWideAsync(inputs, options, warmup, passes, stdout, Provider);

    public static Task<RowResult> BlobAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => OrmRows.BlobAsync(inputs, options, warmup, passes, stdout, Provider);

    private static DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DatabaseSource source)
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UseMySql((MySqlSource)source).Options;
}
