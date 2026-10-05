using System.Buffers;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Rents the spatial stage's float planes from the shared array pool and counts what is out, so a test
/// can prove a cancelled or failed render returned every plane.
/// </summary>
internal sealed class PlanePool
{
    internal static PlanePool Shared { get; } = new();

    private int _outstanding;

    internal int Outstanding => Volatile.Read(ref _outstanding);

    internal FloatPlane Rent(int width, int height)
    {
        var data = ArrayPool<float>.Shared.Rent(Math.Max(1, width * height));
        Interlocked.Increment(ref _outstanding);
        return new FloatPlane(this, width, height, data);
    }

    internal void Return(float[] data)
    {
        ArrayPool<float>.Shared.Return(data);
        Interlocked.Decrement(ref _outstanding);
    }
}

/// <summary>A row-major W×H float plane. <see cref="Data"/> may be longer than W×H.</summary>
internal sealed class FloatPlane : IDisposable
{
    private readonly PlanePool _pool;
    private float[]? _data;

    internal FloatPlane(PlanePool pool, int width, int height, float[] data)
    {
        _pool = pool;
        Width = width;
        Height = height;
        _data = data;
    }

    internal int Width { get; }
    internal int Height { get; }

    internal float[] Data => _data ?? throw new ObjectDisposedException(nameof(FloatPlane));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _data, null) is { } data)
            _pool.Return(data);
    }
}
