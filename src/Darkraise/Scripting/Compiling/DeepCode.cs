using System.Runtime.ExceptionServices;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting.Compiling;

/// <summary>
/// Reads the text of a script, which its parser, its scope resolver and the compiler do by recursion. The thread that asks
/// may have little native stack, as a window's thread has: what nests deeper than <see cref="Shallow"/> levels, which any of
/// them can do, or finds that stack short is read again from its start on a thread of its own with <see cref="StackBytes"/>. So
/// whether a script can be read follows from its text alone, and not from where it is read.
/// </summary>
internal static class DeepCode
{
    internal const int Shallow = 128;

    // More than 1,024 levels take, in Debug too, where a level takes up to 4 KiB.
    private const int StackBytes = 16 * 1024 * 1024;

    private enum Place
    {
        Any,
        Caller,
        OwnThread,
    }

    [ThreadStatic]
    private static Place t_place;

    // The most levels that are read here.
    internal static int MostNesting(ScriptLimits limits) =>
        t_place == Place.Caller ? Math.Min(limits.MaxNesting, Shallow) : limits.MaxNesting;

    // A step of reading: apart from the others only where it is all that is asked for.
    internal static T ReadPart<T>(Func<T> read) => t_place == Place.Any ? Read(read) : read();

    internal static T Read<T>(Func<T> read)
    {
        if (t_place == Place.OwnThread)
            return read();
        Place outer = t_place;
        t_place = Place.Caller;
        try
        {
            return read();
        }
        catch (Exception e) when (e is DeepCodeException or JsException)
        {
            return ReadApart(read);
        }
        finally
        {
            t_place = outer;
        }
    }

    // The thread that waits has the running task or the reading, whose steps and bytes count on.
    private static T ReadApart<T>(Func<T> read)
    {
        T result = default!;
        ExceptionDispatchInfo? thrown = null;
        Heap.Running running = Heap.Take();
        var thread = new Thread(
            () =>
            {
                t_place = Place.OwnThread;
                Heap.Give(running);
                try
                {
                    result = read();
                }
                catch (Exception e)
                {
                    thrown = ExceptionDispatchInfo.Capture(e);
                }
            },
            StackBytes
        )
        {
            IsBackground = true,
            Name = "Script reader",
        };
        thread.Start();
        thread.Join();
        thrown?.Throw();
        return result;
    }
}

/// <summary>A script nests deeper than is read on the caller's stack.</summary>
internal sealed class DeepCodeException : Exception;
