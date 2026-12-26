using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>SQL Server settings of a context's options, given to <c>UseSqlServer</c>.</summary>
[Experimental("DRDATA001")]
public sealed class SqlServerContextOptionsBuilder
{
    internal SqlServerContextOptionsBuilder() { }

    internal bool ManagesDatabase { get; private set; }

    internal QuerySplittingBehavior? QuerySplitting { get; private set; }

    /// <summary>
    /// Lets <c>EnsureCreatedAsync</c> create the connection string's database when it is missing, and
    /// <c>EnsureDeletedAsync</c> drop it, through a connection from the same settings to <c>master</c>.
    /// </summary>
    /// <returns>This builder.</returns>
    public SqlServerContextOptionsBuilder ManageDatabase()
    {
        ManagesDatabase = true;
        return this;
    }

    /// <summary>
    /// Sets how a query that writes neither <c>AsSplitQuery</c> nor <c>AsSingleQuery</c> loads its collection includes.
    /// Once set, a query of several sibling collections logs no Warning of the rows they multiply.
    /// </summary>
    /// <param name="behavior">One statement, or a statement per collection include.</param>
    /// <returns>This builder.</returns>
    public SqlServerContextOptionsBuilder UseQuerySplittingBehavior(QuerySplittingBehavior behavior)
    {
        QuerySplitting = behavior;
        return this;
    }
}
