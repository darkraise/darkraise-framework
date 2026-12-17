using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class RepositoryChangeClassifierTests
{
    private static readonly RepositoryLayout Normal = new(
        @"C:\repo",
        @"C:\repo\.git",
        @"C:\repo\.git",
        IsBare: false,
        IsLinkedWorktree: false,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Linked = new(
        @"C:\wt",
        @"C:\repo\.git\worktrees\wt",
        @"C:\repo\.git",
        IsBare: false,
        IsLinkedWorktree: true,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Submodule = new(
        @"C:\super\mod",
        @"C:\super\.git\modules\mod",
        @"C:\super\.git\modules\mod",
        IsBare: false,
        IsLinkedWorktree: false,
        IsSubmodule: true,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    private static readonly RepositoryLayout Bare = new(
        null,
        @"C:\bare.git",
        @"C:\bare.git",
        IsBare: true,
        IsLinkedWorktree: false,
        IsSubmodule: false,
        ObjectFormat.Sha1,
        RefStorage.Files
    );

    [Theory]
    [InlineData(@"C:\repo\src\a.cs", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\yarn.lock", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.vs\state.json", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\src\.vs\x", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\repo\.git\HEAD.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\index", RepositoryChangeKind.Index)]
    [InlineData(@"C:\repo\.git\index.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\config", RepositoryChangeKind.Config)]
    [InlineData(@"C:\repo\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\refs\heads\main.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\packed-refs", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\logs\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\FETCH_HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\MERGE_HEAD", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\rebase-merge\msgnum", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\sequencer\todo", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\BISECT_LOG", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\objects\pack\pack-1.pack", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\objects\ab\cdef", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\objects\pack\tmp_pack_1", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\lfs\objects\ab\cd", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\fsmonitor--daemon\cookies\1", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\modules\lib\HEAD", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.git\info\exclude", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\repo\.git\worktrees\other\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\locked", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\gitdir", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\index", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\worktrees\other\logs\HEAD", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\COMMIT_EDITMSG", RepositoryChangeKind.None)]
    [InlineData(@"C:\elsewhere\file.txt", RepositoryChangeKind.None)]
    [InlineData("c:/repo/.git/head", RepositoryChangeKind.Head)]
    public void Paths_in_an_ordinary_repository_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Normal, path));
    }

    [Theory]
    [InlineData(@"C:\wt\a.txt", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\wt\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\worktrees\wt\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\repo\.git\worktrees\wt\index", RepositoryChangeKind.Index)]
    [InlineData(@"C:\repo\.git\worktrees\wt\MERGE_HEAD", RepositoryChangeKind.OperationState)]
    [InlineData(@"C:\repo\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\index", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\MERGE_HEAD", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\config", RepositoryChangeKind.Config)]
    [InlineData(@"C:\repo\.git\objects\pack\pack-1.idx", RepositoryChangeKind.Objects)]
    [InlineData(@"C:\repo\.git\worktrees\other\HEAD", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\worktrees\other\locked", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\src\a.txt", RepositoryChangeKind.None)]
    public void Paths_seen_from_a_linked_worktree_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Linked, path));
    }

    [Theory]
    [InlineData(@"C:\repo\.git\reftable\tables.list", RepositoryChangeKind.Head | RepositoryChangeKind.Refs)]
    [InlineData(
        @"C:\repo\.git\reftable\0x000000000001-0x000000000003-5a2b1c9d.ref",
        RepositoryChangeKind.Head | RepositoryChangeKind.Refs
    )]
    [InlineData(@"C:\repo\.git\reftable\tables.list.lock", RepositoryChangeKind.None)]
    public void Reftable_paths_in_an_ordinary_repository_report_head_and_refs(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Normal, path));
    }

    [Theory]
    [InlineData(@"C:\repo\.git\worktrees\wt\reftable\tables.list", RepositoryChangeKind.Head | RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\reftable\tables.list", RepositoryChangeKind.Refs)]
    public void Reftable_paths_seen_from_a_linked_worktree_report_only_its_own_head(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Linked, path));
    }

    [Theory]
    [InlineData(@"C:\super\mod\x.txt", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\super\mod\.git", RepositoryChangeKind.None)]
    [InlineData(@"C:\super\.git\modules\mod\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\super\.git\modules\mod\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\super\app.txt", RepositoryChangeKind.None)]
    public void Paths_of_a_submodule_are_classified(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Submodule, path));
    }

    [Fact]
    public void Watch_roots_cover_the_work_tree_and_any_git_dir_outside_it()
    {
        Assert.Equal(
            new WatchRoot[] { new(@"C:\repo", WatchRootKind.WorkTree), new(@"C:\repo\.git", WatchRootKind.Git) },
            RepositoryChangeClassifier.WatchRoots(Normal)
        );
        Assert.Equal(
            new WatchRoot[] { new(@"C:\wt", WatchRootKind.WorkTree), new(@"C:\repo\.git", WatchRootKind.Git) },
            RepositoryChangeClassifier.WatchRoots(Linked)
        );
        Assert.Equal(
            new WatchRoot[]
            {
                new(@"C:\super\mod", WatchRootKind.WorkTree),
                new(@"C:\super\.git\modules\mod", WatchRootKind.Git),
            },
            RepositoryChangeClassifier.WatchRoots(Submodule)
        );
        Assert.Equal(new WatchRoot[] { new(@"C:\bare.git", WatchRootKind.Git) }, RepositoryChangeClassifier.WatchRoots(Bare));
    }

    [Theory]
    [InlineData(@"\\server\share\repo", true)]
    [InlineData(@"\\wsl$\Ubuntu\home\me\repo", true)]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\repo", true)]
    [InlineData(@"\\?\UNC\server\share\repo", true)]
    [InlineData(@"\\?\C:\repo", false)]
    [InlineData(@"C:\repo", false)]
    public void Network_paths_need_polling(string path, bool expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.IsNetworkPath(path));
    }

    [Fact]
    public void A_mapped_network_drive_needs_polling_and_a_local_drive_does_not()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "drive letters and mapped drives exist only on Windows");
        DriveType Fake(string root) => root.StartsWith('Z') ? DriveType.Network : DriveType.Fixed;

        Assert.True(RepositoryChangeClassifier.IsNetworkPath(@"Z:\repo", Fake));
        Assert.True(RepositoryChangeClassifier.IsNetworkPath(@"\\?\Z:\repo", Fake));
        Assert.False(RepositoryChangeClassifier.IsNetworkPath(@"C:\repo", Fake));
        Assert.False(RepositoryChangeClassifier.IsNetworkPath(@"C:\repo"));
    }

    [Fact]
    public void A_layout_with_any_network_root_needs_polling()
    {
        var onShare = Normal with
        {
            WorkTree = @"\\server\share\repo",
            GitDir = @"\\server\share\repo\.git",
            CommonDir = @"\\server\share\repo\.git",
        };

        Assert.True(RepositoryChangeClassifier.RequiresPolling(onShare));
        Assert.False(RepositoryChangeClassifier.RequiresPolling(Normal));
    }

    private static readonly string[] Backups = ["refs/sourced/backups/"];

    [Theory]
    [InlineData(@"C:\repo\.git\refs\sourced\backups\1", RepositoryChangeKind.PrivateRefs)]
    [InlineData(@"C:\repo\.git\refs\sourced\backups", RepositoryChangeKind.PrivateRefs)]
    [InlineData(@"C:\repo\.git\refs\sourced", RepositoryChangeKind.PrivateRefs)]
    [InlineData(@"C:\repo\.git\logs\refs\sourced\backups\1", RepositoryChangeKind.PrivateRefs)]
    [InlineData(@"C:\repo\.git\refs\sourced\backups\1.lock", RepositoryChangeKind.None)]
    [InlineData(@"C:\repo\.git\refs", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\refs\sourced\other", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\packed-refs", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\repo\.git\logs\HEAD", RepositoryChangeKind.Refs)]
    public void Private_ref_paths_are_reported_apart(string path, RepositoryChangeKind expected)
    {
        Assert.Equal(expected, RepositoryChangeClassifier.Classify(Normal, path, Backups));
    }

    [Fact]
    public void Private_ref_seen_from_a_linked_worktree_is_reported_apart_and_needs_a_prefix()
    {
        Assert.Equal(
            RepositoryChangeKind.PrivateRefs,
            RepositoryChangeClassifier.Classify(Linked, @"C:\repo\.git\refs\sourced\backups\1", Backups)
        );
        Assert.Equal(
            RepositoryChangeKind.Refs,
            RepositoryChangeClassifier.Classify(Normal, @"C:\repo\.git\refs\sourced\backups\1")
        );
    }

    [Fact]
    public void A_repository_at_the_drive_root_classifies_its_work_tree()
    {
        var root = new RepositoryLayout(@"C:\", @"C:\.git", @"C:\.git", false, false, false, ObjectFormat.Sha1, RefStorage.Files);

        Assert.Equal(RepositoryChangeKind.WorkingTree, RepositoryChangeClassifier.Classify(root, @"C:\a.txt"));
    }

    [Theory]
    [InlineData(@"C:\dir\b.txt", RepositoryChangeKind.WorkingTree)]
    [InlineData(@"C:\.git\HEAD", RepositoryChangeKind.Head)]
    [InlineData(@"C:\.git\index", RepositoryChangeKind.Index)]
    [InlineData(@"C:\.git\refs\heads\main", RepositoryChangeKind.Refs)]
    [InlineData(@"C:\.git\objects\ab\cdef", RepositoryChangeKind.Objects)]
    public void A_repository_at_the_drive_root_classifies_paths_beneath_it(string path, RepositoryChangeKind expected)
    {
        var root = new RepositoryLayout(@"C:\", @"C:\.git", @"C:\.git", false, false, false, ObjectFormat.Sha1, RefStorage.Files);

        Assert.Equal(expected, RepositoryChangeClassifier.Classify(root, path));
    }

    [Fact]
    public void Watch_roots_keep_the_separators_of_the_layout_they_were_built_from()
    {
        var ordinary = new RepositoryLayout(
            "/home/u/repo",
            "/home/u/repo/.git",
            "/home/u/repo/.git",
            IsBare: false,
            IsLinkedWorktree: false,
            IsSubmodule: false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );
        var linked = new RepositoryLayout(
            "/home/u/wt",
            "/home/u/repo/.git/worktrees/wt",
            "/home/u/repo/.git",
            IsBare: false,
            IsLinkedWorktree: true,
            IsSubmodule: false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );

        Assert.Equal(
            new[] { "/home/u/repo", "/home/u/repo/.git" },
            RepositoryChangeClassifier.WatchRoots(ordinary).Select(root => root.Path)
        );
        Assert.Equal(
            new[] { "/home/u/wt", "/home/u/repo/.git" },
            RepositoryChangeClassifier.WatchRoots(linked).Select(root => root.Path)
        );
    }
}
