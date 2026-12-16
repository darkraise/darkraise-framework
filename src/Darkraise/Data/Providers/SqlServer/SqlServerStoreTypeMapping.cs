using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>SQL Server's store types.</summary>
[Experimental("DRDATA001")]
internal sealed class SqlServerStoreTypeMapping : StoreTypeMapping
{
    private const int MaxNVarChar = 4000;
    private const int MaxVarBinary = 8000;

    private SqlServerStoreTypeMapping() { }

    public static SqlServerStoreTypeMapping Instance { get; } = new();

    /// <inheritdoc/>
    public override int MaxIdentifierLength => 128;

    /// <inheritdoc/>
    public override bool IdentifiersCountCharacters => true;

    /// <inheritdoc/>
    public override string IdentifierLimitText => "SQL Server's 128 characters";

    /// <inheritdoc/>
    public override string RowVersionRequirement =>
        "a row version on SQL Server is a byte[] (a rowversion column the server writes) or a uint (a bigint counter the save "
        + "increments).";

    /// <inheritdoc/>
    public override string RowVersionFix => "declare the property as byte[] or uint.";

    /// <inheritdoc/>
    public override bool TryRowVersion(Type clrType, out RowVersionColumn column)
    {
        ArgumentNullException.ThrowIfNull(clrType);
        if (clrType == typeof(byte[]))
        {
            column = new RowVersionColumn("", "rowversion", ScalarKind.Bytes);
            return true;
        }
        if (clrType == typeof(uint))
        {
            column = new RowVersionColumn("", "bigint", ScalarKind.Int64, ClientBumped: true);
            return true;
        }

        column = default;
        return false;
    }

    /// <inheritdoc/>
    /// <remarks>Each is a type the driver has no getter for, or the server no <c>=</c>.</remarks>
    public override string? StoreTypeProblem(string storeType) =>
        SqlServerTypeNames.Normalize(storeType) switch
        {
            "text" => Unread("text", "varchar(max)"),
            "ntext" => Unread("ntext", "nvarchar(max)"),
            "image" => Unread("image", "varbinary(max)"),
            "xml" => Unread("xml", "nvarchar(max)"),
            "json" => Unread("json", "nvarchar(max)"),
            "sql_variant" => Unread("sql_variant", "the type of the values it holds"),
            _ => null,
        };

    private static string Unread(string type, string instead) =>
        $"the SQL Server driver reads no {type} column; map it as {instead}.";

    /// <inheritdoc/>
    /// <remarks>The types without <c>=</c> are refused by <see cref="StoreTypeProblem"/>.</remarks>
    public override bool ComparesForEquality(string storeType, out string alternative)
    {
        alternative = "";
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>SQL Server error 1757 refuses a foreign key whose columns' collations differ.</remarks>
    public override bool ForeignKeysShareCollation => true;

    /// <inheritdoc/>
    public override string CollationExample => "Latin1_General_100_BIN2";

    /// <inheritdoc/>
    public override string GuidDefaultSql => "NEWID()";

    /// <inheritdoc/>
    /// <remarks>T-SQL takes a collation's name bare, so it is held to letters, digits and underscores.</remarks>
    public override string? CollationProblem(string collation) =>
        SqlServerTypeNames.IsCollationName(collation)
            ? null
            : $"the collation '{collation}' is not a SQL Server collation name, which has only letters, digits and underscores.";

    /// <inheritdoc/>
    /// <remarks>
    /// An index key holds at most 900 bytes in a clustered index, so a keyed unbounded column takes EF Core's 450
    /// characters or 900 bytes. A decimal keeps 18 decimals, because the server rounds a value to a column's scale
    /// without an error (owner decision 2).
    /// </remarks>
    public override string StoreType(ScalarKind kind, int? maxLength, bool keyed) =>
        kind switch
        {
            ScalarKind.String => maxLength is { } length and <= MaxNVarChar
                ? string.Create(CultureInfo.InvariantCulture, $"nvarchar({length})")
            : maxLength is null && keyed ? "nvarchar(450)"
            : "nvarchar(max)",
            ScalarKind.Bytes => maxLength is { } size and <= MaxVarBinary
                ? string.Create(CultureInfo.InvariantCulture, $"varbinary({size})")
            : maxLength is null && keyed ? "varbinary(900)"
            : "varbinary(max)",
            ScalarKind.Decimal => "decimal(38,18)",
            _ => SqlServerTypeNames.Written(kind),
        };
}
