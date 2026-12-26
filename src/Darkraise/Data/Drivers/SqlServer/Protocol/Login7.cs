using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The fields of one LOGIN7 message (MS-TDS 2.2.6.4) that vary by connection.
[Experimental("DRDATA001")]
internal readonly record struct Login7Request(
    uint TdsVersion,
    int PacketSize,
    string HostName,
    string UserName,
    string Password,
    string ApplicationName,
    string ServerName,
    string Language,
    string Database,
    bool IntegratedSecurity
);

// Writes LOGIN7 from MS-TDS 2.2.6.4: a 94-byte fixed part, then the strings (UTF-16, offsets from the message start),
// then the feature extension block holding UTF8_SUPPORT alone.
[Experimental("DRDATA001")]
internal static class Login7
{
    public const uint TdsVersion74 = 0x74000004;
    public const byte FeatureUtf8Support = 0x0A;
    public const byte FeatureTerminator = 0xFF;
    public const string LibraryName = "Darkraise.Data";

    // OptionFlags1: switching to the database is fatal when it fails, and the language is set.
    public const byte UseDbOn = 0x20;
    public const byte InitDbFatal = 0x40;
    public const byte SetLangOn = 0x80;

    // OptionFlags2: a failed language switch is fatal; fODBC turns the ANSI session options on.
    public const byte InitLangFatal = 0x01;
    public const byte OdbcOn = 0x02;
    public const byte IntegratedSecurityOn = 0x80;

    // OptionFlags3: collations the client does not know are still sent; a feature extension block follows.
    public const byte UnknownCollationHandling = 0x08;
    public const byte ExtensionUsed = 0x10;

    public const int FixedSize = 94;

    private const int ClientLcid = 0x0409;
    private const uint ClientProgramVersion = 0x01000000;

    public static void Write(TdsPacketWriter writer, in Login7Request request, ReadOnlySpan<byte> sspi)
    {
        // Order of the variable part, as SqlClient writes it: host, user, password, application, server, the extension
        // offset, library, language, database, SSPI; the feature block last.
        int host = Chars(request.HostName);
        int user = Chars(request.UserName);
        int password = Chars(request.Password);
        int application = Chars(request.ApplicationName);
        int server = Chars(request.ServerName);
        int library = Chars(LibraryName);
        int language = Chars(request.Language);
        int database = Chars(request.Database);
        const int ExtensionOffsetSize = 4;
        const int FeatureBlockSize = 1 + 4 + 1;
        int total =
            FixedSize
            + 2 * (host + user + password + application + server + library + language + database)
            + ExtensionOffsetSize
            + sspi.Length
            + FeatureBlockSize;

        byte[] message = new byte[total];
        try
        {
            Span<byte> m = message;
            BinaryPrimitives.WriteInt32LittleEndian(m, total);
            BinaryPrimitives.WriteUInt32LittleEndian(m[4..], request.TdsVersion);
            BinaryPrimitives.WriteInt32LittleEndian(m[8..], request.PacketSize);
            BinaryPrimitives.WriteUInt32LittleEndian(m[12..], ClientProgramVersion);
            BinaryPrimitives.WriteInt32LittleEndian(m[16..], Environment.ProcessId);
            // ConnectionID 0 (m[20..24]).
            m[24] = UseDbOn | InitDbFatal | SetLangOn;
            m[25] = (byte)(InitLangFatal | OdbcOn | (request.IntegratedSecurity ? IntegratedSecurityOn : 0));
            m[26] = 0;
            m[27] = UnknownCollationHandling | ExtensionUsed;
            // ClientTimeZone 0 (m[28..32]).
            BinaryPrimitives.WriteInt32LittleEndian(m[32..], ClientLcid);

            int offset = FixedSize;
            int entry = 36;
            offset = PutString(m, ref entry, offset, request.HostName);
            offset = PutString(m, ref entry, offset, request.UserName);
            int passwordStart = offset;
            offset = PutString(m, ref entry, offset, request.Password);
            Obfuscate(m.Slice(passwordStart, offset - passwordStart));
            offset = PutString(m, ref entry, offset, request.ApplicationName);
            offset = PutString(m, ref entry, offset, request.ServerName);

            // ibExtension points at a DWORD holding the feature block's offset; cbExtension is that DWORD's size.
            int extensionAt = offset;
            Entry(m, ref entry, extensionAt, ExtensionOffsetSize);
            offset += ExtensionOffsetSize;

            offset = PutString(m, ref entry, offset, LibraryName);
            offset = PutString(m, ref entry, offset, request.Language);
            offset = PutString(m, ref entry, offset, request.Database);
            // ClientID: 6 zero bytes.
            entry += 6;
            // MS-TDS: a token of 65,535 bytes or more sets cbSSPI to 0xFFFF and its length in cbSSPILong.
            bool longSspi = sspi.Length >= ushort.MaxValue;
            int sspiAt = offset;
            Entry(m, ref entry, offset, longSspi ? ushort.MaxValue : sspi.Length);
            sspi.CopyTo(m[offset..]);
            offset += sspi.Length;
            // AtchDBFile and ChangePassword: empty, at the current offset, or at the token's when that offset no longer
            // fits the 2-byte field.
            int emptyAt = longSspi ? sspiAt : offset;
            Entry(m, ref entry, emptyAt, 0);
            Entry(m, ref entry, emptyAt, 0);
            if (longSspi)
            {
                BinaryPrimitives.WriteInt32LittleEndian(m[entry..], sspi.Length);
            }

            BinaryPrimitives.WriteInt32LittleEndian(m[extensionAt..], offset);
            m[offset] = FeatureUtf8Support;
            // Feature data length 0.
            m[offset + 5] = FeatureTerminator;

            writer.Reserve(total);
            writer.Write(message);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(message);
        }
    }

    // TDS's reversible password obfuscation: each byte has its nibbles swapped, then is XORed with 0xA5.
    public static void Obfuscate(Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            int b = bytes[i];
            bytes[i] = (byte)((((b << 4) | (b >> 4)) & 0xFF) ^ 0xA5);
        }
    }

    private static int Chars(string value) => value.Length;

    private static int PutString(Span<byte> message, ref int entry, int offset, string value)
    {
        Entry(message, ref entry, offset, value.Length);
        int written = Encoding.Unicode.GetBytes(value, message[offset..]);
        return offset + written;
    }

    private static void Entry(Span<byte> message, ref int entry, int offset, int length)
    {
        if (offset > ushort.MaxValue || length > ushort.MaxValue)
        {
            throw new DatabaseConnectionException(
                "The login record is longer than LOGIN7's 64 KiB of offsets: shorten the user name, password, application name, workstation ID, language or database.",
                isTransient: false,
                outcomeUnknown: false
            );
        }

        BinaryPrimitives.WriteUInt16LittleEndian(message[entry..], (ushort)offset);
        BinaryPrimitives.WriteUInt16LittleEndian(message[(entry + 2)..], (ushort)length);
        entry += 4;
    }
}
