using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.Protocol;

// The fields of an ErrorResponse or NoticeResponse. Codes the driver does not use (where, file, line, internal
// query) are skipped, as the protocol asks of a frontend.
[Experimental("DRDATA001")]
internal sealed class ErrorFields
{
    private const int MaxRefusedCodeChars = 16;
    private static readonly SearchValues<char> SqlStateChars = SearchValues.Create("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ");

    public string Severity { get; private set; } = "";

    public string? SeverityInvariant { get; private set; }

    public string Code { get; private set; } = "";

    public string Message { get; private set; } = "";

    public string? Detail { get; private set; }

    public string? Hint { get; private set; }

    public int? Position { get; private set; }

    public string? Schema { get; private set; }

    public string? Table { get; private set; }

    public string? Column { get; private set; }

    public string? Constraint { get; private set; }

    public string? Routine { get; private set; }

    public static ErrorFields Parse(ReadOnlySpan<byte> body, string messageType)
    {
        var fields = new ErrorFields();
        bool sawSeverity = false,
            sawCode = false,
            sawMessage = false;
        int position = 0;
        while (true)
        {
            if (position >= body.Length)
            {
                throw BackendMessage.Malformed(messageType, "its field list has no terminator");
            }

            byte code = body[position++];
            if (code == 0)
            {
                break;
            }

            string value = BackendMessage.ReadCString(body, ref position, messageType);
            switch ((char)code)
            {
                case 'S':
                    fields.Severity = value;
                    sawSeverity = true;
                    break;
                case 'V':
                    fields.SeverityInvariant = value;
                    break;
                case 'C':
                    fields.Code = value;
                    sawCode = true;
                    break;
                case 'M':
                    fields.Message = value;
                    sawMessage = true;
                    break;
                case 'D':
                    fields.Detail = value;
                    break;
                case 'H':
                    fields.Hint = value;
                    break;
                case 'P':
                    fields.Position = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int at)
                        ? at
                        : throw BackendMessage.Malformed(messageType, "its position is not a number");
                    break;
                case 's':
                    fields.Schema = value;
                    break;
                case 't':
                    fields.Table = value;
                    break;
                case 'c':
                    fields.Column = value;
                    break;
                case 'n':
                    fields.Constraint = value;
                    break;
                case 'R':
                    fields.Routine = value;
                    break;
            }
        }

        if (position != body.Length)
        {
            throw BackendMessage.Malformed(messageType, "bytes follow its field list");
        }

        if (!sawSeverity || !sawCode || !sawMessage)
        {
            throw BackendMessage.Malformed(messageType, "it lacks a severity, code or message field");
        }

        if (!IsSqlState(fields.Code))
        {
            var reason = new StringBuilder("its SQLSTATE '");
            LogText.Append(reason, fields.Code, MaxRefusedCodeChars);
            throw BackendMessage.Malformed(messageType, reason.Append("' is not five characters of 0-9 and A-Z").ToString());
        }

        return fields;
    }

    private static bool IsSqlState(string code) => code.Length == 5 && code.AsSpan().IndexOfAnyExcept(SqlStateChars) < 0;
}
