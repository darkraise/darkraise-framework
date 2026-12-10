namespace Darkraise.Imaging.Metadata;

/// <summary>A block a lenient read dropped or doubted, with where and why.</summary>
/// <param name="Kind">What the warning is about.</param>
/// <param name="Offset">The block's offset in the container, in bytes.</param>
/// <param name="ExceptionType">The name of the exception type a strict read would have thrown, or empty.</param>
/// <param name="Message">What went wrong.</param>
public sealed record MetadataWarning(MetadataWarningKind Kind, long Offset, string ExceptionType, string Message);
