using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Darkraise.Llm.Http;

[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(ReadOnlyMemory<byte>))]
internal sealed partial class LlmJsonContext : JsonSerializerContext;
