using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

/// <summary>
/// Secrets that are kept between two runs of an application, passwords and passphrases say, each under a name that the
/// application chooses.
/// </summary>
/// <remarks>
/// <para>
/// No part of the module calls a store. It is for the application, which hands what it reads to the callbacks that ask for a
/// secret, and which decides when to keep one: after a login that worked, with the user's word.
/// </para>
/// <para>
/// A name has 1 to 512 characters, enough for a user, a host of 255 bytes and a port, and none of them is a control character,
/// <c>*</c> or <c>?</c>. A user name may hold these, so it is escaped before it becomes part of one, with
/// <see cref="Uri.EscapeDataString(string)"/> say. That makes it up to nine times as long, and a name that has become
/// too long is an <see cref="ArgumentException"/>, for which an application is ready. Two names that differ only in case are one
/// name. A name is no secret, and the system may show it to the user.
/// </para>
/// <para>
/// An entry may be gone at any time, for the user can remove it outside the application. So null from
/// <see cref="GetAsync"/> means that the application asks the user, and it is never a fault of the store: a store that cannot
/// be used throws a <see cref="RemoteException"/>, whose <see cref="RemoteException.IsTransient"/> is false.
/// </para>
/// <para>
/// The members may be called from any thread and at the same time. A cancelled call has changed nothing: the token counts until
/// the store has begun with the call, and what has begun runs to its end. Calls that are not awaited have no order: of two
/// <see cref="SetAsync"/> for one name the older may be the one that stays, so an application awaits the first before the second.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public interface IRemoteSecretStore
{
    /// <summary>Reads the secret of a name.</summary>
    /// <param name="name">The name of the entry.</param>
    /// <param name="cancellationToken">Cancels the call while it has not begun.</param>
    /// <returns>A secret of its own, which the caller disposes, or null when the name has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not one that a store takes.</exception>
    /// <exception cref="RemoteException">The store cannot be used.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Keeps a secret under a name, in place of the one that the name had. An empty secret is kept as one.</summary>
    /// <param name="name">The name of the entry.</param>
    /// <param name="secret">
    /// The secret, which the store copies. It stays the caller's, who keeps it until the task has ended and then disposes it.
    /// </param>
    /// <param name="cancellationToken">Cancels the call while it has not begun.</param>
    /// <returns>A task that completes when the secret is kept.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="secret"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is not one that a store takes, or <paramref name="secret"/> is longer than this store can keep,
    /// and the message names the limit.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// <paramref name="secret"/> was disposed before the store had copied it. The entry is what it was.
    /// </exception>
    /// <exception cref="RemoteException">The store cannot be used.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask SetAsync(string name, RemoteSecret secret, CancellationToken cancellationToken = default);

    /// <summary>Removes the entry of a name.</summary>
    /// <param name="name">The name of the entry.</param>
    /// <param name="cancellationToken">Cancels the call while it has not begun.</param>
    /// <returns>True when the entry was removed, false when there was none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not one that a store takes.</exception>
    /// <exception cref="RemoteException">The store cannot be used.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask<bool> RemoveAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Lists the names that have an entry. No secret is among what it returns.</summary>
    /// <param name="cancellationToken">Cancels the call while it has not begun.</param>
    /// <returns>The names in ordinal order, or an empty list when there is no entry.</returns>
    /// <exception cref="RemoteException">The store cannot be used.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    ValueTask<IReadOnlyList<string>> GetNamesAsync(CancellationToken cancellationToken = default);
}
