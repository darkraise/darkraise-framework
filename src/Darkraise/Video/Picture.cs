using System.Runtime.InteropServices;

namespace Darkraise.Video;

/// <summary>The samples of a picture, as a decoder makes them and as others are made from it.</summary>
internal abstract class Picture
{
    private int _users;

    /// <summary>Whether nobody needs the picture any more.</summary>
    internal bool IsFree => Volatile.Read(ref _users) == 0;

    /// <summary>Says that one more needs it.</summary>
    internal void Keep() => Interlocked.Increment(ref _users);

    /// <summary>Says that one needs it no more.</summary>
    internal void Release() => Interlocked.Decrement(ref _users);

    /// <summary>Copies samples of a row, beginning with one of them, each as a number of 16 bits.</summary>
    internal abstract void CopyRow(int plane, int row, int column, Span<ushort> target);

    /// <summary>Copies samples of a row, beginning with one of them, each as a number of 8 bits.</summary>
    internal abstract void CopyRow(int plane, int row, int column, Span<byte> target);
}

/// <summary>A picture whose samples have one or two bytes.</summary>
internal sealed class Picture<T> : Picture
    where T : unmanaged
{
    // Kernels take many samples at once, also of the last ones.
    private const int Behind = 64;

    /// <param name="sizes">How many samples a row of each plane has, and how many rows there are.</param>
    internal Picture(params ReadOnlySpan<(int Width, int Height)> sizes)
    {
        Sizes = [.. sizes];
        Planes = [.. Sizes.Select(size => new T[size.Width * size.Height + Behind])];
    }

    /// <summary>Takes planes that were made elsewhere.</summary>
    internal Picture((int Width, int Height)[] sizes, T[][] planes)
    {
        (Sizes, Planes) = (sizes, planes);
    }

    /// <summary>The brightness, and then the two colours, if there are any.</summary>
    internal T[][] Planes { get; }

    internal (int Width, int Height)[] Sizes { get; }

    internal override void CopyRow(int plane, int row, int column, Span<ushort> target)
    {
        ReadOnlySpan<T> from = Planes[plane].AsSpan(row * Sizes[plane].Width + column, target.Length);
        if (typeof(T) == typeof(ushort))
        {
            MemoryMarshal.Cast<T, ushort>(from).CopyTo(target);
            return;
        }

        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(from);
        for (int i = 0; i < target.Length; i++)
            target[i] = bytes[i];
    }

    internal override void CopyRow(int plane, int row, int column, Span<byte> target)
    {
        ReadOnlySpan<T> from = Planes[plane].AsSpan(row * Sizes[plane].Width + column, target.Length);
        if (typeof(T) == typeof(byte))
        {
            MemoryMarshal.AsBytes(from).CopyTo(target);
            return;
        }

        ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<T, ushort>(from);
        for (int i = 0; i < target.Length; i++)
            target[i] = (byte)samples[i];
    }
}

/// <summary>Gives pictures of one size, and gives those again that nobody needs.</summary>
internal sealed class PicturePool<T>(params (int Width, int Height)[] sizes)
    where T : unmanaged
{
    // What a host keeps for longer is not waited for.
    private const int Most = 24;

    private readonly List<Picture<T>> _pictures = [];

    internal (int Width, int Height)[] Sizes => sizes;

    internal Picture<T> Take()
    {
        Picture<T>? picture = _pictures.Find(one => one.IsFree);
        if (picture is null)
        {
            picture = new Picture<T>(sizes);
            if (_pictures.Count < Most)
                _pictures.Add(picture);
        }

        picture.Keep();
        return picture;
    }
}
