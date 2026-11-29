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
);
