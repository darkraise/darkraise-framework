using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// An ERR packet under CLIENT_PROTOCOL_41. An ERR sent before the handshake carries no '#' SQLSTATE marker; its state
// reads HY000. The message is decoded leniently: it is shown text, and a bad byte in it must not hide the error.
[Experimental("DRDATA001")]
internal sealed class ErrPacket
{
    internal const string GeneralSqlState = "HY000";

    private ErrPacket(int errorNumber, string sqlState, string message)
    {
        ErrorNumber = errorNumber;
        SqlState = sqlState;
        Message = message;
    }

    public int ErrorNumber { get; }

    public string SqlState { get; }

    public string Message { get; }

    public static ErrPacket Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3 || payload[0] != PacketHeaders.Err)
        {
            throw PacketReader.Malformed(PacketKind.Err, "it is not an ERR header followed by an error number");
        }

        int errorNumber = BinaryPrimitives.ReadUInt16LittleEndian(payload[1..]);
        ReadOnlySpan<byte> rest = payload[3..];
        string sqlState = GeneralSqlState;
        if (!rest.IsEmpty && rest[0] == (byte)'#')
        {
            if (rest.Length < 6 || !Ascii.IsValid(rest.Slice(1, 5)))
            {
                throw PacketReader.Malformed(PacketKind.Err, "its SQLSTATE is not 5 ASCII characters");
            }

            sqlState = Encoding.ASCII.GetString(rest.Slice(1, 5));
            rest = rest[6..];
        }

        return new ErrPacket(errorNumber, sqlState, Encoding.UTF8.GetString(rest));
    }
}
