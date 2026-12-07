using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>The size of a terminal, in character cells and optionally in pixels.</summary>
/// <param name="Columns">The width in character cells.</param>
/// <param name="Rows">The height in character cells.</param>
/// <param name="PixelWidth">The width in pixels, or 0 when it is not known.</param>
/// <param name="PixelHeight">The height in pixels, or 0 when it is not known.</param>
[Experimental("DRREMOTE001")]
public readonly record struct TerminalSize(int Columns, int Rows, int PixelWidth = 0, int PixelHeight = 0);
