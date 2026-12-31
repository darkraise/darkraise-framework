using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>The memory that the dictionaries of decoders which work together may take.</summary>
internal sealed class DictionaryBudget(long max)
{
    private long _taken;

    internal int Take(long size)
    {
        if (size > max - _taken || size > Array.MaxLength - 64)
        {
            throw new ImageLimitExceededException(
                $"The decoders need more than the {max} bytes of memory for dictionaries that are allowed."
            );
        }

        _taken += size;
        return (int)size;
    }
}
