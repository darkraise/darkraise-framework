using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite;

// What IntegrityCheck found: the problems, at most IntegrityCheck.MaxProblems of them, and the index trees whose order
// it could not verify because it was given no shape for them (D10), which are never reported sound.
[Experimental("DRDATA001")]
internal sealed record IntegrityReport(IReadOnlyList<string> Problems, IReadOnlyList<string> UncheckedIndexes)
{
    public bool IsSound => Problems.Count == 0;
}
