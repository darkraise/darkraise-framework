namespace Darkraise.Browser.Model;

/// <summary>
/// Writes the files of the profile away from the window's thread. A store calls <see cref="Save"/> there after each change, with
/// a function over a copy of its data that nothing changes any more; that function makes the bytes, and the file is written, on a
/// thread of the pool: one file at a time, <see cref="Delay"/> after the first change that is not written yet, and with the
/// newest data alone. At the end the window awaits <see cref="FlushAsync"/>.
/// </summary>
public sealed class ProfileWriter
{
    private readonly IProfileFolder _folder;
    private readonly TimeProvider _clock;

    /// <summary>Creates the writer.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="clock">What the delay is counted by.</param>
    public ProfileWriter(IProfileFolder folder, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(clock);
        (_folder, _clock) = (folder, clock);
    }

    /// <summary>Gets how long changes are gathered before they are written: one second.</summary>
    public static TimeSpan Delay { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets who is told that a file could not be written, with its name and why, on a thread of the pool. The change is
    /// kept in memory and goes with the next one that is saved.
    /// </summary>
    public Action<string, Exception>? Failed { get; set; }

    /// <summary>Has a file written soon.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Makes what it holds, on a thread of the pool.</param>
    public void Save(string name, Func<byte[]> content) => throw new NotImplementedException();

    /// <summary>Has a file deleted at once, and forgets what was to be written to it.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>A task that ends when it is gone, or when <see cref="Failed"/> was told that it is not.</returns>
    public Task DeleteAsync(string name) => throw new NotImplementedException();

    /// <summary>Writes now what waits to be written.</summary>
    /// <returns>A task that ends when all is written or has failed; it never fails itself.</returns>
    public Task FlushAsync() => throw new NotImplementedException();
}
