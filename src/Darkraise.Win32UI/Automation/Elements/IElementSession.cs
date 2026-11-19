using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Elements;

/// <summary>Names one element a session holds; meaningless to other sessions and after its thread is replaced.</summary>
public readonly record struct ElementHandle(long Id, long Generation);

public enum ElementLookupStatus
{
    Found,
    None,
    TimedOut,
}

public sealed record ElementInfo(ElementHandle Handle, string Role, string Name, string Path, AutoRect Rect, nint Window)
{
    /// <summary>False when the element is known to have no children, so a tree need not offer to expand it.</summary>
    public bool HasChildren { get; init; } = true;
}

public sealed record ElementLookupResult(ElementLookupStatus Status, ElementInfo? Element);

public sealed record ElementFindQuery(string? Role, string? Name, bool NameIsPattern, string? Path);

/// <summary>Reads elements on a thread of its own, so an application that does not answer never blocks the caller.</summary>
/// <remarks>A list call or <see cref="DescribeAsync"/> answers null when it timed out or its handle is stale.</remarks>
public interface IElementSession : IDisposable
{
    Task<ElementLookupResult> LookupAtAsync(AutoPoint point, TimeSpan? limit = null);

    /// <summary>
    /// The element's children; each one's <see cref="ElementInfo.Rect"/> is empty until <see cref="DescribeAsync"/> reads it.
    /// </summary>
    Task<IReadOnlyList<ElementInfo>?> ChildrenOfAsync(ElementHandle handle);

    Task<IReadOnlyList<ElementInfo>?> BranchToAsync(ElementHandle handle);

    Task<ElementInfo?> DescribeAsync(ElementHandle handle);

    Task<IReadOnlyList<ElementInfo>?> FindAllAsync(nint window, ElementFindQuery query, int limit);

    /// <summary>How many times a call ran past its limit and the session's thread was replaced.</summary>
    int Abandons { get; }

    /// <summary>The session's thread was replaced and every earlier handle is stale. Raised on a thread-pool thread.</summary>
    event Action? Replaced;
}

internal interface IElementBackend
{
    ElementInfo? At(AutoPoint point, ElementHandle handle);

    IReadOnlyList<ElementInfo> ChildrenOf(ElementHandle handle);

    /// <summary>Null when the handle's own element can no longer be read: it is gone.</summary>
    IReadOnlyList<ElementInfo>? BranchTo(ElementHandle handle);

    ElementInfo? Describe(ElementHandle handle);

    IReadOnlyList<ElementInfo> FindAll(nint window, ElementFindQuery query, int limit);

    /// <summary>Releases the element held for <paramref name="id"/>, if any.</summary>
    void Release(long id);

    void ReleaseAll();
}
