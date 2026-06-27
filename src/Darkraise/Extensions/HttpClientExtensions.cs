using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Darkraise.Extensions;

public static class HttpClientExtensions
{
    [RequiresUnreferencedCode(
        "Reading JSON uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Reading JSON uses reflection over arbitrary types which requires runtime code generation.")]
    public static async Task<TResponse?> GetAsync<TResponse>(
        this HttpClient httpClient,
        string requestUri,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        return await httpClient.GetFromJsonAsync<TResponse>(
            requestUri,
            options ?? Constants.DefaultSerializerOptions,
            cancellationToken
        );
    }

    [RequiresUnreferencedCode(
        "Reading JSON uses reflection over arbitrary types; supply a source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode("Reading JSON uses reflection over arbitrary types which requires runtime code generation.")]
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

    [RequiresUnreferencedCode(
        "Serializing the payload and reading JSON use reflection over arbitrary types; supply source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Serializing the payload and reading JSON use reflection over arbitrary types which requires runtime code generation."
    )]
    public static async Task<TResponse?> PostAsync<TRequest, TResponse>(
        this HttpClient httpClient,
        string requestUri,
        TRequest payload,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default
    )
        where TResponse : class
    {
        var resolvedOptions = options ?? Constants.DefaultSerializerOptions;
        using var response = await httpClient.PostAsJsonAsync(requestUri, payload, resolvedOptions, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TResponse>(resolvedOptions, cancellationToken);
    }

    [RequiresUnreferencedCode(
        "Serializing the payload and reading JSON use reflection over arbitrary types; supply source-generated JsonTypeInfo/JsonSerializerOptions for trimming/AOT."
    )]
    [RequiresDynamicCode(
        "Serializing the payload and reading JSON use reflection over arbitrary types which requires runtime code generation."
    )]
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
