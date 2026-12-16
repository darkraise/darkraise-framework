using System.Runtime.CompilerServices;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Heif;

// One decode call's allocations: every plane, canvas, reference slot and auxiliary canvas is charged against
// MaxDecompressedBytes before it is allocated, once. A released buffer is kept and handed out again for the next request
// of the same type and length (grid tiles, sequence frames), cleared and without a second charge.
internal sealed class HeifDecodeBudget(DecodeLimits limits)
{
    private readonly Dictionary<(Type, int), Stack<Array>> _released = [];
    private long _charged;

    public DecodeLimits Limits { get; } = limits ?? throw new ArgumentNullException(nameof(limits));

    // The bytes charged so far.
    public long Charged => _charged;

    // The container reader's limits: items and their references against MaxItems (never MaxFrames, which counts only
    // the frames shown to the caller), item data against MaxItemBytes and MaxInputBytes, nesting against
    // MaxNestingDepth.
    public ContainerLimits ContainerLimits =>
        Limits.ToContainerLimits() with
        {
            MaxChainLength = Limits.MaxItems,
            MaxItemBytes = Limits.MaxItemBytes,
            MaxInputBytes = Limits.MaxInputBytes,
        };

    public T[] Allocate<T>(long count, string what)
        where T : unmanaged
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count <= Array.MaxLength && _released.TryGetValue((typeof(T), (int)count), out Stack<Array>? kept) && kept.Count > 0)
        {
            var reused = (T[])kept.Pop();
            Array.Clear(reused);
            return reused;
        }

        if (count > Array.MaxLength)
        {
            throw new ImageLimitExceededException(
                $"{what} needs {count} values, over the Array.MaxLength cap of {Array.MaxLength}."
            );
        }

        long bytes = count * Unsafe.SizeOf<T>();
        if (bytes > Limits.MaxDecompressedBytes - _charged)
        {
            throw new ImageLimitExceededException(
                $"{what} needs {bytes} bytes with {_charged} already charged, over the MaxDecompressedBytes cap of {Limits.MaxDecompressedBytes}."
            );
        }

        T[] buffer = AllocationHook.Allocate<T>(count);
        _charged += bytes;
        return buffer;
    }

    public void Release<T>(T[] buffer)
        where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (!_released.TryGetValue((typeof(T), buffer.Length), out Stack<Array>? kept))
        {
            kept = new Stack<Array>();
            _released[(typeof(T), buffer.Length)] = kept;
        }

        kept.Push(buffer);
    }
}
