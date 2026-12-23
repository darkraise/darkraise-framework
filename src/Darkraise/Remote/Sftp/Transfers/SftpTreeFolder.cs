using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// A directory of a tree that the walk has come to. It lasts as long as anything in it is under way: whoever ends the last of it
// gives it its own permissions and times, and only then does the directory above it have one thing less under way. So nothing is
// written into a directory that is finished, which would give it a new time.
[Experimental("DRREMOTE001")]
internal sealed class SftpTreeFolder(SftpTreeFolder? parent, SftpTreeEntry entry, string source, string target)
{
    // The walk holds the directory itself until it has started everything that lies in it.
    private int _holds = 1;

    // Null for the root of the tree, which is the one the caller named.
    public SftpTreeFolder? Parent { get; } = parent;

    public string Name { get; } = entry.Name;

    public bool IsLink { get; } = entry.IsLink;

    // Whether a link can stand between this directory and the one it lies in. True for a link.
    public bool MayBeLink { get; } = entry.IsLink || entry.MayBeLink;

    // The same of any place on the way here from the root. Without one the directory is none of those that it lies in.
    public bool IsBehindLink { get; } = entry.IsLink || entry.MayBeLink || parent is { IsBehindLink: true };

    // The path on the side that is read, and the one on the other side.
    public string Source { get; } = source;

    public string Target { get; } = target;

    public int Depth { get; } = parent is null ? 0 : parent.Depth + 1;

    // How many links were followed on the way here from the root.
    public int Links { get; } = (parent?.Links ?? 0) + (entry.IsLink ? 1 : 0);

    // Those of the source. Only the root of a download and the directories of an upload do not come with them.
    public SftpAttributes Attributes { get; set; } = entry.Attributes ?? new SftpAttributes();

    // The path of the source without links, once somebody had to know it.
    public string? RealPath { get; set; }

    // What the server's listing of the directory comes to: two that have the same one hold the same. Null for an empty one, for one
    // without a time in it, and in an upload.
    public string? Listing { get; set; }

    // Whether the target is there and may be written to.
    public bool IsEntered { get; set; }

    // Whether this call made the target, so that nothing can be in it yet.
    public bool IsNew { get; set; }

    // Before anything is started in the directory, or waits for its turn.
    public void Hold() => Interlocked.Increment(ref _holds);

    // True for whoever ended the last of it.
    public bool Release() => Interlocked.Decrement(ref _holds) == 0;
}
