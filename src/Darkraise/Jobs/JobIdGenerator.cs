namespace Darkraise.Jobs;

/// <summary>
/// Generates unique job identifiers.
/// </summary>
internal static class JobIdGenerator
{
    /// <summary>
    /// Generates a new unique job identifier.
    /// </summary>
    public static string NewId() => Guid.NewGuid().ToString("N");
}
