using System.Text.Json.Serialization;

namespace Darkraise.Jobs.Storage;

/// <summary>
/// Source-generated JSON metadata for the file-based job store, so persistence works under
/// NativeAOT / trimming (where reflection-based serialization is disabled). Mirrors the
/// reflection options previously used by <see cref="FileJobStorage"/> exactly (indented output,
/// camelCase property names, enums as numbers) to keep the on-disk format byte-for-byte identical
/// across AOT and JIT builds.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<JobRecord>))]
[JsonSerializable(typeof(JobRecord))]
[JsonSerializable(typeof(List<RecurringJobRecord>))]
[JsonSerializable(typeof(RecurringJobRecord))]
[JsonSerializable(typeof(List<JobHistoryEntry>))]
[JsonSerializable(typeof(JobHistoryEntry))]
internal sealed partial class JobStorageJsonContext : JsonSerializerContext;
