using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Testing;

/// <summary>One row of a theory's arguments.</summary>
/// <param name="data">The arguments; a lone null is one null argument.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class InlineDataAttribute(params object?[]? data) : Attribute
{
    /// <summary>The row's arguments.</summary>
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "xUnit's shape.")]
    public object?[] Data { get; } = data ?? [null];
}
