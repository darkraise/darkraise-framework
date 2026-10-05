using System.Collections.Immutable;

namespace Darkraise.Imaging.Documents;

public readonly record struct LayerPath(ImmutableArray<int> Indices);
