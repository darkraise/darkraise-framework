using System.Net;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

internal sealed class ScriptedHandler(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] steps)
    : HttpMessageHandler
{
    private readonly Lock _gate = new();
    private readonly List<HttpMethod> _methods = [];
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public IReadOnlyList<HttpMethod> Methods
    {
        get
        {
            lock (_gate)
                return [.. _methods];
        }
    }

    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond(
        HttpStatusCode status,
        HttpContent? content = null
    ) => (_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = content ?? new ByteArrayContent([]) });

    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Fail(HttpRequestError error) =>
        (_, _) => throw new HttpRequestException(error, "scripted failure");

    public static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Stall() =>
        async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            throw new OperationCanceledException(cancellationToken);
        };

    public static RestClient Client(ScriptedHandler handler, Action<RestClientOptions>? configure = null)
    {
        var options = new RestClientOptions { BaseUrl = new Uri("http://stub.test/") };
        configure?.Invoke(options);
        return new RestClient(options, TimeProvider.System, handler);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        lock (_gate)
            _methods.Add(request.Method);

        if (call > steps.Length)
            throw new InvalidOperationException($"ScriptedHandler: no step for call {call}");

        var response = await steps[call - 1](request, cancellationToken).ConfigureAwait(false);
        response.RequestMessage ??= request;
        return response;
    }
}
