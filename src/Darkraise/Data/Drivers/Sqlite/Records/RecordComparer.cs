using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// SQLite's value order (datatype3 §4.1): NULL, then numbers compared by value whatever their storage class, then text by
// collation, then blobs by their bytes. BINARY compares text in the database's encoding; NOCASE and RTRIM compare its
// UTF-8 form, since SQLite defines them for UTF-8 only.
[Experimental("DRDATA001")]
internal static class RecordComparer
{
    // Compares the columns both records hold; equal when one is a prefix of the other.
    public static int Compare(RecordView left, RecordView right, IndexShape shape, SqliteTextEncoding encoding)
    {
        int count = Math.Min(left.Count, right.Count);
        for (int i = 0; i < count; i++)
        {
            IndexColumn column = shape[i];
            int result = CompareValue(left, i, right, i, column.Collation, encoding);
            if (result != 0)
                return column.Descending ? -result : result;
        }
        return 0;
    }

    public static int CompareValue(
        RecordView left,
        int leftIndex,
        RecordView right,
        int rightIndex,
        SqliteCollation collation,
        SqliteTextEncoding encoding
    )
    {
        SqliteValueKind a = left.Kind(leftIndex);
        SqliteValueKind b = right.Kind(rightIndex);
        int classA = Class(a);
        int classB = Class(b);
        if (classA != classB)
            return classA.CompareTo(classB);
        switch (a)
        {
            case SqliteValueKind.Null:
                return 0;
            case SqliteValueKind.Integer or SqliteValueKind.Real:
                return CompareNumbers(left, leftIndex, a, right, rightIndex, b);
            case SqliteValueKind.Text:
                return CompareText(left.Bytes(leftIndex), right.Bytes(rightIndex), collation, encoding);
            default:
                return CompareBytes(left.Bytes(leftIndex), right.Bytes(rightIndex));
        }
    }

    private static int Class(SqliteValueKind kind) =>
        kind switch
        {
            SqliteValueKind.Null => 0,
            SqliteValueKind.Integer or SqliteValueKind.Real => 1,
            SqliteValueKind.Text => 2,
            _ => 3,
        };

    private static int CompareNumbers(
        RecordView left,
        int leftIndex,
        SqliteValueKind a,
        RecordView right,
        int rightIndex,
        SqliteValueKind b
    )
    {
        if (a == SqliteValueKind.Integer && b == SqliteValueKind.Integer)
            return left.GetInt64(leftIndex).CompareTo(right.GetInt64(rightIndex));
        if (a == SqliteValueKind.Real && b == SqliteValueKind.Real)
            return left.GetDouble(leftIndex).CompareTo(right.GetDouble(rightIndex));
        return a == SqliteValueKind.Integer
            ? CompareIntegerToReal(left.GetInt64(leftIndex), right.GetDouble(rightIndex))
            : -CompareIntegerToReal(right.GetInt64(rightIndex), left.GetDouble(leftIndex));
    }

    // Exact: a double cannot hold every 64-bit integer, so the two are compared without rounding either.
    private static int CompareIntegerToReal(long integer, double real)
    {
        if (real < -9223372036854775808.0)
            return 1;
        if (real >= 9223372036854775808.0)
            return -1;
        long truncated = (long)real;
        if (integer != truncated)
            return integer < truncated ? -1 : 1;
        double fraction = real - Math.Truncate(real);
        return fraction > 0 ? -1
            : fraction < 0 ? 1
            : 0;
    }

    private static int CompareText(
        ReadOnlySpan<byte> left,
        ReadOnlySpan<byte> right,
        SqliteCollation collation,
        SqliteTextEncoding encoding
    )
    {
        if (collation == SqliteCollation.Binary)
            return CompareBytes(left, right);
        byte[]? leftUtf8 = encoding == SqliteTextEncoding.Utf8 ? null : ToUtf8(left, encoding);
        byte[]? rightUtf8 = encoding == SqliteTextEncoding.Utf8 ? null : ToUtf8(right, encoding);
        ReadOnlySpan<byte> a = leftUtf8 ?? left;
        ReadOnlySpan<byte> b = rightUtf8 ?? right;
        if (collation == SqliteCollation.RTrim)
            return CompareBytes(a.TrimEnd((byte)' '), b.TrimEnd((byte)' '));
        // As sqlite3StrNICmp compares them: a NUL both hold ends the comparison, and the lengths decide.
        int length = Math.Min(a.Length, b.Length);
        for (int i = 0; i < length; i++)
        {
            int x = FoldAscii(a[i]);
            int y = FoldAscii(b[i]);
            if (x != y)
                return x - y;
            if (x == 0)
                break;
        }
        return a.Length.CompareTo(b.Length);
    }

    private static int FoldAscii(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? value + 32 : value;

    private static int CompareBytes(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        int result = left.SequenceCompareTo(right);
        return result < 0 ? -1
            : result > 0 ? 1
            : 0;
    }

    private static byte[] ToUtf8(ReadOnlySpan<byte> text, SqliteTextEncoding encoding)
    {
        Encoding source = encoding == SqliteTextEncoding.Utf16Le ? Encoding.Unicode : Encoding.BigEndianUnicode;
        return Encoding.UTF8.GetBytes(source.GetString(text));
    }
}
