using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Query;

/// <summary>
/// The plan of a bulk statement, which returns no row: its result is the number of rows the server reports, so nothing
/// is shaped.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record BulkResult : ProjectionPlan
{
    private BulkResult()
        : base("a bulk statement") { }

    /// <summary>The one instance.</summary>
    public static BulkResult Instance { get; } = new();
}
