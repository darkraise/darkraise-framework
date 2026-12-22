namespace Darkraise.Web;

/// <summary>
/// What a <see cref="WebPage"/> needs from the program that shows it: a clock, a way back onto the owner thread, and a
/// place to run background work. Win32UI's host posts through the UI thread's synchronization context and runs
/// background work on the thread pool; tests use <see cref="ManualWebHost"/>.
/// </summary>
public interface IWebHost
{
    /// <summary>Gets the time on a monotonic clock, from any origin.</summary>
    TimeSpan Now { get; }

    /// <summary>Queues a callback to run later on the owner thread, the thread that created the page.</summary>
    /// <param name="callback">The callback.</param>
    void Post(Action callback);

    /// <summary>Queues work to run off the owner thread: file reads and image decodes.</summary>
    /// <param name="work">The work; it reports its result through <see cref="Post"/>.</param>
    void RunBackground(Action work);
}
