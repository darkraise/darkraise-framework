namespace Darkraise.Web.Networking;

/// <summary>
/// A host that asked for https alone, as a host program saves it in the user's profile
/// (<see cref="HttpPageNetwork.ExportStrictHosts"/>).
/// </summary>
/// <param name="Host">The host, as <see cref="WebOrigin.Host"/> gives it and without a dot at its end.</param>
/// <param name="Ends">When its word ends.</param>
/// <param name="HasSubdomains">Whether it spoke for the hosts under it too.</param>
public sealed record StrictHost(string Host, DateTimeOffset Ends, bool HasSubdomains);
