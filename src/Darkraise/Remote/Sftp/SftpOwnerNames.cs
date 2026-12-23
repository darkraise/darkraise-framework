using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>The names that a server knows for the numbers of users and groups.</summary>
/// <remarks>
/// The names are untrusted text and may hold control characters: escape them with <see cref="RemoteText"/> before they are shown
/// or logged.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SftpOwnerNames
{
    /// <summary>The names of users by their number. A number that has no name on the server is not in it.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyDictionary<uint, string> Users
    {
        get;
        init => field = Copy(value, nameof(Users));
    } = ReadOnlyDictionary<uint, string>.Empty;

    /// <summary>The names of groups by their number. A number that has no name on the server is not in it.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyDictionary<uint, string> Groups
    {
        get;
        init => field = Copy(value, nameof(Groups));
    } = ReadOnlyDictionary<uint, string>.Empty;

    private static ReadOnlyDictionary<uint, string> Copy(IReadOnlyDictionary<uint, string> names, string property)
    {
        ArgumentNullException.ThrowIfNull(names, property);
        return new ReadOnlyDictionary<uint, string>(new Dictionary<uint, string>(names));
    }
}
