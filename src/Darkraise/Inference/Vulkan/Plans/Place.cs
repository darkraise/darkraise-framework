using System.Runtime.InteropServices;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>The memory that a place belongs to.</summary>
internal enum PlaceKind
{
    /// <summary>Memory of a weight, a state or a constant, which never moves.</summary>
    Fixed,

    /// <summary>What lives within one run. All plans share it.</summary>
    Scratch,

    /// <summary>What the host writes for a run.</summary>
    Parameters,

    /// <summary>What the host reads after a run.</summary>
    Results,
}

/// <summary>Where the rows of a value lie.</summary>
/// <param name="Kind">The memory.</param>
/// <param name="Start">The address of the first row, or its distance in bytes from the start of memory that can move.</param>
/// <param name="Words">The 32-bit words from one row to the next.</param>
internal readonly record struct Place(PlaceKind Kind, ulong Start, uint Words)
{
    /// <summary>The same rows from a later column of 32 bits on.</summary>
    internal Place From(int column) => this with { Start = Start + (ulong)column * VulkanRows.WordBytes };
}

/// <summary>
/// The numbers that a dispatch is recorded with, in the order of the shader's block. Addresses come first, so that nothing has
/// to be filled up.
/// </summary>
internal sealed class PushConstants
{
    /// <summary>What every driver allows.</summary>
    internal const int MaxBytes = 128;

    private readonly byte[] _bytes = new byte[MaxBytes];
    private readonly List<(int Offset, PlaceKind Kind)> _moving = [];

    internal int Length { get; private set; }

    /// <summary>Adds an address, or nothing's when the shader does not use it.</summary>
    internal PushConstants Add(Place? place)
    {
        if (place is { Kind: not PlaceKind.Fixed and var kind })
            _moving.Add((Length, kind));
        return Append(place?.Start ?? 0);
    }

    internal PushConstants Add(uint number) => Append(number);

    internal PushConstants Add(float number) => Append(number);

    /// <summary>Writes the block with the places where movable memory is now.</summary>
    /// <param name="target">Room for <see cref="MaxBytes"/>.</param>
    /// <param name="addressOf">Where each kind of memory starts.</param>
    internal void Write(Span<byte> target, Func<PlaceKind, ulong> addressOf)
    {
        _bytes.CopyTo(target);
        foreach ((int offset, PlaceKind kind) in _moving)
            MemoryMarshal.Write(target[offset..], MemoryMarshal.Read<ulong>(target[offset..]) + addressOf(kind));
    }

    private PushConstants Append<T>(T number)
        where T : unmanaged
    {
        MemoryMarshal.Write(_bytes.AsSpan(Length), number);
        Length += Marshal.SizeOf<T>();
        return this;
    }
}
