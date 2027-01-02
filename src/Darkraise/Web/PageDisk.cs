using System.Security;

namespace Darkraise.Web;

/// <summary>
/// The large files of a document of the window and its frames that are on the disk while they are used, against
/// <see cref="WebLimits.DiskBudget"/>. Any thread.
/// </summary>
/// <param name="folder">Where they are; null for the system's temporary folder.</param>
/// <param name="max">The most bytes.</param>
internal sealed class PageDisk(string? folder, long max)
{
    // As in PageMemory: no page of another site takes what the window needs.
    private const int FramesShare = 4;

    private readonly Lock _lock = new();
    private long _held;
    private long _heldOfFrames;

    public long Held
    {
        get
        {
            lock (_lock)
                return _held;
        }
    }

    /// <summary>Makes a file, which only this process reads and which is gone with it; null when the folder takes none.</summary>
    public DiskFile? TryCreate(bool isFrame)
    {
        if (max == 0)
            return null;
        try
        {
            string place = folder ?? Path.GetTempPath();
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = 0,
                Options = FileOptions.RandomAccess | FileOptions.DeleteOnClose,
            };
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(place);
            else
            {
                const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                Directory.CreateDirectory(place, Owner | UnixFileMode.UserExecute);
                options.UnixCreateMode = Owner;
            }
            string path = Path.Combine(place, $"darkraise-page-{Guid.NewGuid():N}.tmp");
            var file = new DiskFile(new FileStream(path, options), this, isFrame);
            // Only Windows deletes the file of a program that breaks off; elsewhere one without a name can be used too.
            if (!OperatingSystem.IsWindows())
                File.Delete(path);
            return file;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
                        or SecurityException
            )
        {
            return null;
        }
    }

    public bool HasRoom(long bytes, bool isFrame)
    {
        lock (_lock)
            return Fits(bytes, isFrame);
    }

    internal bool TryHold(long bytes, bool isFrame)
    {
        lock (_lock)
        {
            if (!Fits(bytes, isFrame))
                return false;
            Change(bytes, isFrame);
            return true;
        }
    }

    internal void Release(long bytes, bool isFrame)
    {
        lock (_lock)
            Change(-bytes, isFrame);
    }

    private bool Fits(long bytes, bool isFrame) =>
        _held + bytes <= max && (!isFrame || _heldOfFrames + bytes <= max / FramesShare);

    private void Change(long by, bool isFrame)
    {
        _held += by;
        if (isFrame)
            _heldOfFrames += by;
    }
}
