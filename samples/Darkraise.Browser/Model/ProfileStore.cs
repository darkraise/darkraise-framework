namespace Darkraise.Browser.Model;

/// <summary>
/// What the stores share: a JSON file of the profile, read once when the store is made, and written by the
/// <see cref="ProfileWriter"/> after each change. A file that cannot be read as what it is, is set aside, and the store starts
/// empty. A store belongs to the window's thread, which raises <see cref="Changed"/>.
/// </summary>
public abstract class ProfileStore
{
    private protected ProfileStore(string fileName, IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(clock);
        (FileName, Folder, Writer, Clock) = (fileName, folder, writer, clock);
    }

    /// <summary>Raised after what the store holds has changed.</summary>
    public event EventHandler? Changed;

    private protected string FileName { get; }

    private protected IProfileFolder Folder { get; }

    private protected ProfileWriter Writer { get; }

    private protected TimeProvider Clock { get; }

    private protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
