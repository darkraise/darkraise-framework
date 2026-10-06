namespace Darkraise.Imaging.Editor;

/// <summary>Doc 16 seam S8: the folder a request originated from. Stored in v1, consumed in v2.</summary>
public readonly record struct SourceContext(string? OriginFolder);
