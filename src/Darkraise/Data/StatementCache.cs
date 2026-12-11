using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>The kind of statement a cached text is.</summary>
[Experimental("DRDATA001")]
internal enum StatementForm
{
    Insert,
    Update,
    Delete,
    SelectByKey,

    /// <summary>The select that reads a written row's values back, keyed by the columns it reads.</summary>
    ReadBack,
}

/// <summary>
/// Statement texts of one model, keyed by entity type, form and column set, shared by every context of the model. It
/// keeps about <see cref="Capacity"/> texts per entity type; past that a text is built on each request.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class StatementCache
{
    public const int Capacity = 256;

    private readonly ConcurrentDictionary<RuntimeEntityType, TypeTexts> types = new();

    /// <summary>The cached text of the key, or <paramref name="build"/>'s, cached while the type has room.</summary>
    /// <param name="type">The entity type.</param>
    /// <param name="form">The statement's form.</param>
    /// <param name="columns">The column set as bits over the type's properties.</param>
    /// <param name="build">Builds the text when it is not cached.</param>
    public string GetOrAdd(RuntimeEntityType type, StatementForm form, ReadOnlySpan<ulong> columns, Func<string> build)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(build);
        TypeTexts texts = types.GetOrAdd(type, static _ => new TypeTexts());
        var key = new TextKey(form, columns.ToArray());
        if (texts.Texts.TryGetValue(key, out string? text))
            return text;

        text = build();
        // The count is read without a lock, so racing adds can pass the capacity by a few texts.
        if (Volatile.Read(ref texts.Count) >= Capacity)
            return text;
        if (texts.Texts.TryAdd(key, text))
        {
            Interlocked.Increment(ref texts.Count);
            return text;
        }

        return texts.Texts.TryGetValue(key, out string? cached) ? cached : text;
    }

    /// <summary>Every cached text.</summary>
    internal IEnumerable<string> Texts => types.Values.SelectMany(texts => texts.Texts.Values);

    private sealed class TypeTexts
    {
        public readonly ConcurrentDictionary<TextKey, string> Texts = new();

        public int Count;
    }

    private readonly struct TextKey(StatementForm form, ulong[] columns) : IEquatable<TextKey>
    {
        private readonly StatementForm form = form;
        private readonly ulong[] columns = columns;

        public bool Equals(TextKey other) => form == other.form && columns.AsSpan().SequenceEqual(other.columns);

        public override bool Equals(object? obj) => obj is TextKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(form);
            foreach (ulong word in columns)
                hash.Add(word);
            return hash.ToHashCode();
        }
    }
}
