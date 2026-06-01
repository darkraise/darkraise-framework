namespace Darkraise.Net.Http.Auth;

public sealed class ApiKeyAuthenticator(string parameterName, string apiKey, ApiKeyLocation location = ApiKeyLocation.Header)
    : IAuthenticator
{
    public ValueTask AuthenticateAsync(HttpRequestMessage request)
    {
        if (location == ApiKeyLocation.Header)
        {
            request.Headers.TryAddWithoutValidation(parameterName, apiKey);
        }
        else
        {
            // For QueryString, the RestClient will handle this by reading QueryApiKey properties
            // Store them so the client can append to the URL
            request.Options.Set(new HttpRequestOptionsKey<string>("ApiKeyParam"), parameterName);
            request.Options.Set(new HttpRequestOptionsKey<string>("ApiKeyValue"), apiKey);
        }
        return ValueTask.CompletedTask;
    }
}
