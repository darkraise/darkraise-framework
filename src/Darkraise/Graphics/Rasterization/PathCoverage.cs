using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Rasterization;

// The coverage of a path that is drawn at many places a whole number of pixels apart.
internal sealed class PathCoverage : ICoverageSink
{
    private readonly RectI _area;
    private readonly byte[] _values;
    private int _top = int.MaxValue;
    private int _bottom = int.MinValue;

    // area holds all the path touches.
    internal PathCoverage(RectI area)
    {
        _area = area;
        _values = new byte[area.Width * area.Height];
    }

    internal int Bytes => _values.Length;

    public void Row(int x, int y, ReadOnlySpan<byte> coverage)
    {
        coverage.CopyTo(_values.AsSpan(((y - _area.Y) * _area.Width) + x - _area.X));
        _top = Math.Min(_top, y);
        _bottom = Math.Max(_bottom, y + 1);
    }

    // Gives the rows inside the clip, as if the path were moved first.
    internal void Send(int right, int down, RectI clip, ICoverageSink sink)
    {
        int first = Math.Max(_top, clip.Y - down),
            last = Math.Min(_bottom, clip.Bottom - down),
            from = Math.Max(_area.X, clip.X - right),
            to = Math.Min(_area.Right, clip.Right - right);
        if (from >= to)
            return;
        for (int y = first; y < last; y++)
            sink.Row(from + right, y + down, _values.AsSpan(((y - _area.Y) * _area.Width) + from - _area.X, to - from));
    }
}
