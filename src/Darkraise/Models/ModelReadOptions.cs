using Darkraise.IO;

namespace Darkraise.Models;

/// <summary>How a model is read.</summary>
public sealed record ModelReadOptions
{
    /// <summary>Default limits and no external files.</summary>
    public static ModelReadOptions Default { get; } = new();

    /// <summary>The limits the read enforces.</summary>
    public ModelLimits Limits { get; init; } = ModelLimits.Default;

    /// <summary>
    /// Opens an external file the model names, given its relative path with forward slashes, or returns null when it
    /// does not exist. Null reads no external file: each one is reported missing. The reader refuses a rooted path or
    /// a URI scheme before calling it.
    /// </summary>
    public Func<string, IByteSource?>? ResolveFile { get; init; }
}
