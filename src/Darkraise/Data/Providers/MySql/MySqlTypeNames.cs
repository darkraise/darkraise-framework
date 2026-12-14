using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Providers.MySql;

// The cast rule's name table for MySQL: store type names are compared after removing size and precision and mapping
// MySQL's synonyms to one name; "unsigned" stays, since an unsigned column is not its kind's written type. Reads follows
// the driver's getters (MySqlRowReader) and is never wider than them: narrower only costs a cast (Boolean names tinyint
// alone, since a normalized "bit" has lost the width GetBoolean needs), wider fails the read.
[Experimental("DRDATA001")]
internal static class MySqlTypeNames
{
    /// <summary>The store type in lower case, its size and precision removed, a synonym replaced by its canonical name.</summary>
    public static string Normalize(string storeType)
    {
        ArgumentNullException.ThrowIfNull(storeType);
        var words = new List<string>();
        var word = new StringBuilder();
        int depth = 0;
        foreach (char c in storeType)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (depth > 0)
            {
                continue;
            }
            else if (char.IsWhiteSpace(c))
            {
                Flush(words, word);
            }
            else
            {
                word.Append(char.ToLowerInvariant(c));
            }
        }

        Flush(words, word);
        if (words.Count >= 2 && words[0] == "double" && words[1] == "precision")
            words.RemoveAt(1);
        if (words.Count >= 2 && words[0] == "character" && words[1] == "varying")
        {
            words.RemoveAt(1);
            words[0] = "varchar";
        }

        if (words.Count > 0)
        {
            words[0] = words[0] switch
            {
                "integer" => "int",
                "bool" or "boolean" => "tinyint",
                "dec" or "numeric" or "fixed" => "decimal",
                "real" => "double",
                "character" => "char",
                _ => words[0],
            };
        }

        return string.Join(' ', words);
    }

    private static void Flush(List<string> words, StringBuilder word)
    {
        if (word.Length == 0)
            return;
        words.Add(word.ToString());
        word.Clear();
    }

    /// <summary>The store type a value of <paramref name="kind"/> is computed in: its default column type.</summary>
    /// <exception cref="NotSupportedException">The provider maps no column of <paramref name="kind"/> yet.</exception>
    public static string Written(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => "tinyint(1)",
            ScalarKind.Int16 => "smallint",
            ScalarKind.Int32 => "int",
            ScalarKind.Int64 => "bigint",
            ScalarKind.Single => "float",
            ScalarKind.Double => "double",
            // The driver refuses a scale above 28, C#'s; 65 digits hold every decimal.
            ScalarKind.Decimal => "decimal(65,28)",
            ScalarKind.String => "longtext",
            ScalarKind.Bytes => "longblob",
            ScalarKind.Guid => "char(36)",
            ScalarKind.DateOnly => "date",
            ScalarKind.TimeOnly or ScalarKind.TimeSpan => "time(6)",
            ScalarKind.DateTime or ScalarKind.DateTimeOffset => "datetime(6)",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };

    /// <summary>Whether the driver's getter for <paramref name="kind"/> reads a value of the normalized type.</summary>
    /// <exception cref="NotSupportedException">The provider maps no column of <paramref name="kind"/> yet.</exception>
    public static bool Reads(ScalarKind kind, string normalizedStoreType) =>
        kind switch
        {
            ScalarKind.Boolean => normalizedStoreType == "tinyint",
            ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64 => IsInteger(normalizedStoreType),
            ScalarKind.String => normalizedStoreType
                is "char"
                    or "varchar"
                    or "tinytext"
                    or "text"
                    or "mediumtext"
                    or "longtext"
                    or "json"
                    or "enum"
                    or "set",
            ScalarKind.Bytes => normalizedStoreType
                is "binary"
                    or "varbinary"
                    or "tinyblob"
                    or "blob"
                    or "mediumblob"
                    or "longblob",
            ScalarKind.Single => normalizedStoreType == "float",
            ScalarKind.Double => normalizedStoreType is "double" or "float",
            ScalarKind.Decimal => normalizedStoreType == "decimal",
            ScalarKind.Guid => normalizedStoreType is "char" or "varchar" or "binary",
            ScalarKind.DateOnly => normalizedStoreType == "date",
            ScalarKind.TimeOnly or ScalarKind.TimeSpan => normalizedStoreType == "time",
            ScalarKind.DateTime or ScalarKind.DateTimeOffset => normalizedStoreType is "datetime" or "timestamp",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a scalar kind."),
        };

    /// <summary>The target a <c>CAST</c> to <paramref name="storeType"/> names: MySQL casts to a fixed set of targets.</summary>
    /// <exception cref="NotSupportedException">MySQL has no cast to the type.</exception>
    public static string CastTarget(string storeType)
    {
        string type = Normalize(storeType);
        int space = type.IndexOf(' ', StringComparison.Ordinal);
        return (space < 0 ? type : type[..space]) switch
        {
            "tinyint" or "smallint" or "mediumint" or "int" or "bigint" => "SIGNED",
            "double" => "DOUBLE",
            "float" => "FLOAT",
            "decimal" => "DECIMAL(65,28)",
            "char" or "varchar" or "tinytext" or "text" or "mediumtext" or "longtext" => "CHAR",
            "binary" or "varbinary" or "tinyblob" or "blob" or "mediumblob" or "longblob" => "BINARY",
            "date" => "DATE",
            "datetime" => "DATETIME(6)",
            "time" => "TIME(6)",
            _ => throw new NotSupportedException($"MySQL has no cast to the store type '{storeType}'."),
        };
    }

    private static bool IsInteger(string normalizedStoreType)
    {
        int space = normalizedStoreType.IndexOf(' ', StringComparison.Ordinal);
        string head = space < 0 ? normalizedStoreType : normalizedStoreType[..space];
        string rest = space < 0 ? "" : normalizedStoreType[(space + 1)..];
        return head is "tinyint" or "smallint" or "mediumint" or "int" or "bigint" && rest is "" or "unsigned";
    }

    /// <summary>Whether <paramref name="collation"/> is a name the DDL can write bare: ASCII letters, digits and underscores.</summary>
    public static bool IsCollationName(string collation) =>
        collation.Length > 0 && collation.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
