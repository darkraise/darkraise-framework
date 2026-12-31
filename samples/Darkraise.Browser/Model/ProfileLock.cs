namespace Darkraise.Browser.Model;

/// <summary>The lock that a browser holds while it changes a file that another one may change too.</summary>
internal static class ProfileLock
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    /// <summary>Takes the lock, on a thread of the pool: it waits for the browser that has it.</summary>
    /// <param name="folder">The profile.</param>
    /// <returns>The lock, to be disposed.</returns>
    /// <exception cref="IOException">Another browser keeps it.</exception>
    public static IDisposable Take(IProfileFolder folder)
    {
        long start = Environment.TickCount64;
        while (true)
        {
            if (folder.TryLock("profile") is { } hold)
                return hold;
            if (Environment.TickCount64 - start > Wait.TotalMilliseconds)
                throw new IOException("Another browser keeps the profile locked.");
            Thread.Sleep(15);
        }
    }
}
