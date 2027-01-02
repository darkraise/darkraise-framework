namespace Darkraise.Web.Networking;

/// <summary>Sends the requests of a page that say which addresses a redirect may lead to.</summary>
internal static class HeldRequests
{
    /// <summary>Sends a request and refuses an answer from where it may not go, whatever the network of a host does.</summary>
    public static async Task<NetworkResponse> SendHeldAsync(
        this IPageNetwork network,
        NetworkRequest request,
        CancellationToken cancellationToken
    )
    {
        NetworkResponse response = await network.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (
            request.MayRedirectTo is not { } allows
            || response.Failure != NetworkFailure.None
            || response.Address == request.Address
            || allows(response.Address)
        )
            return response;
        response.Dispose();
        return NetworkResponse.Failed(
            request.Address,
            NetworkFailure.RefusedRedirect,
            "The server sends the request on to an address that the page does not allow."
        );
    }
}
