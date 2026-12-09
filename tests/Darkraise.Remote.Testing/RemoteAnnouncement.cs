namespace Darkraise.Remote.Testing;

/// <summary>
/// What the environment says about SSH test servers: whether any was announced, the usable ones (each id once), and
/// what is wrong with the announcement.
/// </summary>
public sealed record RemoteAnnouncement(bool Announced, IReadOnlyList<RemoteServer> Servers, IReadOnlyList<string> Problems);
