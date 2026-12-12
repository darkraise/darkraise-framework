using System.Collections.ObjectModel;

namespace Darkraise.Data.Testing;

/// <summary>One database server of a servers file.</summary>
public sealed record DatabaseServer(
    string Id,
    string Provider,
    string Version,
    string Host,
    int Port,
    string User,
    string Password,
    string Database
)
{
    /// <summary>No roles: the value of <see cref="Roles"/> for a server whose entry announces none.</summary>
    public static readonly IReadOnlyDictionary<string, DatabaseRole> NoRoles = ReadOnlyDictionary<string, DatabaseRole>.Empty;

    /// <summary>The absolute path of the PEM file of the CA that signed the server's certificate, or null.</summary>
    public string? Ca { get; init; }

    /// <summary>The absolute path of the PEM file of the server's own certificate, or null.</summary>
    public string? Certificate { get; init; }

    /// <summary>True when the server is reached with the runner's integrated (Windows) login instead of a password.</summary>
    public bool Integrated { get; init; }

    /// <summary>The extra login roles of the server by key (<c>scram</c>, <c>password</c>, <c>md5</c>, <c>scram_nfkc</c>).</summary>
    public IReadOnlyDictionary<string, DatabaseRole> Roles { get; init; } = NoRoles;
}

/// <summary>A login role of a test server and its password.</summary>
public sealed record DatabaseRole(string User, string Password);
