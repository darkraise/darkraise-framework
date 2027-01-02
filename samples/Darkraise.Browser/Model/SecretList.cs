using System.Text.Json.Serialization.Metadata;

namespace Darkraise.Browser.Model;

/// <summary>
/// Things of the network that outlive the session, encrypted in one file that several browsers may write: each changes there only
/// what has changed in itself. The network says nothing of a change, so the window saves a while after a load, and at the end.
/// </summary>
/// <typeparam name="TKey">What tells two things apart.</typeparam>
/// <typeparam name="T">A thing.</typeparam>
internal sealed class SecretList<TKey, T>
    where TKey : notnull
    where T : class
{
    private readonly ProfileFile<IReadOnlyList<T>> _file;
    private readonly Func<T, TKey> _keyOf;

    // What the file has of this browser, as far as it knows. Another browser may keep others there.
    private Dictionary<TKey, T> _saved = [];

    private bool _isCleared;

    /// <summary>Creates the list; nothing is read yet.</summary>
    /// <param name="name">The file's name.</param>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes the file.</param>
    /// <param name="box">What encrypts it.</param>
    /// <param name="type">How a list is written.</param>
    /// <param name="isWhole">Whether a thing that was read lacks nothing.</param>
    /// <param name="keyOf">Gets the key of a thing.</param>
    public SecretList(
        string name,
        IProfileFolder folder,
        ProfileWriter writer,
        ISecretBox box,
        JsonTypeInfo<List<T>> type,
        Func<T, bool> isWhole,
        Func<T, TKey> keyOf
    )
    {
        _keyOf = keyOf;
        _file = new(
            name,
            folder,
            writer,
            [],
            bytes =>
                box.Open(bytes) is { } open && ProfileJson.Read(open, type) is { } things
                    ? [.. things.Where(thing => thing is not null && isWhole(thing))]
                    : null,
            things => box.Close(ProfileJson.Write([.. things], type))
        );
    }

    /// <summary>Reads the file, before the first load. One that cannot be read is set aside.</summary>
    public IReadOnlyList<T> Read()
    {
        if (_isCleared)
            return [];
        IReadOnlyList<T> things = _file.Read();
        _saved = ByKey(things);
        return things;
    }

    /// <summary>Has the things written soon. The same ones as last time are not written again.</summary>
    public void Save(IEnumerable<T> things)
    {
        Dictionary<TKey, T> now = ByKey(things);
        T[] changed =
        [
            .. now.Where(thing => !thing.Value.Equals(_saved.GetValueOrDefault(thing.Key))).Select(thing => thing.Value),
        ];
        HashSet<TKey> replaced = [.. changed.Select(_keyOf), .. _saved.Keys.Where(key => !now.ContainsKey(key))];
        if (replaced.Count == 0)
            return;
        _saved = now;
        _file.Change(others => [.. others.Where(thing => !replaced.Contains(_keyOf(thing))), .. changed]);
    }

    /// <summary>Deletes the file at once. Those of the network are to be cleared before, or the next save brings them back.</summary>
    public Task ClearAsync()
    {
        _saved = [];
        _isCleared = true;
        return _file.DeleteAsync();
    }

    private Dictionary<TKey, T> ByKey(IEnumerable<T> things)
    {
        var byKey = new Dictionary<TKey, T>();
        foreach (T thing in things)
            byKey[_keyOf(thing)] = thing;
        return byKey;
    }
}
