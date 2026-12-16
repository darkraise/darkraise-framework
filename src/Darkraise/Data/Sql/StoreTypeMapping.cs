using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>The column a provider maps a row version to.</summary>
/// <param name="Column">The name of the server's system column; empty when the model names the column, which is created with the table.</param>
/// <param name="StoreType">The column's store type.</param>
/// <param name="Kind">The kind the row version is written and read as.</param>
/// <param name="ClientBumped">
/// Whether the save writes the next value itself, rather than the server changing the column on every write.
/// </param>
[Experimental("DRDATA001")]
internal readonly record struct RowVersionColumn(string Column, string StoreType, ScalarKind Kind, bool ClientBumped = false)
{
    /// <summary>Whether the row version is a column every table of the server has (PostgreSQL's <c>xmin</c>).</summary>
    public bool IsSystemColumn => Column.Length > 0;
}

/// <summary>The refusals of a server that generates only an identity key on insert, each naming the server.</summary>
/// <param name="NotSoleKey">An identity that is not the primary key's only column.</param>
/// <param name="SecondIdentity">A second identity in one table.</param>
/// <param name="GeneratedKey">A key the database generates other than by identity.</param>
/// <param name="GeneratedWithoutDefault">A non-key column generated on add with no default.</param>
[Experimental("DRDATA001")]
internal sealed record IdentityKeyRules(
    string NotSoleKey,
    string SecondIdentity,
    string GeneratedKey,
    string GeneratedWithoutDefault
);

/// <summary>A provider's store type for each scalar kind, used where no store type is configured.</summary>
[Experimental("DRDATA001")]
internal abstract class StoreTypeMapping
{
    /// <summary>The store type of a column of <paramref name="kind"/>.</summary>
    /// <param name="kind">The kind the property's binder writes.</param>
    /// <param name="maxLength">The configured maximum length; null for none.</param>
    /// <param name="keyed">Whether the column is in a key, an index or a foreign key.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a scalar kind.</exception>
    public abstract string StoreType(ScalarKind kind, int? maxLength, bool keyed);

    /// <summary>The longest identifier the server keeps, in <see cref="IdentifierLength"/>'s unit; a longer one is truncated or refused.</summary>
    public abstract int MaxIdentifierLength { get; }

    /// <summary>Whether the server counts an identifier's length in characters rather than in UTF-8 bytes.</summary>
    public abstract bool IdentifiersCountCharacters { get; }

    /// <summary>The limit as a refusal names it, such as <c>PostgreSQL's 63 bytes</c>.</summary>
    public abstract string IdentifierLimitText { get; }

    /// <summary>The unit of <see cref="IdentifierLength"/>: <c>bytes</c> or <c>characters</c>.</summary>
    public string IdentifierUnit => IdentifiersCountCharacters ? "characters" : "bytes";

    /// <summary>The length of <paramref name="name"/> as the server counts it: characters, or UTF-8 bytes.</summary>
    public int IdentifierLength(string name) =>
        IdentifiersCountCharacters ? name.EnumerateRunes().Count() : System.Text.Encoding.UTF8.GetByteCount(name);

    /// <summary>Whether a property of <paramref name="clrType"/> can be the provider's row version, and its column.</summary>
    /// <param name="clrType">The property's type.</param>
    /// <param name="column">The row version's column when the result is true.</param>
    public abstract bool TryRowVersion(Type clrType, out RowVersionColumn column);

    /// <summary>What a row version is on this provider: the problem text of a model that maps it otherwise.</summary>
    public abstract string RowVersionRequirement { get; }

    /// <summary>How a model that maps a row version otherwise is fixed.</summary>
    public virtual string RowVersionFix => "declare the property as uint.";

    /// <summary>
    /// Whether a column of <paramref name="storeType"/> can be compared with <c>=</c>, which a concurrency token's
    /// condition needs.
    /// </summary>
    /// <param name="storeType">The column's store type.</param>
    /// <param name="alternative">A store type that can be compared, when the result is false.</param>
    public abstract bool ComparesForEquality(string storeType, out string alternative);

    /// <summary>Why the server cannot take <paramref name="collation"/> as a column's collation; null when it can.</summary>
    /// <param name="collation">The name <c>UseCollation</c> was given.</param>
    public virtual string? CollationProblem(string collation) => null;

    /// <summary>A collation the server has, which the fix of a refused one names.</summary>
    public virtual string CollationExample => "utf8mb4_0900_bin";

    /// <summary>
    /// Whether a foreign key's string column with no collation of its own takes its principal key column's, and the
    /// model fails when both have one and they differ: the server refuses a foreign key between differing collations.
    /// </summary>
    public virtual bool ForeignKeysShareCollation => false;

    /// <summary>
    /// The refusals when the server generates only an identity key on insert (an integer, the primary key's only column,
    /// one per table) and the save reads back nothing else of a key, so any other generated key or identity fails model
    /// building; null when the server has no such limit.
    /// </summary>
    public virtual IdentityKeyRules? IdentityKeysOnly => null;

    /// <summary>The default SQL that generates a <see cref="Guid"/>, which the fix of a column without a default names.</summary>
    public virtual string GuidDefaultSql => "gen_random_uuid()";

    /// <summary>Why the server's columns of <paramref name="storeType"/> cannot be mapped; null when they can.</summary>
    /// <param name="storeType">A store type configured with <c>HasColumnType</c> or <c>[Column(TypeName)]</c>.</param>
    public virtual string? StoreTypeProblem(string storeType) => null;
}
