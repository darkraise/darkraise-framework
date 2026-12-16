using Darkraise.Data.Providers;

namespace Darkraise.Data.Testing;

/// <summary>A value per provider, for a test model whose mapping differs between them.</summary>
internal static class ProviderChoice
{
    /// <summary>The value for the options' provider; one the call does not name is refused.</summary>
    public static T By<T>(this DbContextOptions options, T postgres, T mysql, T sqlserver) =>
        options.Provider?.ProductName switch
        {
            "PostgreSQL" => postgres,
            "MySQL" => mysql,
            "SQL Server" => sqlserver,
            string other => throw new InvalidOperationException($"The model names no mapping for {other}."),
            null => throw new InvalidOperationException("The options name no provider."),
        };
}
