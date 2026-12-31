using System.Net;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Llm.Http;

// A provider without a network. Each request takes the next answer of the script; Sent has what was asked, and Times when, on the
// clock. One request too many fails the test.
internal sealed class ScriptedProvider : HttpMessageHandler
{
    private readonly Queue<Func<CancellationToken, Task<HttpResponseMessage>>> _script = new();
    private readonly SentRequests _sent = new();
    private readonly List<TimeSpan> _times = [];

    public ManualClock Clock { get; } = new();

    public IReadOnlyList<SentRequest> Sent => _sent.All;

    public IReadOnlyList<TimeSpan> Times => _times;

    // Headers as lines, such as "Retry-After: 3".
    public ScriptedProvider Answer(int status, string body, params string[] headers) =>
        Answer(status, new StringContent(body, null, "application/json"), headers);

    public ScriptedProvider Answer(int status, HttpContent content, params string[] headers) =>
        Then(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = content };
            foreach (var header in headers)
            {
                var colon = header.IndexOf(':', StringComparison.Ordinal);
                Assert.True(response.Headers.TryAddWithoutValidation(header[..colon], header[(colon + 1)..].Trim()));
            }
            return Task.FromResult(response);
        });

    public ScriptedProvider Stream(string body, int pieceBytes = int.MaxValue, params string[] headers) =>
        Answer(200, new StreamFixture(body, pieceBytes), headers);

    public ScriptedProvider Fail(HttpRequestError error, string message = "The script fails here.") =>
        Then(_ => throw new HttpRequestException(error, message));

    public ScriptedProvider FallSilent() =>
        Then(async cancellationToken =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The wait has no end.");
        });

    // Lets the clock run until the call has ended, a tenth of a second at a time.
    public async Task<T> RunAsync<T>(Task<T> call)
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!call.IsCompleted)
        {
            if (Clock.Armed > 0)
                Clock.Advance(TimeSpan.FromMilliseconds(100));
            else
                await Task.Delay(1, guard.Token);
        }
        return await call;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _times.Add(Clock.Elapsed);
        using var recorded = await _sent.Answer(HttpStatusCode.OK)(request, cancellationToken);
        if (!_script.TryDequeue(out var answer))
            throw new InvalidOperationException($"The script has no answer for request {Sent.Count}.");
        var response = await answer(cancellationToken);
        response.RequestMessage = request;
        return response;
    }

    private ScriptedProvider Then(Func<CancellationToken, Task<HttpResponseMessage>> answer)
    {
        _script.Enqueue(answer);
        return this;
    }
}
