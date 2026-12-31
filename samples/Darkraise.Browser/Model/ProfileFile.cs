namespace Darkraise.Browser.Model;

/// <summary>
/// One file of the profile that several browsers may change. What is written is never the whole data of this one: each change is a
/// function that is done to what the file holds by then, so that no browser undoes what another one did.
/// </summary>
/// <typeparam name="T">What the file holds, which nothing changes once it is made.</typeparam>
/// <param name="name">The file's name.</param>
/// <param name="folder">The profile.</param>
/// <param name="writer">What writes it.</param>
/// <param name="empty">What stands for no file.</param>
/// <param name="parse">Reads the data from bytes; null when they make no sense.</param>
/// <param name="format">Makes the bytes, on a thread of the pool.</param>
internal sealed class ProfileFile<T>(
    string name,
    IProfileFolder folder,
    ProfileWriter writer,
    T empty,
    Func<byte[], T?> parse,
    Func<T, byte[]> format
)
    where T : class
{
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private readonly T _empty = empty;

    // What the file held when it was read or written last, for one that is spoiled while the browser runs.
    private T _known = empty;

    // Those that are not in the file yet, in their order. Another list takes its place when they are forgotten.
    private List<Func<T, T>> _changes = [];

    /// <summary>Reads the file when the browser starts. A file that makes no sense is set aside.</summary>
    public T Read()
    {
        try
        {
            if (folder.Read(name) is not { } bytes)
                return _empty;
            if (parse(bytes) is { } data)
                return _known = data;
            folder.SetAside(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is there still, and the changes go to what it holds once it can be read.
        }
        return _empty;
    }

    /// <summary>Has a change written soon.</summary>
    /// <param name="change">Gives new data for what is there. It runs on a thread of the pool, and knows no control.</param>
    public void Change(Func<T, T> change)
    {
        lock (_gate)
            _changes.Add(change);
        writer.Save(name, Write);
    }

    /// <summary>Deletes the file at once. When that fails, it is emptied with the next write.</summary>
    public Task DeleteAsync()
    {
        Func<T, T> clear = _ => _empty;
        List<Func<T, T>> changes = [clear];
        lock (_gate)
            _changes = changes;
        return writer.RunAsync(
            name,
            () =>
            {
                try
                {
                    using (Lock())
                        folder.Delete(name);
                }
                catch
                {
                    writer.Save(name, WriteEmptied);
                    throw;
                }
                lock (_gate)
                {
                    _known = _empty;
                    changes.Remove(clear);
                }
            }
        );
    }

    // What was set aside holds as much as the file.
    private void WriteEmptied()
    {
        Write();
        string bad = name + ".bad";
        if (folder.Read(bad) is not null)
            folder.Delete(bad);
    }

    private void Write()
    {
        using (Lock())
        {
            T data = Current();
            List<Func<T, T>> changes;
            Func<T, T>[] taken;
            lock (_gate)
                (changes, taken) = (_changes, [.. _changes]);
            foreach (Func<T, T> change in taken)
                data = change(data);
            folder.Write(name, format(data));
            lock (_gate)
            {
                _known = data;
                if (_changes == changes)
                    changes.RemoveRange(0, taken.Length);
            }
        }
    }

    private T Current()
    {
        if (folder.Read(name) is not { } bytes)
            return _empty;
        if (parse(bytes) is { } data)
            return data;
        folder.SetAside(name);
        return _known;
    }

    private IDisposable Lock()
    {
        long start = Environment.TickCount64;
        while (true)
        {
            if (folder.TryLock("profile") is { } hold)
                return hold;
            if (Environment.TickCount64 - start > LockWait.TotalMilliseconds)
                throw new IOException("Another browser keeps the profile locked.");
            Thread.Sleep(15);
        }
    }
}
