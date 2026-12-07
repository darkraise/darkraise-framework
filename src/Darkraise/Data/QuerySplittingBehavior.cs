using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>
/// How a query loads its collection includes: in the one statement that loads its entities, or in a statement per
/// collection. <c>AsSplitQuery</c> and <c>AsSingleQuery</c> choose for one query; <c>UseQuerySplittingBehavior</c> sets
/// the default.
/// </summary>
[Experimental("DRDATA001")]
public enum QuerySplittingBehavior
{
    /// <summary>One statement joins the collections; its rows repeat each entity once per row of its collections.</summary>
    SingleQuery,

    /// <summary>
    /// A statement for the entities and their references, then one per collection include, each read to the end before
    /// the next is sent; rows may change between the statements outside a transaction.
    /// </summary>
    SplitQuery,
}
