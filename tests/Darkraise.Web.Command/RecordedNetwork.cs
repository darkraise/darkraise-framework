using System.Net;
using System.Text.Json;
using Darkraise.Web.Networking;

namespace Darkraise.Web.Command;

// The network of a page that tools/webview/sites.mjs recorded: the real one with its redirects, cookies in memory and rules
// between sites, over a transport that opens no connection. An address that is not in the recording has no server.
internal sealed class RecordedNetwork : IPageNetwork, IDisposable
{
    internal const string IndexName = "index.json";

    private readonly RecordedAnswers _answers;
    private readonly HttpPageNetwork _network;

    private RecordedNetwork(RecordedAnswers answers)
    {
        _answers = answers;
        _network = new HttpPageNetwork(
            new PageNetworkOptions { UseProxy = false },
            new PageNetworkSeams
            {
                Transport = () => answers,
                IsOnline = () => true,
                Time = answers.Recorded is { } recorded ? new TimeSince(recorded) : TimeProvider.System,
            }
        );
    }

    // When the page was recorded, if its index says so.
    internal DateTimeOffset? Recorded => _answers.Recorded;

    // The requests that had no answer, each once.
    internal IReadOnlyCollection<string> Missing => _answers.Missing;

    // Null when the folder has no index that can be read.
    internal static RecordedNetwork? Open(string folder)
    {
        try
        {
            return new RecordedNetwork(RecordedAnswers.Read(folder));
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or KeyNotFoundException
                        or InvalidOperationException
                        or FormatException
            )
        {
            return null;
        }
    }

    // The answer is there when this returns, so that a page runs on one thread and the same way each time.
    public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
    {
        Task<NetworkResponse> answer = _network.SendAsync(request, cancellationToken);
        Task.WhenAny(answer).GetAwaiter().GetResult();
        return answer;
    }

    public string GetScriptCookies(string address, NetworkInitiator page) => _network.GetScriptCookies(address, page);

    public void SetScriptCookie(string address, NetworkInitiator page, string cookie) =>
        _network.SetScriptCookie(address, page, cookie);

    public void Dispose()
    {
        _network.Dispose();
        _answers.Dispose();
    }

    private sealed class TimeSince(DateTimeOffset start) : TimeProvider
    {
        private readonly TimeSpan _before = start - DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _before;
    }

    private sealed record Answer(int Status, string StatusText, (string Name, string Value)[] Headers, string? Body);

    private sealed class RecordedAnswers(string folder) : HttpMessageHandler
    {
        // By method and address, in the order in which they came; the last one is given again and again.
        private readonly Dictionary<string, Queue<Answer>> _answers = new(StringComparer.Ordinal);
        private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

        internal DateTimeOffset? Recorded { get; private init; }

        internal IReadOnlyCollection<string> Missing
        {
            get
            {
                lock (_answers)
                    return [.. _missing];
            }
        }

        internal static RecordedAnswers Read(string folder)
        {
            using JsonDocument index = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, IndexName)));
            var answers = new RecordedAnswers(folder)
            {
                Recorded = index.RootElement.TryGetProperty("recorded", out JsonElement time) ? time.GetDateTimeOffset() : null,
            };
            foreach (JsonElement item in index.RootElement.GetProperty("answers").EnumerateArray())
            {
                string key = $"{item.GetProperty("method").GetString()} {item.GetProperty("url").GetString()}";
                if (!answers._answers.TryGetValue(key, out Queue<Answer>? queue))
                    answers._answers[key] = queue = [];
                queue.Enqueue(
                    new Answer(
                        item.GetProperty("status").GetInt32(),
                        item.GetProperty("statusText").GetString() ?? "",
                        [
                            .. item.GetProperty("headers")
                                .EnumerateArray()
                                .Select(header => (header[0].GetString() ?? "", header[1].GetString() ?? "")),
                        ],
                        // The name alone: a recording leads to no file outside its folder.
                        Path.GetFileName(item.GetProperty("body").GetString())
                    )
                );
            }
            return answers;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string key = $"{request.Method} {request.RequestUri!.OriginalString.Split('#')[0]}";
            Answer? answer = null;
            lock (_answers)
                if (_answers.TryGetValue(key, out Queue<Answer>? queue))
                    answer = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
                else if (request.Method != HttpMethod.Options)
                    _missing.Add(key);
            if (answer is null && request.Method == HttpMethod.Options)
                return Task.FromResult(Agreement(request));
            if (answer is null)
                throw new HttpRequestException(HttpRequestError.ConnectionError, "The recording has no answer for this address.");
            var response = new HttpResponseMessage((HttpStatusCode)answer.Status)
            {
                ReasonPhrase = answer.StatusText,
                Content = new ByteArrayContent(
                    string.IsNullOrEmpty(answer.Body) ? [] : File.ReadAllBytes(Path.Combine(folder, "bodies", answer.Body))
                ),
            };
            foreach ((string name, string value) in answer.Headers)
                if (!response.Headers.TryAddWithoutValidation(name, value))
                    response.Content.Headers.TryAddWithoutValidation(name, value);
            return Task.FromResult(response);
        }

        // The question before a request of another site is not in a recording: the request that followed says what the answer was.
        private static HttpResponseMessage Agreement(HttpRequestMessage request)
        {
            var response = new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent([]) };
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Origin", Asked("Origin"));
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Credentials", "true");
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Methods", Asked("Access-Control-Request-Method"));
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Headers", Asked("Access-Control-Request-Headers"));
            return response;

            string Asked(string name) => request.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : "";
        }
    }
}
