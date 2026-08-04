namespace Darkraise.Win32UI.Controls;

/// <summary>
/// A proposed link, passed to validation and to <c>ConnectionCreating</c> before any
/// <see cref="GraphEdge"/> exists. Mirrors xyflow's <c>Connection</c>.
/// </summary>
public readonly record struct GraphConnection(string SourceId, string? SourceHandleId, string TargetId, string? TargetHandleId);
