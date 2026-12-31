using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Darkraise.Llm.Http;

/// <summary>Makes an <see cref="LlmError"/> of what a provider says went wrong, and keeps the API key out of every error.</summary>
/// <param name="apiKey">The key; empty for none.</param>
internal sealed class ErrorReader(string apiKey)
{
    /// <summary>The most of an error body that is kept.</summary>
    internal const int MaxBodyBytes = 64 * 1024;

    private const string Redacted = "[REDACTED]";
    private const string ImagePrefix = "image_";
    private const int EscapedCharLength = 6;
    private const int MaxRequestIdLength = 200;

    // Fewer characters of the key are no secret, and words can end with them.
    private const int MinKeyStartLength = 4;

    // Ollama gives no code: its errors are nothing but a text.
    private static readonly string[] ContextTexts =
    [
        "longer than the context length",
        "exceeds the context length",
        "exceeds maximum context length",
    ];

    private static readonly FrozenDictionary<string, LlmErrorKind> Kinds = new Dictionary<string, LlmErrorKind>
    {
        ["billing_error"] = LlmErrorKind.Billing,
        ["enforced_spend_limit_reached"] = LlmErrorKind.Billing,
        ["contract_spend_limit_reached"] = LlmErrorKind.Billing,
        ["insufficient_quota"] = LlmErrorKind.Billing,
        ["billing_not_active"] = LlmErrorKind.Billing,
        ["credit_balance_exhausted"] = LlmErrorKind.Billing,
        ["payment_required"] = LlmErrorKind.Billing,
        ["quota_exceeded"] = LlmErrorKind.Billing,

        ["rate_limit_error"] = LlmErrorKind.RateLimited,
        ["rate_limit_exceeded"] = LlmErrorKind.RateLimited,
        ["slow_down"] = LlmErrorKind.RateLimited,
        ["too_many_requests"] = LlmErrorKind.RateLimited,

        ["overloaded_error"] = LlmErrorKind.Overloaded,
        ["server_is_overloaded"] = LlmErrorKind.Overloaded,
        ["flex_unavailable"] = LlmErrorKind.Overloaded,
        ["service_unavailable"] = LlmErrorKind.Overloaded,
        ["provider_overloaded"] = LlmErrorKind.Overloaded,
        ["provider_unavailable"] = LlmErrorKind.Overloaded,
        ["unavailable_error"] = LlmErrorKind.Overloaded,

        ["context_length_exceeded"] = LlmErrorKind.ContextTooLong,
        ["exceed_context_size_error"] = LlmErrorKind.ContextTooLong,
        ["request_too_large"] = LlmErrorKind.ContextTooLong,

        ["safety"] = LlmErrorKind.Refused,
        ["recitation"] = LlmErrorKind.Refused,
        ["language"] = LlmErrorKind.Refused,
        ["prohibited_content"] = LlmErrorKind.Refused,
        ["spii"] = LlmErrorKind.Refused,
        ["blocklist"] = LlmErrorKind.Refused,
        ["jailbreak"] = LlmErrorKind.Refused,
        ["content_blocked"] = LlmErrorKind.Refused,
        ["image_other"] = LlmErrorKind.Refused,
        ["misalignment_policy_violation"] = LlmErrorKind.Refused,
        ["bio_policy"] = LlmErrorKind.Refused,
        ["image_content_policy_violation"] = LlmErrorKind.Refused,

        ["authentication_error"] = LlmErrorKind.Authentication,
        ["authentication"] = LlmErrorKind.Authentication,
        ["API_KEY_INVALID"] = LlmErrorKind.Authentication,

        ["permission_error"] = LlmErrorKind.PermissionDenied,
        ["permission_denied"] = LlmErrorKind.PermissionDenied,
        ["authorization_check_inconclusive"] = LlmErrorKind.PermissionDenied,

        ["not_found_error"] = LlmErrorKind.NotFound,
        ["model_not_found"] = LlmErrorKind.NotFound,
        ["not_found"] = LlmErrorKind.NotFound,

        ["api_error"] = LlmErrorKind.ServerError,
        ["timeout_error"] = LlmErrorKind.ServerError,
        ["conflict_error"] = LlmErrorKind.ServerError,
        ["server_error"] = LlmErrorKind.ServerError,
        ["server"] = LlmErrorKind.ServerError,
        ["vector_store_timeout"] = LlmErrorKind.ServerError,
        ["deadline_exceeded"] = LlmErrorKind.ServerError,
        ["gateway_timeout"] = LlmErrorKind.ServerError,

        ["malformed_function_call"] = LlmErrorKind.InvalidOutput,
        ["malformed_tool_call"] = LlmErrorKind.InvalidOutput,
        ["unexpected_tool_call"] = LlmErrorKind.InvalidOutput,
        ["too_many_tool_calls"] = LlmErrorKind.InvalidOutput,
        ["no_image"] = LlmErrorKind.InvalidOutput,

        ["cancelled"] = LlmErrorKind.Interrupted,

        ["already_exists"] = LlmErrorKind.InvalidRequest,
        ["aborted"] = LlmErrorKind.InvalidRequest,
        ["unimplemented"] = LlmErrorKind.InvalidRequest,
        ["not_supported_error"] = LlmErrorKind.InvalidRequest,
        ["failed_precondition"] = LlmErrorKind.InvalidRequest,
        ["parameter_unknown"] = LlmErrorKind.InvalidRequest,
        ["out_of_range"] = LlmErrorKind.InvalidRequest,
        ["missing_thought_signature"] = LlmErrorKind.InvalidRequest,
        ["data_residency_mismatch"] = LlmErrorKind.InvalidRequest,
        ["image_too_large"] = LlmErrorKind.InvalidRequest,
        ["image_dimensions_too_large"] = LlmErrorKind.InvalidRequest,
        ["image_too_small"] = LlmErrorKind.InvalidRequest,
        ["image_parse_error"] = LlmErrorKind.InvalidRequest,
        ["image_file_too_large"] = LlmErrorKind.InvalidRequest,
        ["image_file_not_found"] = LlmErrorKind.InvalidRequest,
        ["unsupported_image_media_type"] = LlmErrorKind.InvalidRequest,
        ["empty_image_file"] = LlmErrorKind.InvalidRequest,
        ["failed_to_download_image"] = LlmErrorKind.InvalidRequest,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly Lazy<Regex?> _key = new(() => apiKey.Length == 0 ? null : KeyPattern(apiKey));

    /// <summary>How much of a body to read, so that a key which passes the end of what is kept is still found whole.</summary>
    internal int BytesToRead => MaxBodyBytes + EscapedCharLength * apiKey.Length;

    /// <summary>Reads the body of an answer whose status is an error.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="body">Its first <see cref="BytesToRead"/> bytes.</param>
    /// <returns>The error, without the key.</returns>
    internal LlmError Read(int status, ReadOnlySpan<byte> body)
    {
        try
        {
            return Read(JsonText.Parse(body), status);
        }
        catch (JsonException)
        {
            var error = new LlmError(KindOf(status) ?? LlmErrorKind.InvalidResponse, MessageFor(status))
            {
                StatusCode = status,
                Body = body.IsEmpty ? null : Encoding.UTF8.GetString(body),
            };
            return Redact(error);
        }
    }

    /// <summary>Reads an error that came as JSON: a whole body, an event of a stream or the error object itself.</summary>
    /// <param name="answer">The JSON, from <see cref="JsonText"/>.</param>
    /// <param name="status">The HTTP status, or null when nothing more than a success is known of it.</param>
    /// <returns>The error, without the key.</returns>
    internal LlmError Read(JsonElement answer, int? status = null)
    {
        var member = JsonText.Member(answer, "error");
        var source = member is { ValueKind: JsonValueKind.Object } inner ? inner : answer;
        var text = member is { ValueKind: JsonValueKind.String } plain ? plain.GetString() : null;

        if (status is null or < 300)
            status = JsonText.Long(source, "code") is >= 400 and <= 599 and var code ? (int)code : null;

        string[] codes = [.. CodesOf(source)];
        return Redact(
            new LlmError(KindOf(source, codes, text, status), text ?? MessageOf(source) ?? MessageFor(status))
            {
                StatusCode = status,
                Code = codes.FirstOrDefault(),
                RequestId = JsonText.String(answer, "request_id"),
                RetryAfter = WaitOf(source),
                Body = answer.ValueKind == JsonValueKind.Undefined ? null : answer.GetRawText(),
            }
        );
    }

    /// <summary>Whether a provider that answered with a success tells of an error all the same.</summary>
    internal static bool HasError(JsonElement answer) => JsonText.Member(answer, "error") is not null;

    /// <summary>Whether a text that the provider sent can be the id of a request: something short that stays on one line of a log.</summary>
    internal static bool IsRequestId([NotNullWhen(true)] string? text) =>
        text is { Length: > 0 and <= MaxRequestIdLength } && !text.Any(char.IsControl);

    /// <summary>Replaces the key in every text of an error, and cuts the texts to their limit.</summary>
    internal LlmError Redact(LlmError error) =>
        error with
        {
            Message = Clean(error.Message)!,
            Code = Clean(error.Code),
            RequestId = IsRequestId(error.RequestId) ? Redact(error.RequestId) : null,
            Body = Clean(error.Body),
        };

    /// <summary>Replaces the key in a text, also where the text is JSON that writes some of its characters as escapes.</summary>
    internal string? Redact(string? text) => text is null || _key.Value is not { } key ? text : key.Replace(text, Redacted);

    private static Regex KeyPattern(string key)
    {
        var pattern = new StringBuilder();
        foreach (var character in key)
            pattern.Append(
                CultureInfo.InvariantCulture,
                $@"(?:\\?{Regex.Escape(character.ToString())}|\\u(?i:{(int)character:x4}))"
            );
        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
    }

    private string? Clean(string? text) => Cut(WithoutKeyStart(Redact(Cut(text, BytesToRead))), MaxBodyBytes);

    // The text can end inside the key: where the provider broke off, or where no more of it was read.
    private string? WithoutKeyStart(string? text)
    {
        if (text is null)
            return null;
        for (var start = Math.Max(0, text.Length - EscapedCharLength * apiKey.Length); start < text.Length; start++)
        {
            if (IsKeyStart(text.AsSpan(start)))
                return text[..start];
        }
        return text;
    }

    private bool IsKeyStart(ReadOnlySpan<char> rest)
    {
        for (var i = 0; i < apiKey.Length; i++)
        {
            var isEscape = rest is ['\\', 'u', ..];
            // Also in the middle of an escape.
            if (rest is [] or ['\\'] || (isEscape && rest.Length < EscapedCharLength))
                return i >= MinKeyStartLength;
            if (isEscape)
            {
                if (
                    !int.TryParse(rest[2..EscapedCharLength], NumberStyles.AllowHexSpecifier, null, out var code)
                    || code != apiKey[i]
                )
                    return false;
                rest = rest[EscapedCharLength..];
                continue;
            }
            if (rest.Length > 1 && rest[0] == '\\' && rest[1] == apiKey[i])
                rest = rest[1..];
            if (rest[0] != apiKey[i])
                return false;
            rest = rest[1..];
        }
        return false;
    }

    private static string? Cut(string? text, int length)
    {
        if (text is null || text.Length <= length)
            return text;
        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    // Google's form: a number of seconds with an s behind it.
    private static TimeSpan? WaitOf(JsonElement source)
    {
        if (JsonText.Member(source, "details", JsonValueKind.Array) is not { } details)
            return null;
        foreach (var detail in details.EnumerateArray())
        {
            if (
                JsonText.String(detail, "retryDelay") is { } delay
                && delay.EndsWith('s')
                && decimal.TryParse(
                    delay.AsSpan(..^1),
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out var seconds
                )
                && seconds < TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond
            )
                return TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
        }
        return null;
    }

    // From the finest to the coarsest.
    private static IEnumerable<string> CodesOf(JsonElement source)
    {
        if (JsonText.Member(source, "details") is { } details)
        {
            if (JsonText.String(details, "error_code") is { Length: > 0 } fine)
                yield return fine;
            if (details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    if (JsonText.String(detail, "reason") is { Length: > 0 } reason)
                        yield return reason;
                }
            }
        }
        if (
            JsonText.Member(source, "metadata") is { } metadata
            && JsonText.String(metadata, "error_type") is { Length: > 0 } stable
        )
            yield return stable;
        if (JsonText.String(source, "code") is { Length: > 0 } code)
            yield return code;
        // In an event that is the error itself, the type only says that it is one.
        if (JsonText.String(source, "type") is { Length: > 0 } type && type != "error")
            yield return type;
    }

    private static LlmErrorKind KindOf(JsonElement source, string[] codes, string? text, int? status)
    {
        if (JsonText.Member(source, "failed_generation") is not null)
            return LlmErrorKind.InvalidOutput;
        if (text is not null && ContextTexts.Any(known => text.Contains(known, StringComparison.Ordinal)))
            return LlmErrorKind.ContextTooLong;

        foreach (var code in codes)
        {
            if (KindOf(code) is { } kind)
                return kind;
        }
        if (status is { } known && KindOf(known) is { } byStatus)
            return byStatus;

        // The provider had taken the request, so what went wrong afterwards is its own failure, unless it says otherwise.
        return codes.Any(code => code.StartsWith("invalid_", StringComparison.Ordinal))
            ? LlmErrorKind.InvalidRequest
            : LlmErrorKind.ServerError;
    }

    private static LlmErrorKind? KindOf(string code)
    {
        if (Kinds.TryGetValue(code, out var kind))
            return kind;
        if (
            code.EndsWith("_spend_limit_exceeded", StringComparison.Ordinal)
            || code.EndsWith("_usage_limit_exceeded", StringComparison.Ordinal)
        )
            return LlmErrorKind.Billing;
        // Not every code that begins so is a refusal: a picture can also be too large.
        return
            code.StartsWith(ImagePrefix, StringComparison.Ordinal)
            && Kinds.TryGetValue(code[ImagePrefix.Length..], out var ofImage)
            && ofImage == LlmErrorKind.Refused
            ? LlmErrorKind.Refused
            : null;
    }

    private static LlmErrorKind? KindOf(int status) =>
        status switch
        {
            401 => LlmErrorKind.Authentication,
            402 => LlmErrorKind.Billing,
            403 => LlmErrorKind.PermissionDenied,
            404 => LlmErrorKind.NotFound,
            408 or 409 => LlmErrorKind.ServerError,
            413 => LlmErrorKind.ContextTooLong,
            429 => LlmErrorKind.RateLimited,
            498 or 503 or 529 => LlmErrorKind.Overloaded,
            501 => LlmErrorKind.InvalidRequest,
            >= 500 => LlmErrorKind.ServerError,
            >= 300 => LlmErrorKind.InvalidRequest,
            _ => null,
        };

    private static string? MessageOf(JsonElement source)
    {
        if (JsonText.String(source, "message") is { Length: > 0 } message)
            return message;
        if (JsonText.String(source, "detail") is { Length: > 0 } detail)
            return detail;
        if (JsonText.Member(source, "detail", JsonValueKind.Array) is not { } details)
            return null;

        var texts = details.EnumerateArray().Select(DetailOf).OfType<string>().ToArray();
        return texts.Length > 0 ? string.Join("; ", texts) : null;
    }

    private static string? DetailOf(JsonElement detail)
    {
        if (JsonText.String(detail, "msg") is not { } message)
            return null;
        if (JsonText.Member(detail, "loc", JsonValueKind.Array) is not { } place)
            return message;
        return $"{string.Join('.', place.EnumerateArray().Select(step => step.ToString()))}: {message}";
    }

    private static string MessageFor(int? status) =>
        status switch
        {
            null => "The provider reports an error and does not say which.",
            >= 300 and < 400 => string.Create(
                CultureInfo.InvariantCulture,
                $"The provider answered with HTTP {status}, a redirect. A request is not carried to another address."
            ),
            _ => string.Create(CultureInfo.InvariantCulture, $"The provider answered with HTTP {status} and gave no reason."),
        };
}
