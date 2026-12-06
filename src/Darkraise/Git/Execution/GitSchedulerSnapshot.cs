namespace Darkraise.Git.Execution;

public sealed record GitSchedulerEntry(
    string OperationId,
    IReadOnlyList<string> Arguments,
    string Repository,
    GitPriority Priority,
    DateTimeOffset Since
);

public sealed record GitSchedulerSnapshot(IReadOnlyList<GitSchedulerEntry> Holders, IReadOnlyList<GitSchedulerEntry> Waiters);

// Carries a command label, never a run's arguments: they can hold URLs with credentials.
public sealed record GitSchedulerRun(
    string OperationId,
    string Command,
    string Repository,
    GitPriority Priority,
    DateTimeOffset Since
);

public sealed record GitSchedulerWait(GitSchedulerRun Waiter, IReadOnlyList<GitSchedulerRun> Holders);
