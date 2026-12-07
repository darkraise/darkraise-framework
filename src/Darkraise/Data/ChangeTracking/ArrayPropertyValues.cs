using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>Detached values held in an array, one boxed value per property: a write changes only the array.</summary>
[Experimental("DRDATA001")]
internal sealed class ArrayPropertyValues(RuntimeEntityType type, object?[] values) : PropertyValues(type)
{
    private protected override object? Read(int property) => values[property];

    private protected override void Write(int property, object? value) => values[property] = value;

    private protected override void Validate(int property, object? value) =>
        _ = ScalarBoxing.ToScalar(value, EntityType.Properties[property], EntityType);
}
