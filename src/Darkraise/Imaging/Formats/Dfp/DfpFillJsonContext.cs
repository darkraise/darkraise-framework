using System.Text.Json.Serialization;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats.Dfp;

// FillContent (doc 02 T1) round-trips OPAQUE in M1 (doc-10 canon #2): it is deliberately NOT registered in
// the frozen DfpJsonContext, and typed fill compositing lands in Stage 9. The revision<->manifest mapping
// still has to move the two concrete carriers through the manifest's opaque JsonElement, so this Task-8-owned
// source-gen context serializes each concrete FillContent shape reflection-free (AOT-safe) without touching
// the frozen format schema. The serializer wraps the emitted element with its own "fillKind" discriminator,
// mirroring DfpNodeDtoConverter's known-kind dispatch, so no [JsonPolymorphic] on the model is required.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(FillContent.SolidFill))]
[JsonSerializable(typeof(FillContent.GradientFill))]
internal sealed partial class DfpFillJsonContext : JsonSerializerContext { }
