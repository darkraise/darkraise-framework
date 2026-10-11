using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Recovery;

// The current.json pointer (doc 11 §Autosave & recovery store) — the ONLY file the atomic swap ever
// touches (see RecoveryStore.WriteSnapshot). CleanAtGeneration marks the generation the caller has
// confirmed matches a real .dfp save on disk (RecoveryStore.StampClean), so a later opener can tell a
// document with no unsaved work since that save apart from one that genuinely needs recovery.
internal sealed record CurrentPointer(int Generation, int? CleanAtGeneration);

// Recovery-scoped source-gen context (NativeAOT forbids reflection-based serialization everywhere). The
// generation manifest itself is a plain DfpManifest, serialized through the existing DfpJsonContext
// (doc 10/11 share that DTO graph verbatim) — this context only covers the pointer file, which belongs
// to the recovery store alone.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(CurrentPointer))]
internal sealed partial class RecoveryJsonContext : JsonSerializerContext { }
