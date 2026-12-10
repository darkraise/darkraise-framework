using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>MySQL's store types (spec §3.3).</summary>
[Experimental("DRDATA001")]
internal sealed class MySqlStoreTypeMapping : StoreTypeMapping
{
    // utf8mb4 holds at most 16,383 characters in a varchar (error 1074), and a row's varchars 65,535 bytes (error 1118).
    private const int MaxVarchar = 16383;
    private const int MaxVarbinary = 65535;

    private static readonly MySqlStoreTypeMapping Char36 = new(MySqlGuidFormat.Char36);
    private static readonly MySqlStoreTypeMapping Binary16 = new(MySqlGuidFormat.Binary16);

    private readonly MySqlGuidFormat guidFormat;

    private MySqlStoreTypeMapping(MySqlGuidFormat guidFormat) => this.guidFormat = guidFormat;

    /// <summary>The mapping of a source whose GUIDs are stored in <paramref name="guidFormat"/>.</summary>
    public static MySqlStoreTypeMapping For(MySqlGuidFormat guidFormat) =>
        guidFormat == MySqlGuidFormat.Binary16 ? Binary16 : Char36;

    /// <inheritdoc/>
    public override int MaxIdentifierLength => 64;

    /// <inheritdoc/>
    public override bool IdentifiersCountCharacters => true;

    /// <inheritdoc/>
    public override string IdentifierLimitText => "MySQL's 64 characters";

    /// <inheritdoc/>
    public override string RowVersionRequirement =>
        "a row version on MySQL is a uint counter column (int unsigned) that the save increments.";

    /// <inheritdoc/>
    /// <remarks>Owner decision 4: MySQL has no system column that changes on every write, so the save bumps a counter.</remarks>
    public override bool TryRowVersion(Type clrType, out RowVersionColumn column)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        if (clrType == typeof(uint))
        {
            column = new RowVersionColumn("", "int unsigned", ScalarKind.Int64, ClientBumped: true);
            return true;
        }

        column = default;
        return false;
    }

    /// <inheritdoc/>
    public override IdentityKeyRules? IdentityKeysOnly { get; } =
        new(
            NotSoleKey: "it is generated on add, and MySQL generates only an AUTO_INCREMENT column, which is the primary key's only column.",
            SecondIdentity: "MySQL allows one AUTO_INCREMENT column per table.",
            GeneratedKey: "it is a key the database generates, and MySQL reads back only an AUTO_INCREMENT key.",
            GeneratedWithoutDefault: "it is generated on add with no default, and MySQL generates only an integer AUTO_INCREMENT key."
        );

    /// <inheritdoc/>
    /// <remarks>A <c>timestamp</c> value passes through the session's <c>time_zone</c> (driver spec §3.6).</remarks>
    public override string? StoreTypeProblem(string storeType) =>
        MySqlTypeNames.Normalize(storeType) == "timestamp"
            ? "a MySQL timestamp column converts its values through the session's time_zone; map it as datetime(6)."
            : null;

    /// <inheritdoc/>
    public override bool ComparesForEquality(string storeType, out string alternative)
    {
        ArgumentNullException.ThrowIfNull(storeType);
        if (MySqlTypeNames.Normalize(storeType) == "json")
        {
            alternative = "longtext";
            return false;
        }

        alternative = "";
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>MySQL error 3780 refuses a foreign key whose columns' collations differ.</remarks>
    public override bool ForeignKeysShareCollation => true;

    /// <inheritdoc/>
    /// <remarks>The DDL writes the name bare, so it is held to letters, digits and underscores.</remarks>
    public override string? CollationProblem(string collation) =>
        MySqlTypeNames.IsCollationName(collation)
            ? null
            : $"the collation '{collation}' is not a MySQL collation name, which has only letters, digits and underscores.";

    /// <inheritdoc/>
    /// <remarks>MySQL indexes no text or blob column without a prefix length, so a keyed unbounded one is 255 long.</remarks>
    public override string StoreType(ScalarKind kind, int? maxLength, bool keyed) =>
        kind switch
        {
            ScalarKind.String => maxLength is { } length and <= MaxVarchar
                ? string.Create(CultureInfo.InvariantCulture, $"varchar({length})")
            : maxLength is null && keyed ? "varchar(255)"
            : "longtext",
            ScalarKind.Bytes => maxLength is { } size and <= MaxVarbinary
                ? string.Create(CultureInfo.InvariantCulture, $"varbinary({size})")
            : maxLength is null && keyed ? "varbinary(255)"
            : "longblob",
            ScalarKind.Guid => guidFormat == MySqlGuidFormat.Binary16 ? "binary(16)" : "char(36)",
            _ => MySqlTypeNames.Written(kind),
        };
}
