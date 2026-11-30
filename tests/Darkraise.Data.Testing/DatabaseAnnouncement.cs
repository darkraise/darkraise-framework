namespace Darkraise.Data.Testing;

/// <summary>
/// What the environment says about database servers: whether any was announced, the usable ones, and what is wrong
/// with the announcement.
/// </summary>
public sealed record DatabaseAnnouncement(bool Announced, IReadOnlyList<DatabaseServer> Servers, IReadOnlyList<string> Problems);
