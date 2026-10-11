namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// A parsed profile together with the identity a document persists for it.
/// </summary>
/// <param name="ContentSha256">
/// A hex SHA-256 over the profile file's BYTES, and deliberately not
/// <see cref="CameraProfileInfo.ContentHash"/>. The store's index key hashes path, length and
/// last-write time so a scan of several thousand profiles need not read them all; that is sound as a
/// cache key and unusable as a persisted one, because it changes when the file is merely touched and
/// differs between two machines holding the same profile. A document carrying it would report its
/// profile missing after either -- a failure indistinguishable from the profile genuinely being gone.
/// </param>
/// <param name="ByteLength">
/// The profile file's length. Persisted beside the hash and handed back to <see cref="ICameraProfileResolver.Resolve"/>
/// on reopen, where it rules out all but a handful of candidates without reading any of them.
/// </param>
/// <param name="Profile">The resolved profile.</param>
public sealed record CameraProfileSelection(DcpProfile Profile, string ContentSha256, long ByteLength);

/// <summary>
/// Finds the profile a document names. Separate from <see cref="CameraProfileStore"/> so the develop
/// pipeline depends on the question rather than on the directory walk that answers it.
/// </summary>
public interface ICameraProfileResolver
{
    /// <summary>
    /// The profile whose bytes hash to <paramref name="contentSha256"/>, or null when this machine
    /// holds no such profile -- the ordinary answer for a document developed elsewhere, and the one
    /// that makes a document fall back to the camera's own matrix.
    /// </summary>
    /// <param name="byteLength">
    /// The profile file's length as the document recorded it, which BOUNDS the search: a hash can only
    /// be answered by hashing candidates, and a file of another length cannot be the one wanted. Null
    /// for a document that never recorded one, which is correct but costs a full pass over the index.
    /// </param>
    /// <param name="make">
    /// The body the document was shot with, where the caller knows it. An identity is resolved by
    /// hash alone, so this only ORDERS the search. Null is honest and merely slower -- and it is what
    /// the .dfp reader passes, so it can never be the thing that bounds the cost. A null pair is also
    /// what lets <see cref="CameraProfileStore"/> search a long same-length bucket on the thread pool
    /// rather than one candidate at a time (Task 9): with no camera to order by, there is no
    /// try-the-likely-one-first sequence a parallel search could disturb.
    /// </param>
    /// <param name="contentSha256">The hash of the profile file's bytes.</param>
    /// <param name="model">The camera model, ordering the search like <paramref name="make"/>.</param>
    CameraProfileSelection? Resolve(string contentSha256, long? byteLength, string? make, string? model);
}
