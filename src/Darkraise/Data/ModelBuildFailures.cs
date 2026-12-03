using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Data;

/// <summary>Collects every failure of one model build and throws them as one exception.</summary>
[Experimental("DRDATA001")]
internal sealed class ModelBuildFailures
{
    private readonly List<(Type EntityType, string? PropertyName, string Problem, string Fix)> failures = [];

    public int Count => failures.Count;

    /// <param name="entityType">The entity type at fault.</param>
    /// <param name="propertyName">The property at fault; null when the entity type is.</param>
    /// <param name="problem">What is wrong, a sentence naming no row or parameter value.</param>
    /// <param name="fix">How to fix it, a sentence.</param>
    public void Add(Type entityType, string? propertyName, string problem, string fix) =>
        failures.Add((entityType, propertyName, problem, fix));

    /// <exception cref="InvalidOperationException">At least one failure was added; the message lists each, in the order added.</exception>
    public void ThrowIfAny(Type contextType)
    {
        if (failures.Count == 0)
            return;
        StringBuilder message = new();
        message.Append("The model of ").Append(contextType.FullName).Append(" cannot be built:");
        foreach ((Type entityType, string? propertyName, string problem, string fix) in failures)
        {
            message.Append('\n').Append("- ").Append(contextType.Name).Append(": ").Append(entityType.Name);
            if (propertyName is not null)
                message.Append('.').Append(propertyName);
            message.Append(": ").Append(problem).Append(" Fix: ").Append(fix);
        }
        throw new InvalidOperationException(message.ToString());
    }
}
