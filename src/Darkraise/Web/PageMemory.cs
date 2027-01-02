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
}

/// <summary>
/// What a document of the window and its frames hold together, against <see cref="WebLimits.MemoryBudget"/>. Each kind tells by how
/// much its own count has changed, where it counts. Pictures give way to everything else and layouts to scripts, fonts and
/// style sheets. The count of pictures is told from any thread, all else happens on the owner thread.
/// </summary>
internal sealed class PageMemory(long max)
{
    // A page whose scripts leave no room still shows a part of itself.
    private const int LayoutShare = 16;

    // A picture that had to go comes back once there is this much more room than it takes, and twice as much each time it goes:
    // what holds a little more in one frame and a little less in the next does not have it read again and again.
    private const int SlackShare = 64;
    private const int MostDoublings = 5;

    private readonly List<IPageMemoryHolder> _holders = [];
    private long _pictures;
    private long _layouts;
    private long _rest;

    public long Max { get; } = max;

    public long Held => Interlocked.Read(ref _pictures) + Interlocked.Read(ref _layouts) + Interlocked.Read(ref _rest);

    /// <summary>Gets what is left, below zero when more is held than may be.</summary>
    public long Left => Max - Held;

    private long LeastOfLayouts => Max / LayoutShare;

    private long RoomOfLayouts => Math.Max(Max - _rest, LeastOfLayouts);

    public void Join(IPageMemoryHolder holder) => _holders.Add(holder);

    public void Leave(IPageMemoryHolder holder) => _holders.Remove(holder);

    /// <summary>Pixels, files or names of pictures came or went. Any thread.</summary>
    public void ChangePictures(long by) => Interlocked.Add(ref _pictures, by);

    /// <summary>Scripts, fonts or style sheets came or went.</summary>
    /// <returns>False when they hold too much, though all else gave way.</returns>
    public bool Change(long by)
    {
        Interlocked.Add(ref _rest, by);
        if (by <= 0 || Left >= 0)
            return true;
        Give(0, MemoryStep.Drawn);
        if (_layouts > RoomOfLayouts)
            LayAgain(null);
        return HasRoom(0);
    }

    /// <summary>Whether so much more of scripts, fonts or style sheets fits, when all else gives way.</summary>
    public bool HasRoom(long bytes) => _rest + bytes + Math.Min(_layouts, LeastOfLayouts) <= Max;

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

    /// <summary>Makes room for a picture or a font, when what the latest frames do not draw is enough for that.</summary>
    public bool TryMakeRoom(long bytes)
    {
        if (!CouldMakeRoom(bytes))
            return false;
        Give(bytes, MemoryStep.Undrawn);
        return bytes <= Left;
    }

    public bool CouldMakeRoom(long bytes) => bytes <= Left || bytes <= Left + _holders.Sum(static holder => holder.Spare);

    /// <summary>Whether a picture that did not fit, and had to go so many times, may be tried again.</summary>
    public bool CouldTakeBack(long bytes, int timesGone) =>
        CouldMakeRoom(bytes + (Max / SlackShare << Math.Min(timesGone, MostDoublings)));

    private void Give(long bytes, MemoryStep last)
    {
        for (MemoryStep step = MemoryStep.Files; step <= last; step++)
        for (int i = _holders.Count - 1; i >= 0 && Left < bytes; i--)
            _holders[i].LetGo(step, bytes);
    }

    private void LayAgain(IPageMemoryHolder? except)
    {
        foreach (IPageMemoryHolder holder in _holders)
            if (!ReferenceEquals(holder, except))
                holder.LayAgain();
    }
}
