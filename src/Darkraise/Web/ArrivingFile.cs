using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Reads the answer that holds a file of a page. An image or a font goes to the disk once it has grown past
/// <see cref="InMemory"/>, where there is room for it; all else stays in memory and counts there until this is disposed. A picture
/// gives its memory back when something else needs it (<see cref="End"/>).
/// </summary>
internal sealed class ArrivingFile(
    PageFiles files,
    PageMemory memory,
    PageDisk disk,
    NetworkDestination destination,
    bool isFrame,
    CancellationToken token
) : IDisposable
{
    /// <summary>
    /// The largest file that always stays in memory: most of a page's files are smaller, and unpacking a larger one takes far longer
    /// than writing and reading it.
    /// </summary>
    internal const int InMemory = 1024 * 1024;

    // What is collected for each write.
    private const int Piece = 64 * 1024;

    private const string NoRoom = "The page holds all the memory it may.";

    private readonly bool _isPicture = destination == NetworkDestination.Image;
    private bool _mayUseDisk = destination is NetworkDestination.Image or NetworkDestination.Font;
    private DiskFile? _file;
    private byte[] _buffer = [];
    private int _count;

    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _ending = CancellationTokenSource.CreateLinkedTokenSource(token);
    private long _held;
    private bool _isOver;
    private volatile bool _gaveWay;

    public bool IsFrame => isFrame;

    public long Held => Interlocked.Read(ref _held);

    /// <summary>Gets whether <see cref="End"/> gives back more than the piece that each file has.</summary>
    public bool IsLarge => Held > Piece + 1;

    private long Length => _count + (_file?.Length ?? 0);

    /// <summary>Reads the answer's body.</summary>
    /// <returns>What became of it, with the bytes, or the file that holds them, whose user the caller is then.</returns>
    public async Task<(NetworkContent Content, DiskFile? File)> ReadAsync(NetworkResponse response, int maxBytes)
    {
        if (response.Failure != NetworkFailure.None)
            return (NetworkContent.Failed(response.Failure, response.Reason!), null);
        if (response.Length > maxBytes)
            return (NetworkResponse.TooLarge(maxBytes), null);
        int most = Math.Min(maxBytes, Array.MaxLength - 1) + 1;
        if (_isPicture)
            memory.Join(this);
        Resize((int)Math.Min(most, Math.Min(response.Length ?? Piece, Piece) + 1));
        try
        {
            while (true)
            {
                _ending.Token.ThrowIfCancellationRequested();
                if (_count == _buffer.Length && !MakeRoom(response.Length + 1, most))
                    return (NetworkContent.Failed(NetworkFailure.TooLarge, NoRoom), null);
                int read = await response.Body.ReadAsync(_buffer.AsMemory(_count), _ending.Token).ConfigureAwait(false);
                _count += read;
                if (Length > maxBytes)
                    return (NetworkResponse.TooLarge(maxBytes), null);
                if (read > 0)
                    continue;
                if (_file is null || TryFlush() || TakeBack(most))
                    return Take();
                return (NetworkContent.Failed(NetworkFailure.TooLarge, NoRoom), null);
            }
        }
        catch (Exception) when (_gaveWay)
        {
            return (NetworkContent.Failed(NetworkFailure.TooLarge, NoRoom), null);
        }
        catch (NetworkBodyException e)
        {
            return (NetworkContent.Failed(e.Failure, e.Message), null);
        }
    }

    private (NetworkContent Content, DiskFile? File) Take()
    {
        DiskFile? file = _file;
        _file = null;
        ReadOnlyMemory<byte> bytes = file is null ? _buffer.AsMemory(0, _count) : default;
        _buffer = [];
        return (NetworkContent.Read(bytes), file);
    }

    private bool MakeRoom(long? promised, int most)
    {
        if (_file is null && _mayUseDisk && _count > InMemory)
            _mayUseDisk = (_file = disk.TryCreate(isFrame)) is not null;
        if (_file is not null)
            return TryFlush() || TakeBack(most);
        int larger = NetworkResponse.Grown(
            _buffer.Length,
            _count + 1,
            promised,
            _mayUseDisk ? Math.Min(most, InMemory + 1) : most
        );
        if (!HasRoom(larger - _buffer.Length))
        {
            larger = Math.Min(larger, LittleLarger(_count));
            if (!HasRoom(larger - _buffer.Length))
                return false;
        }
        Resize(larger);
        return true;
    }

    private bool TryFlush()
    {
        if (!_file!.TryWrite(_buffer.AsSpan(0, _count)))
        {
            files.MakeRoomOnDisk(_count);
            if (!_file.TryWrite(_buffer.AsSpan(0, _count)))
                return false;
        }
        _count = 0;
        if (_buffer.Length > Piece)
            Resize(Piece);
        return true;
    }

    // The disk takes no more: what is there goes on in memory.
    private bool TakeBack(int most)
    {
        DiskFile file = _file!;
        int before = (int)file.Length;
        int larger = Math.Min(most, LittleLarger(before + _count));
        if (!HasRoom(larger - _buffer.Length))
            return false;
        byte[] whole = new byte[larger];
        file.ReadAt(0, whole.AsSpan(0, before));
        _buffer.AsSpan(0, _count).CopyTo(whole.AsSpan(before));
        Hold(larger - _buffer.Length);
        (_buffer, _count) = (whole, before + _count);
        _mayUseDisk = false;
        _file = null;
        file.Dispose();
        return true;
    }

    // Where room is scarce a buffer has little to spare.
    private static int LittleLarger(int count) => (int)Math.Min(Array.MaxLength, count + count / 4L + 1);

    // A picture that is not small takes nothing but room that is left; to all else the pictures give way.
    private bool HasRoom(long bytes)
    {
        if (memory.Left < bytes)
            files.LetGo(bytes);
        return _isPicture
            ? (_buffer.Length + bytes <= InMemory + 1 || bytes <= memory.Left) && memory.HasRoomForPicture(bytes, isFrame)
            : memory.HasRoomToArrive(bytes, isFrame);
    }

    private void Resize(int length)
    {
        Hold(length - _buffer.Length);
        if (_count == 0)
            _buffer = new byte[length];
        else
            Array.Resize(ref _buffer, length);
    }

    private void Hold(long by)
    {
        lock (_lock)
        {
            if (_isOver)
                return;
            _held += by;
            memory.ChangeArriving(by, isFrame, _isPicture);
        }
        // Once it counts: what is left tells the pictures how much has to go.
        if (by > 0 && !_isPicture && memory.Left < 0)
            files.MakeRoomForArrived();
    }

    /// <summary>A picture's memory is needed: it counts nothing any more, and the reading ends as failed. Any thread.</summary>
    public void End()
    {
        lock (_lock)
        {
            if (_isOver)
                return;
            _gaveWay = true;
            CountNothing();
            // Not here: what waits for the network's answer would go on in this thread.
            _ = _ending.CancelAsync();
        }
    }

    // Under the lock.
    private void CountNothing()
    {
        _isOver = true;
        memory.ChangeArriving(-_held, isFrame, _isPicture);
        _held = 0;
    }

    /// <summary>Counts nothing any more, and lets go of a file that nobody took. Any thread, when the reading has ended.</summary>
    public void Dispose()
    {
        if (_isPicture)
            memory.Leave(this);
        lock (_lock)
            if (!_isOver)
                CountNothing();
        _ending.Dispose();
        _file?.Dispose();
    }
}
