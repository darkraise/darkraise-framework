using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Benchmarks;

// The PostgreSQL orm rows over OrmRows, connecting as the PostgreSQL driver rows do.
internal static class PostgresOrmRows
{
    public const string ColdStartId = "data.postgres.orm.coldstart";
    public const string ByKeyId = "data.postgres.orm.bykey";
    public const string ListId = "data.postgres.orm.list";
    public const string ListTrackedId = "data.postgres.orm.list-tracked";
    public const string PageId = "data.postgres.orm.page";
    public const string ProjectionId = "data.postgres.orm.projection";
    public const string InsertId = "data.postgres.orm.insert";
    public const string UpdateId = "data.postgres.orm.update";
    public const string ProjectionWideId = "data.postgres.orm.projection-wide";
    public const string BlobId = "data.postgres.orm.blob";

    private static readonly OrmProvider Provider = new(
        "postgres",
        static connectionFile => new PostgresSource(PostgresDriverRows.Options(connectionFile)),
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
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres((PostgresSource)source).Options;
}
