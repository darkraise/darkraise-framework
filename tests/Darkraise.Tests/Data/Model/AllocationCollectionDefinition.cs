using Xunit;

namespace Darkraise.Tests.Data.Model;

// Allocation counts run with nothing beside them: inside the parallel suite the measuring thread's count drifted from its
// by-hand budget (224 to 8072 bytes, in one pass or in every pass) from a cause not found, while alone it counts exactly.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AllocationCollectionDefinition
{
    public const string Name = "DataAllocation";
}
