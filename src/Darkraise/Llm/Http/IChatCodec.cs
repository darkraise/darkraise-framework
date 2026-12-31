using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Llm.Http;

/// <summary>Translates between the neutral types and the JSON of one provider. It keeps no state of a call.</summary>
internal interface IChatCodec
{
    /// <summary>The <see cref="ProviderContent.Format"/> of the messages it reads, and of those it sends back unchanged.</summary>
    string Format { get; }

    /// <summary>How the provider cuts a stream into pieces.</summary>
    ChatStreamFormat StreamFormat => ChatStreamFormat.ServerSentEvents;

    /// <summary>Whether something can follow the end mark of a stream, such as the usage. It is then read on for a few seconds.</summary>
    bool SendsAfterEnd => false;

    /// <summary>Whether the provider can stream the answer to this request.</summary>
    bool CanStream(ChatRequest request) => true;

    /// <summary>Writes the call.</summary>
    /// <param name="request">The request, already checked by <see cref="ChatRequests.Validate"/>.</param>
    /// <param name="model">The model to use.</param>
    /// <param name="stream">Whether to ask for a stream.</param>
    /// <returns>The call, or why the provider has no way to do what was asked.</returns>
    WriteResult Write(ChatRequest request, string model, bool stream);

    /// <summary>
    /// Reads the provider's response object. It never throws for wrong JSON, but gives an <see cref="LlmErrorKind.InvalidResponse"/>.
    /// After a stream that broke off it gets what had arrived, for the part of the message in it.
    /// </summary>
    ChatResponse Read(JsonElement response);

    /// <summary>Makes what puts one streamed answer together.</summary>
    IStreamAssembler CreateAssembler();
}

/// <summary>A call as a codec wrote it.</summary>
/// <param name="Path">The address below that of the API.</param>
/// <param name="Body">The body without <see cref="ChatOptions.ExtraBody"/>; null when there is an error.</param>
/// <param name="Warnings">The options that were not sent, each in one sentence.</param>
/// <param name="Error">Why nothing is sent, or null.</param>
internal readonly record struct WriteResult(string Path, JsonObject? Body, IReadOnlyList<string> Warnings, LlmError? Error)
{
    /// <summary>A call that the provider has no way to answer.</summary>
    /// <param name="message">What it cannot do, in one sentence.</param>
    internal static WriteResult Unsupported(string message) => new("", null, [], new LlmError(LlmErrorKind.Unsupported, message));
}

/// <summary>How a stream is cut into pieces.</summary>
internal enum ChatStreamFormat
{
    /// <summary>Server-sent events, one JSON value in the data of each.</summary>
    ServerSentEvents,

    /// <summary>One JSON value on each line.</summary>
    JsonLines,
}
