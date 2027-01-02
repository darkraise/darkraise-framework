using System.Text.Json;

namespace Darkraise.Llm.Http;

/// <summary>Rebuilds from one stream the response object that the provider gives without streaming.</summary>
internal interface IStreamAssembler
{
    /// <summary>Whether the provider's end mark was seen. <see cref="IChatCodec.SendsAfterEnd"/> says whether the stream is read on.</summary>
    bool IsComplete { get; }

    /// <summary>The error that an event of the stream told, or null. Nothing is read after one.</summary>
    LlmError? Error { get; }

    /// <summary>Whether the answer has a call that was cut off, and that <see cref="Finish"/> leaves out for this.</summary>
    bool HasOpenToolCall => false;

    /// <summary>Takes the next piece.</summary>
    /// <param name="data">The data of one event, or one line. The sentinel <c>[DONE]</c> ends a stream and never gets here.</param>
    /// <param name="updates">Gets what the piece adds to the answer.</param>
    /// <exception cref="JsonException">The piece is not the JSON that the provider's API describes.</exception>
    void Add(string data, List<ChatUpdate> updates);

    /// <summary>
    /// Gives the response object, also after a stream that broke off: then with what had arrived, or an undefined element for nothing.
    /// </summary>
    /// <exception cref="JsonException">The pieces make no valid object together.</exception>
    JsonElement Finish();
}
