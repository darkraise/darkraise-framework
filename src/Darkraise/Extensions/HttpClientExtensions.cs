using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Darkraise.Serialization;

namespace Darkraise.Extensions;

public static class HttpClientExtensions
{
    public static async Task<TResponse?> GetAsync<TResponse>(
        this HttpClient httpClient,
        string requestUri,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        var resolved = JsonResolution.Create(options ?? Constants.DefaultSerializerOptions, null);
        return await httpClient.GetFromJsonAsync(requestUri, JsonResolution.For<TResponse>(resolved), cancellationToken);
    }

    public static async Task<TResponse?> GetAsync<TResponse>(
        this HttpClient httpClient,
        string requestUri,
        IDictionary<string, string> queryParams,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        var queryString = queryParams.ToQueryString();

        return await GetAsync<TResponse>(httpClient, $"{requestUri}?{queryString}", options, cancellationToken);
    }

    public static async Task<TResponse?> PostAsync<TRequest, TResponse>(
        this HttpClient httpClient,
        string requestUri,
        TRequest payload,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        var resolved = JsonResolution.Create(options ?? Constants.DefaultSerializerOptions, null);
        using var response = await httpClient.PostAsJsonAsync(
            requestUri,
            payload,
            JsonResolution.For<TRequest>(resolved),
            cancellationToken
        );
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(JsonResolution.For<TResponse>(resolved), cancellationToken);
    }

    public static async Task<TResponse?> PostAsync<TRequest, TResponse>(
        this HttpClient httpClient,
        string requestUri,
        TRequest payload,
        IDictionary<string, string> queryParams,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        var queryString = queryParams.ToQueryString();

        return await PostAsync<TRequest, TResponse>(
            httpClient,
            $"{requestUri}?{queryString}",
            payload,
            options,
            cancellationToken
        );
    }
}
