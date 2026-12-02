using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Providers;

namespace Darkraise.Data;

/// <summary>
/// The options of a context: the provider it uses and the context type they were built for. Only
/// <see cref="DbContextOptionsBuilder{TContext}"/> creates them.
/// </summary>
[Experimental("DRDATA001")]
public abstract class DbContextOptions
{
    private protected DbContextOptions(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type contextType,
        DatabaseProvider? provider
    )
    {
        ContextType = contextType;
        Provider = provider;
    }

    /// <summary>The <c>TContext</c> the options were built for; its sets make the model.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    internal Type ContextType { get; }

    /// <summary>The provider, or null when the builder was given none.</summary>
    internal DatabaseProvider? Provider { get; }
}
