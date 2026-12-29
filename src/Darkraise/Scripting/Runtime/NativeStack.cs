using System.Runtime.CompilerServices;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// Whether the running thread has a given amount of native stack left. .NET answers only for the amount it needs itself
/// (128 KiB in a 64-bit process, <see cref="RuntimeHelpers.TryEnsureSufficientExecutionStack"/>), so a larger one is
/// checked by asking again from further down.
/// </summary>
internal static class NativeStack
{
    // Less than what .NET has just answered for, so taking it cannot overflow.
    private const int Block = 32 * 1024;

    // The deepest place this thread was found to have t_reserve bytes left at. A thread's stack does not move, so every
    // place above it has them too, and only a call nested deeper than any before it is checked again. Zero until the
    // thread's first check.
    [ThreadStatic]
    private static nuint t_checkedAt;

    [ThreadStatic]
    private static int t_reserve;

    /// <summary>Whether <paramref name="reserve"/> bytes are left, and what .NET needs besides.</summary>
    public static unsafe bool Has(int reserve)
    {
        byte here;
        if (t_checkedAt != 0 && (nuint)(&here) >= t_checkedAt && reserve <= t_reserve)
            return true;
        if (!Reaches(reserve))
            return false;
        t_checkedAt = (nuint)(&here);
        t_reserve = reserve;
        return true;
    }

    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe bool Reaches(int bytes)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return false;
        if (bytes <= 0)
            return true;
        byte* block = stackalloc byte[Block];
        // The result goes through the block, so that the block is there while the call runs.
        *block = Reaches(bytes - Block) ? (byte)1 : (byte)0;
        return Volatile.Read(ref *block) != 0;
    }
}
