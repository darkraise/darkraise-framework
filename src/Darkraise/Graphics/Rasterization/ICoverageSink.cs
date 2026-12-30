namespace Darkraise.Graphics.Rasterization;

/// <summary>Receives a shape's coverage, row by row from the top; a row the shape does not touch is left out.</summary>
internal interface ICoverageSink
{
    /// <summary>Takes one row's coverage; the span is reused for the next row.</summary>
    /// <param name="x">The first pixel's x coordinate.</param>
    /// <param name="y">The row.</param>
    /// <param name="coverage">One value a pixel, 0 to 255.</param>
    void Row(int x, int y, ReadOnlySpan<byte> coverage);
}
