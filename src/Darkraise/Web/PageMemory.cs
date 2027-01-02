namespace Darkraise.Web;

/// <summary>What gives its memory back when a page holds too much, in this order.</summary>
internal enum MemoryStep : byte
{
    /// <summary>The files of pictures, which can be asked for again.</summary>
    Files,

    /// <summary>The pixels of pictures that the latest frame did not draw.</summary>
    Undrawn,

    /// <summary>The pixels of all others, for what is no picture.</summary>
    Drawn,
}

/// <summary>A document of the window or of one of its frames, as <see cref="PageMemory"/> sees it. Used on the owner thread.</summary>
internal interface IPageMemoryHolder
{
    /// <summary>Gets what it can let go of without a change of the frame that is shown.</summary>
    long Spare { get; }

    /// <summary>Lets go of memory, until the page has room for so many bytes.</summary>
    void LetGo(MemoryStep step, long bytes);

    /// <summary>Is laid out again, in the room that there is then.</summary>
    void LayAgain();

    /// <summary>Lets go of the font files that no text uses any more; false when there is none.</summary>
    bool LetGoOfFonts();
}

/// <summary>
/// What a document of the window and its frames hold together, against <see cref="WebLimits.MemoryBudget"/>. Each kind tells by how
/// much its own count has changed, where it counts. Pictures give way to everything else and layouts to scripts, fonts and
/// style sheets. What pictures hold and what arrives is told from any thread, all else happens on the owner thread.
/// </summary>
/// <param name="max">The most bytes.</param>
/// <param name="clock">The time of the page's host.</param>
internal sealed class PageMemory(long max, Func<TimeSpan> clock)
{
    // A page whose scripts leave no room still shows a part of itself.
    private const int LayoutShare = 16;

    // What the scripts, fonts and style sheets of all frames may take, and again their pictures that arrive. The window has room for as much as each of its own may hold,
    // whatever the pages of other sites in it do.
    private const int FramesShare = 4;

    // What was left out comes back once there is this much more room than it takes. Where that goes again soon after, the next
    // time waits, and twice as long each time: what holds much in one frame and little in the next has no picture read and no
    // page laid out again and again.
    private const int SlackShare = 64;
    private const int MostDoublings = 5;
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Calm = TimeSpan.FromMinutes(1);

    private readonly List<IPageMemoryHolder> _holders = [];
    private long _pictures;
    private long _layouts;
    private long _rest;
    private long _restOfFrames;
    private long _arriving;
    private long _arrivingOfFrames;
    private long _arrivingPictures;
    private long _arrivingPicturesOfFrames;
    private readonly Lock _lock = new();
    private readonly List<ArrivingFile> _picturesToEnd = [];
    private bool _hasReturned = true;
    private TimeSpan? _returnedAt;
    private int _timesGone;

    public long Max { get; } = max;

    public long Held =>
        Interlocked.Read(ref _pictures)
        + Interlocked.Read(ref _layouts)
        + Interlocked.Read(ref _rest)
        + Interlocked.Read(ref _arriving)
        + Interlocked.Read(ref _arrivingPictures);

    /// <summary>Gets what is left, below zero when more is held than may be.</summary>
    public long Left => Max - Held;

    /// <summary>Gets the room that there is for what was left out.</summary>
    public long RoomToReturn => Left + Spare - Slack;

    /// <summary>Gets how much more room than before a layout that was cut short is made again for.</summary>
    public long Slack => Max / SlackShare;

    /// <summary>Gets when what was left out may come back at the earliest.</summary>
    public TimeSpan ReturnsAt { get; private set; }

    public bool MayReturn => clock() >= ReturnsAt;

    private long Spare => _holders.Sum(static holder => holder.Spare);

    private long LeftOfFrames => (Max / FramesShare) - _restOfFrames;

    private long LeastOfLayouts => Max / LayoutShare;

    private long RoomOfLayouts => Math.Max(Max - _rest, LeastOfLayouts);

    public void Join(IPageMemoryHolder holder) => _holders.Add(holder);

    public void Leave(IPageMemoryHolder holder) => _holders.Remove(holder);

    /// <summary>Pixels, files or names of pictures came or went. Any thread.</summary>
    public void ChangePictures(long by) => Interlocked.Add(ref _pictures, by);

    /// <summary>Files that arrive hold more or less. Any thread.</summary>
    public void ChangeArriving(long by, bool isFrame, bool isPicture)
    {
        Interlocked.Add(ref (isPicture ? ref _arrivingPictures : ref _arriving), by);
        if (isFrame)
            Interlocked.Add(ref (isPicture ? ref _arrivingPicturesOfFrames : ref _arrivingOfFrames), by);
    }

    /// <summary>A picture arrives, which ends when what is no picture needs its memory. Any thread.</summary>
    public void Join(ArrivingFile picture)
    {
        lock (_lock)
            _picturesToEnd.Add(picture);
    }

    /// <summary>A picture arrives no more. Any thread.</summary>
    public void Leave(ArrivingFile picture)
    {
        lock (_lock)
            _picturesToEnd.Remove(picture);
    }

    /// <summary>Whether the pictures that arrive in memory may hold so much more: those of all frames have a share. Any thread.</summary>
    public bool HasRoomForPicture(long bytes, bool isFrame) =>
        !isFrame || Interlocked.Read(ref _arrivingPicturesOfFrames) + bytes <= Max / FramesShare;

