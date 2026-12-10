using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>MySQL's store types (spec §3.3).</summary>
[Experimental("DRDATA001")]
internal sealed class MySqlStoreTypeMapping : StoreTypeMapping
{
    // utf8mb4 holds at most 16,383 characters in a varchar (error 1074), and a row's varchars 65,535 bytes (error 1118).
    private const int MaxVarchar = 16383;
    private const int MaxVarbinary = 65535;

    private MySqlStoreTypeMapping() { }

    public static MySqlStoreTypeMapping Instance { get; } = new();

    /// <inheritdoc/>
    /// <remarks>MySQL's limit is 64 characters; an identifier of 64 ASCII characters is 64 bytes.</remarks>
    public override int MaxIdentifierBytes => 64;

    /// <inheritdoc/>
    public override string RowVersionRequirement => "the MySQL provider maps no row version yet.";

    /// <inheritdoc/>
    public override bool TryRowVersion(Type clrType, out RowVersionColumn column)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        column = default;
        return false;
    }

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
    public override string StoreType(ScalarKind kind, int? maxLength) =>
        kind switch
        {
            ScalarKind.Boolean => "tinyint(1)",
            ScalarKind.Int16 => "smallint",
            ScalarKind.Int32 => "int",
            ScalarKind.Int64 => "bigint",
            ScalarKind.String => maxLength is { } length and <= MaxVarchar
                ? string.Create(CultureInfo.InvariantCulture, $"varchar({length})")
                : "longtext",
            ScalarKind.Bytes => maxLength is { } size and <= MaxVarbinary
                ? string.Create(CultureInfo.InvariantCulture, $"varbinary({size})")
                : "longblob",
            ScalarKind.Single
            or ScalarKind.Double
            or ScalarKind.Decimal
            or ScalarKind.Guid
            or ScalarKind.DateOnly
            or ScalarKind.TimeOnly
            or ScalarKind.DateTime
            or ScalarKind.DateTimeOffset
            or ScalarKind.TimeSpan => throw MySqlTypeNames.Unmapped(kind),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };
}
