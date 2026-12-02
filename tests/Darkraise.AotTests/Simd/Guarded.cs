using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.AotTests.Simd;

internal sealed class Guarded<T>
    where T : unmanaged
{
    private const byte GuardByte = 0xA5;
    private readonly int _length;

    private Guarded(int length, bool leading)
    {
        int guard = (64 + Unsafe.SizeOf<T>() - 1) / Unsafe.SizeOf<T>();
        _length = length;
        Offset = leading ? guard : 0;
        Array = new T[Offset + length + guard];
        MemoryMarshal.AsBytes(Array.AsSpan(0, Offset)).Fill(GuardByte);
        MemoryMarshal.AsBytes(Array.AsSpan(Offset + length)).Fill(GuardByte);
    }

    public T[] Array { get; }

    public int Offset { get; }

    public Span<T> Body => Array.AsSpan(Offset, _length);

    public bool GuardsIntact =>
        !MemoryMarshal.AsBytes(Array.AsSpan(0, Offset)).ContainsAnyExcept(GuardByte)
        && !MemoryMarshal.AsBytes(Array.AsSpan(Offset + _length)).ContainsAnyExcept(GuardByte);

    public static Guarded<T> Copy(ReadOnlySpan<T> values)
    {
        Guarded<T> guarded = new(values.Length, leading: true);
        values.CopyTo(guarded.Body);
        return guarded;
    }

    public static Guarded<T> Zeroed(int length) => new(length, leading: true);

    public static Guarded<T> Trailing(ReadOnlySpan<T> values)
    {
        Guarded<T> guarded = new(values.Length, leading: false);
        values.CopyTo(guarded.Body);
        return guarded;
    }
}