    /// <summary>
    /// Whether so much more of a file that is no picture may arrive in memory, when all else gives way; that of frames only while
    /// their scripts could still take it. Any thread.
    /// </summary>
    public bool HasRoomToArrive(long bytes, bool isFrame) =>
        Interlocked.Read(ref _rest)
            + Interlocked.Read(ref _arriving)
            + bytes
            + Math.Min(Interlocked.Read(ref _layouts), LeastOfLayouts)
            <= Max
        && (
            !isFrame || Interlocked.Read(ref _restOfFrames) + Interlocked.Read(ref _arrivingOfFrames) + bytes <= Max / FramesShare
        );

    /// <summary>Has the pictures give way to what arrived meanwhile.</summary>
    public void MakeRoomForArrived()
    {
        if (Left < 0)
            Give(0, MemoryStep.Drawn);
    }

    /// <summary>Scripts, fonts or style sheets came or went.</summary>
    /// <param name="by">How much.</param>
    /// <param name="isFrame">Whether they are of a frame.</param>
    /// <returns>False when they hold too much, though all else gave way.</returns>
    public bool Change(long by, bool isFrame)
    {
        Interlocked.Add(ref _rest, by);
        if (isFrame)
            Interlocked.Add(ref _restOfFrames, by);
        if (by <= 0 || Left >= 0 && (!isFrame || LeftOfFrames >= 0))
            return true;
        Give(0, MemoryStep.Drawn);
        if (_layouts > RoomOfLayouts)
            LayAgain(null);
        if (HasRoom(0, isFrame))
            return true;
        foreach (IPageMemoryHolder holder in _holders)
            if (holder.LetGoOfFonts() && HasRoom(0, isFrame))
                return true;
        return false;
    }

    /// <summary>What was shown had to go, or is shown in part.</summary>
    public void Gone()
    {
        if (!_hasReturned)
            return;
        _hasReturned = false;
        TimeSpan now = clock();
        _timesGone = now - _returnedAt < Calm ? Math.Min(_timesGone + 1, MostDoublings + 1) : 0;
        ReturnsAt = _timesGone == 0 ? now : now + FirstWait * (1 << (_timesGone - 1));
    }

    /// <summary>What was left out comes back.</summary>
    public void Returned() => (_hasReturned, _returnedAt) = (true, clock());

    /// <summary>Whether so much more of scripts, fonts or style sheets fits, when all else gives way.</summary>
    public bool HasRoom(long bytes, bool isFrame) =>
        _rest + bytes + Math.Min(_layouts, LeastOfLayouts) <= Max && (!isFrame || bytes <= LeftOfFrames);

    /// <summary>The boxes, lines and display list of a document changed, which pictures give way to.</summary>
    public void ChangeLayout(IPageMemoryHolder holder, long by)
    {
        Interlocked.Add(ref _layouts, by);
        if (by <= 0 || Left >= 0)
            return;
        Give(0, MemoryStep.Drawn);
        if (_layouts > RoomOfLayouts)
            LayAgain(holder);
    }

    /// <summary>What a document's layout may hold; the frames leave the window at least half.</summary>
    /// <param name="own">What its last layout holds, which the new one takes the place of.</param>
    /// <param name="isWindow">Whether it is the document of the window.</param>
    public long RoomForLayout(long own, bool isWindow)
    {
        long left = RoomOfLayouts - (_layouts - own);
        return Math.Max(left, isWindow ? RoomOfLayouts / 2 : 0);
    }

    /// <summary>Makes room for a font, and tells how much there is then; less than it takes when there is not enough.</summary>
    public long MakeRoomForFont(long bytes, bool isFrame)
    {
        long most = isFrame ? LeftOfFrames : long.MaxValue;
        if (bytes <= most)
        {
            long spare = Spare;
            if (bytes <= Left + spare + Interlocked.Read(ref _arrivingPictures))
                EndPictures(bytes - spare);
            TryMakeRoom(bytes);
        }
        return Math.Min(most, Left);
    }

    /// <summary>Makes room for a picture or a font, when what the latest frames do not draw is enough for that.</summary>
    public bool TryMakeRoom(long bytes)
    {
        if (!CouldMakeRoom(bytes))
            return false;
        Give(bytes, MemoryStep.Undrawn);
        return bytes <= Left;
    }

    public bool CouldMakeRoom(long bytes) => bytes <= Left || bytes <= Left + Spare;

    private void Give(long bytes, MemoryStep last)
    {
        for (MemoryStep step = MemoryStep.Files; step <= last; step++)
        for (int i = _holders.Count - 1; i >= 0 && Left < bytes; i--)
            _holders[i].LetGo(step, bytes);
        if (last == MemoryStep.Drawn)
            EndPictures(bytes);
    }

    // Those of frames first, then the largest.
    private void EndPictures(long bytes)
    {
        lock (_lock)
            while (
                Left < bytes
                && _picturesToEnd
                    .Where(static picture => picture.IsLarge)
                    .MaxBy(static picture => (picture.IsFrame, picture.Held))
                    is { } next
            )
            {
                _picturesToEnd.Remove(next);
                next.End();
            }
    }

    private void LayAgain(IPageMemoryHolder? except)
    {
        foreach (IPageMemoryHolder holder in _holders)
            if (!ReferenceEquals(holder, except))
                holder.LayAgain();
    }
}
