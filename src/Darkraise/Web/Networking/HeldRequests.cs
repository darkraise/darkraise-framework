using Darkraise.Web.Bindings;

namespace Darkraise.Web.Networking;

/// <summary>Sends the requests of a page that say which addresses a redirect may lead to.</summary>
internal static class HeldRequests
{
    public const string Refusal = "The server sends the request on to an address that the page does not allow.";

    /// <summary>Sends a request and refuses an answer from where it may not go, whatever the network of a host does.</summary>
    public static async Task<NetworkResponse> SendHeldAsync(
        this IPageNetwork network,
        NetworkRequest request,
        CancellationToken cancellationToken
    )
    {
        NetworkResponse response = await network.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (
            response.Failure != NetworkFailure.None
            || response.Address == request.Address
            || !IsInsecure(request, response.Address) && request.MayRedirectTo?.Invoke(response.Address) != false
        )
            return response;
        response.Dispose();
        return NetworkResponse.Failed(request.Address, NetworkFailure.RefusedRedirect, Refusal);
    }

    // The page's policies were asked about the address that should have been asked for in place of this one.
    private static bool IsInsecure(NetworkRequest request, string address) =>
        request.Upgraded is { } upgraded && WebAddress.Parse(address, null) is { } asked && upgraded(asked) != asked;
}
