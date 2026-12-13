using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// A LOGINACK token (MS-TDS 2.2.7.14); TdsVersion as sent, big-endian (0x74000004 for TDS 7.4).
[Experimental("DRDATA001")]
internal readonly record struct LoginAck(
    byte Interface,
    uint TdsVersion,
    string ProgramName,
    byte Major,
    byte Minor,
    ushort Build
);

// A DONE, DONEPROC or DONEINPROC token (MS-TDS 2.2.7.6); Kind is the token type.
[Experimental("DRDATA001")]
internal readonly record struct DoneToken(byte Kind, ushort Status, ushort CurrentCommand, long RowCount);

// Pulls tokens from one server message through the packet reader and decodes them in place in its read buffer. Every
// declared size is checked against the limits (spec §3.7) before the buffer grows for it or a byte is copied. A row's
// fields stay in the read buffer until the next read, except in a row holding a PLP value: there the row is copied, as
// it is read, into a side buffer bounded by MaxRowBytes, so chunk headers never accumulate in the read buffer. The
// fields of a row, a token's surfaced values and the SSPI and FEATUREEXTACK data are valid until the next read.
[Experimental("DRDATA001")]
internal sealed class TokenReader : IDisposable
{
    // The fixed cap on FEATUREEXTACK data and on an SSPI token (whose 2-byte length cannot exceed it).
    public const int SideTokenCap = 64 * 1024;

    private const ulong PlpNull = ulong.MaxValue;
    private const ulong PlpUnknownLength = ulong.MaxValue - 1;

    // A row longer than this leaves the read buffer for the side buffer, so the read buffer never grows to a size a
    // server declared: it stays within this, one packet and a header, and only the side buffer reaches MaxRowBytes.
    private const int MaxInPlaceRowBytes = 32 * 1024;

    private readonly TdsPacketReader _packets;
    private readonly DatabaseLimits _limits;
    private long _deadline = long.MaxValue;
    private CancellationToken _cancellationToken;

    // Bytes of the current token to step past at the next read, and the read position inside a token being decoded,
    // both counted from the start of the packet reader's payload view.
    private int _pending;
    private int _cursor;

    private ColumnMetadata[] _columns = [];
    private int[] _offsets = [];
    private int[] _lengths = [];
    private bool[] _inAssembly = [];
    private byte[] _nullBitmap = [];
    private byte[]? _assembly;
    private int _assemblyUsed;
    private bool _spilled;
    private long _rowBytes;
    private byte _rowToken;
    private int _sideOffset;
    private int _sideLength;

    public TokenReader(TdsPacketReader packets, DatabaseLimits limits)
    {
        _packets = packets;
        _limits = limits;
    }

    public byte Token { get; private set; }

    // Where the token read last starts, counted in payload bytes from the start of its message.
    public long TokenStart { get; private set; }

    public LoginAck LoginAck { get; private set; }

    public EnvChange EnvChange { get; private set; }

    // The ERROR or INFO token read last.
    public ErrorToken? Message { get; private set; }

    public DoneToken Done { get; private set; }

    public int ReturnStatus { get; private set; }

    public ushort ReturnValueOrdinal { get; private set; }

    // The metadata of the current result; empty before the first COLMETADATA.
    public IReadOnlyList<ColumnMetadata> Columns => _columns;

    public ReadOnlySpan<byte> SspiData => _packets.Payload.Slice(_sideOffset, _sideLength);

    // Finds one feature's data in the FEATUREEXTACK token read last.
    public bool TryGetFeature(byte featureId, out ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> features = _packets.Payload.Slice(_sideOffset, _sideLength);
        int position = 0;
        while (position < features.Length && features[position] != 0xFF)
        {
            byte id = features[position];
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(features[(position + 1)..]);
            if (id == featureId)
            {
                data = features.Slice(position + 5, length);
                return true;
            }

            position += 5 + length;
        }

        data = default;
        return false;
    }

    public bool IsNull(int ordinal) => _lengths[ordinal] < 0;

    public ReadOnlySpan<byte> Field(int ordinal)
    {
        int length = _lengths[ordinal];
        if (length < 0)
        {
            return default;
        }

        return _inAssembly[ordinal]
            ? _assembly.AsSpan(_offsets[ordinal], length)
            : _packets.Payload.Slice(_offsets[ordinal], length);
    }

    // True when the token read last is the final token of its message.
    public bool TokenEndsMessage => _packets.CompletesMessage(_pending);

    // Steps past the token read last, which must end the current message, and starts reading the next message.
    public void StartMessage(byte type)
    {
        if (!TokenEndsMessage)
        {
            throw new DatabaseProtocolException("The server sent more after the final token of its answer.");
        }

        if (_pending > 0)
        {
            _packets.Advance(_pending);
            _pending = 0;
        }

        _packets.StartMessage(type);
    }

    // Steps past the token read last, which must end the current message, and reads the next message whole, undecoded.
    public ValueTask<ReadOnlyMemory<byte>> ReadRawMessageAsync(byte type, int maxBytes, CancellationToken cancellationToken)
    {
        if (_pending > 0)
        {
            _packets.Advance(_pending);
            _pending = 0;
        }

        return _packets.ReadMessageAsync(type, maxBytes, long.MaxValue, cancellationToken);
    }

    // Reads tokens up to the next ROW or NBCROW, skipping ORDER; false leaves the token that ended the rows current.
    public async ValueTask<bool> NextRowAsync(long deadline = long.MaxValue, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            byte token = await NextTokenAsync(deadline, cancellationToken).ConfigureAwait(false);
            if (token is TokenType.Row or TokenType.NbcRow)
            {
                return true;
            }

            if (token != TokenType.Order)
            {
                return false;
            }
        }
    }

    // deadline is a Stopwatch timestamp; long.MaxValue means none.
    public async ValueTask<byte> NextTokenAsync(long deadline = long.MaxValue, CancellationToken cancellationToken = default)
    {
        _deadline = deadline;
        _cancellationToken = cancellationToken;
        while (true)
        {
            if (_pending > 0)
            {
                _packets.Advance(_pending);
                _pending = 0;
            }

            _cursor = 0;
            TokenStart = _packets.MessagePosition;
            await EnsureAsync(1).ConfigureAwait(false);
            byte token = _packets.Payload[0];
            Token = token;
            switch (token)
            {
                case TokenType.Done:
                case TokenType.DoneProc:
                case TokenType.DoneInProc:
                    await EnsureAsync(13).ConfigureAwait(false);
                    ReadDone(_packets.Payload);
                    _pending = 13;
                    return token;
                case TokenType.ReturnStatus:
                    await EnsureAsync(5).ConfigureAwait(false);
                    ReturnStatus = BinaryPrimitives.ReadInt32LittleEndian(_packets.Payload[1..]);
                    _pending = 5;
                    return token;
                case TokenType.LoginAck:
                case TokenType.EnvChange:
                case TokenType.Error:
                case TokenType.Info:
                case TokenType.Order:
                case TokenType.Sspi:
                    await EnsureAsync(3).ConfigureAwait(false);
                    int length = BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[1..]);
                    await EnsureAsync(3 + length).ConfigureAwait(false);
                    _pending = 3 + length;
                    if (!ReadLengthPrefixed(token, _packets.Payload.Slice(3, length)))
                    {
                        continue;
                    }

                    return token;
                case TokenType.FeatureExtAck:
                    await ReadFeatureExtAckAsync().ConfigureAwait(false);
                    return token;
                case TokenType.ColMetadata:
                    await ReadColMetadataAsync().ConfigureAwait(false);
                    return token;
                case TokenType.Row:
                case TokenType.NbcRow:
                    await ReadRowAsync(token).ConfigureAwait(false);
                    return token;
                case TokenType.ReturnValue:
                    await ReadReturnValueAsync().ConfigureAwait(false);
                    return token;
                default:
                    throw new DatabaseProtocolException(
                        string.Create(CultureInfo.InvariantCulture, $"The server sent an unknown token type 0x{token:X2}.")
                    );
            }
        }
    }

    public void Dispose()
    {
        if (_assembly is { } assembly)
        {
            _assembly = null;
            DatabaseBuffers.Return(assembly);
        }
    }

    private ValueTask EnsureAsync(int count) => _packets.EnsureAsync(count, _deadline, _cancellationToken);

    private ValueTask EnsureMoreAsync(long count)
    {
        long needed = _cursor + count;
        if (needed > int.MaxValue)
        {
            throw Malformed(Token, "a declared size overflows");
        }

        return EnsureAsync((int)needed);
    }

    private void ReadDone(ReadOnlySpan<byte> bytes) =>
        Done = new DoneToken(
            bytes[0],
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]),
            (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes[5..])
        );

    // Decodes a token whose body follows a 2-byte length; false for a token the reader skips (ENVCHANGE type 19).
    private bool ReadLengthPrefixed(byte token, ReadOnlySpan<byte> body)
    {
        int position = 0;
        switch (token)
        {
            case TokenType.LoginAck:
                Need(token, body, position, 5);
                byte loginInterface = body[0];
                uint tdsVersion = BinaryPrimitives.ReadUInt32BigEndian(body[1..]);
                position = 5;
                string program = BVarChar(token, body, ref position);
                Need(token, body, position, 4);
                LoginAck = new LoginAck(
                    loginInterface,
                    tdsVersion,
                    program,
                    body[position],
                    body[position + 1],
                    BinaryPrimitives.ReadUInt16BigEndian(body[(position + 2)..])
                );
                return true;
            case TokenType.EnvChange:
                return ReadEnvChange(body);
            case TokenType.Error:
            case TokenType.Info:
                Need(token, body, position, 6);
                int number = BinaryPrimitives.ReadInt32LittleEndian(body);
                byte state = body[4];
                byte errorClass = body[5];
                position = 6;
                string message = UsVarChar(token, body, ref position);
                string server = BVarChar(token, body, ref position);
                string procedure = BVarChar(token, body, ref position);
                Need(token, body, position, 4);
                Message = new ErrorToken(
                    number,
                    state,
                    errorClass,
                    message,
                    server,
                    procedure,
                    BinaryPrimitives.ReadInt32LittleEndian(body[position..])
                );
                return true;
            case TokenType.Sspi:
                _sideOffset = 3;
                _sideLength = body.Length;
                return true;
            default:
                return true;
        }
    }

    private bool ReadEnvChange(ReadOnlySpan<byte> body)
    {
        const byte token = TokenType.EnvChange;
        Need(token, body, 0, 1);
        byte type = body[0];
        int position = 1;
        switch (type)
        {
            case EnvChangeType.Database:
            case EnvChangeType.Language:
            case EnvChangeType.CharacterSet:
            case EnvChangeType.PacketSize:
            case EnvChangeType.UnicodeSortLocale:
            case EnvChangeType.UnicodeComparisonFlags:
            case EnvChangeType.MirroringPartner:
                string newText = BVarChar(token, body, ref position);
                string oldText = BVarChar(token, body, ref position);
                EnvChange = new EnvChange(type, newText, oldText, 0, 0, null);
                return true;
            case EnvChangeType.UserInstance:
                BVarChar(token, body, ref position);
                BVarChar(token, body, ref position);
                return false;
            case EnvChangeType.Collation:
                ReadOnlySpan<byte> newCollation = BVarByte(token, body, ref position);
                ReadOnlySpan<byte> oldCollation = BVarByte(token, body, ref position);
                if (newCollation.Length is not (0 or Collation.Size) || oldCollation.Length is not (0 or Collation.Size))
                {
                    throw Malformed(token, "a collation is not 5 bytes");
                }

                EnvChange = new EnvChange(
                    type,
                    null,
                    null,
                    0,
                    0,
                    newCollation.IsEmpty
                        ? null
                        : new Collation(BinaryPrimitives.ReadUInt32LittleEndian(newCollation), newCollation[4])
                );
                return true;
            case EnvChangeType.BeginTransaction:
            case EnvChangeType.CommitTransaction:
            case EnvChangeType.RollbackTransaction:
            case EnvChangeType.TransactionEnded:
            case EnvChangeType.ResetAck:
                long newDescriptor = Descriptor(BVarByte(token, body, ref position));
                long oldDescriptor = Descriptor(BVarByte(token, body, ref position));
                EnvChange = new EnvChange(type, null, null, newDescriptor, oldDescriptor, null);
                return true;
            case EnvChangeType.EnlistDtcTransaction:
            case EnvChangeType.DefectTransaction:
            case EnvChangeType.PromoteTransaction:
            case EnvChangeType.TransactionManagerAddress:
            case EnvChangeType.Routing:
                EnvChange = new EnvChange(type, null, null, 0, 0, null);
                return true;
            default:
                throw Malformed(token, string.Create(CultureInfo.InvariantCulture, $"unknown type {type}"));
        }
    }

    private static long Descriptor(ReadOnlySpan<byte> value) =>
        value.Length switch
        {
            0 => 0,
            8 => BinaryPrimitives.ReadInt64LittleEndian(value),
            _ => throw Malformed(TokenType.EnvChange, "a transaction descriptor is not 8 bytes"),
        };

    private async ValueTask ReadFeatureExtAckAsync()
    {
        _cursor = 1;
        long total = 0;
        while (true)
        {
            await EnsureMoreAsync(1).ConfigureAwait(false);
            if (_packets.Payload[_cursor] == 0xFF)
            {
                _cursor++;
                break;
            }

            await EnsureMoreAsync(5).ConfigureAwait(false);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(_packets.Payload[(_cursor + 1)..]);
            total += 5L + length;
            if (total > SideTokenCap)
            {
                throw SideCapExceeded(TokenType.FeatureExtAck, total);
            }

            await EnsureMoreAsync(5 + length).ConfigureAwait(false);
            _cursor += 5 + (int)length;
        }

        _sideOffset = 1;
        _sideLength = _cursor - 1;
        _pending = _cursor;
    }

    private async ValueTask ReadColMetadataAsync()
    {
        await EnsureAsync(3).ConfigureAwait(false);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[1..]);
        _packets.Advance(3);
        if (count == 0xFFFF)
        {
            count = 0;
        }

        if (count > _limits.MaxColumns)
        {
            throw LimitExceeded("MaxColumns", _limits.MaxColumns, (ulong)count, TokenType.ColMetadata, "columns");
        }

        var columns = new ColumnMetadata[count];
        for (int i = 0; i < count; i++)
        {
            _cursor = 0;
            columns[i] = await ReadColumnAsync(TokenType.ColMetadata, withName: true).ConfigureAwait(false);
            _packets.Advance(_cursor);
        }

        _cursor = 0;
        _columns = columns;
        if (_offsets.Length != count)
        {
            _offsets = new int[count];
            _lengths = new int[count];
            _inAssembly = new bool[count];
            _nullBitmap = new byte[(count + 7) / 8];
        }
    }

    // Reads USERTYPE, FLAGS, TYPE_INFO, the table name of TEXT, NTEXT and IMAGE, and with withName the column name,
    // from the cursor on.
    private async ValueTask<ColumnMetadata> ReadColumnAsync(byte token, bool withName)
    {
        await EnsureMoreAsync(7).ConfigureAwait(false);
        ReadOnlySpan<byte> head = _packets.Payload[_cursor..];
        uint userType = BinaryPrimitives.ReadUInt32LittleEndian(head);
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(head[4..]);
        byte type = head[6];
        _cursor += 7;
        int fixedSize = ColumnMetadata.FixedSizeOf(type);
        int length = fixedSize;
        byte precision = 0;
        byte scale = 0;
        Collation? collation = null;
        if (fixedSize < 0)
        {
            if (!ColumnMetadata.HasLength(type))
            {
                throw Malformed(token, string.Create(CultureInfo.InvariantCulture, $"unknown data type 0x{type:X2}"));
            }

            switch (type)
            {
                case ColumnMetadata.DateN:
                    length = 3;
                    break;
                case ColumnMetadata.TimeN:
                case ColumnMetadata.DateTime2N:
                case ColumnMetadata.DateTimeOffsetN:
                    await EnsureMoreAsync(1).ConfigureAwait(false);
                    scale = _packets.Payload[_cursor++];
                    if (scale > 7)
                    {
                        throw Malformed(token, string.Create(CultureInfo.InvariantCulture, $"a time scale of {scale}"));
                    }

                    break;
                case ColumnMetadata.Text:
                case ColumnMetadata.NText:
                case ColumnMetadata.Image:
                case ColumnMetadata.Variant:
                    await EnsureMoreAsync(4).ConfigureAwait(false);
                    length = BinaryPrimitives.ReadInt32LittleEndian(_packets.Payload[_cursor..]);
                    _cursor += 4;
                    break;
                case ColumnMetadata.BigVarBinary:
                case ColumnMetadata.BigVarChar:
                case ColumnMetadata.BigBinary:
                case ColumnMetadata.BigChar:
                case ColumnMetadata.NVarChar:
                case ColumnMetadata.NChar:
                case ColumnMetadata.Udt:
                    await EnsureMoreAsync(2).ConfigureAwait(false);
                    length = BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[_cursor..]);
                    _cursor += 2;
                    break;
                case ColumnMetadata.Xml:
                    await EnsureMoreAsync(1).ConfigureAwait(false);
                    byte schemaPresent = _packets.Payload[_cursor++];
                    if (schemaPresent > 1)
                    {
                        throw Malformed(token, "the XML schema flag is not 0 or 1");
                    }

                    if (schemaPresent == 1)
                    {
                        await SkipVarCharAsync(wide: false).ConfigureAwait(false);
                        await SkipVarCharAsync(wide: false).ConfigureAwait(false);
                        await SkipVarCharAsync(wide: true).ConfigureAwait(false);
                    }

                    length = ColumnMetadata.MaxLength;
                    break;
                default:
                    await EnsureMoreAsync(1).ConfigureAwait(false);
                    length = _packets.Payload[_cursor++];
                    if (
                        type
                        is ColumnMetadata.DecimalN
                            or ColumnMetadata.NumericN
                            or ColumnMetadata.Decimal
                            or ColumnMetadata.Numeric
                    )
                    {
                        await EnsureMoreAsync(2).ConfigureAwait(false);
                        precision = _packets.Payload[_cursor];
                        scale = _packets.Payload[_cursor + 1];
                        _cursor += 2;
                    }

                    break;
            }

            if (ColumnMetadata.HasCollation(type))
            {
                await EnsureMoreAsync(Collation.Size).ConfigureAwait(false);
                ReadOnlySpan<byte> bytes = _packets.Payload.Slice(_cursor, Collation.Size);
                collation = new Collation(BinaryPrimitives.ReadUInt32LittleEndian(bytes), bytes[4]);
                _cursor += Collation.Size;
            }

            if (type == ColumnMetadata.Udt)
            {
                await SkipVarCharAsync(wide: false).ConfigureAwait(false);
                await SkipVarCharAsync(wide: false).ConfigureAwait(false);
                await SkipVarCharAsync(wide: false).ConfigureAwait(false);
                await SkipVarCharAsync(wide: true).ConfigureAwait(false);
            }

            if (type is ColumnMetadata.Text or ColumnMetadata.NText or ColumnMetadata.Image)
            {
                await EnsureMoreAsync(1).ConfigureAwait(false);
                int parts = _packets.Payload[_cursor++];
                for (int part = 0; part < parts; part++)
                {
                    await SkipVarCharAsync(wide: true).ConfigureAwait(false);
                }
            }
        }

        string name = "";
        if (withName)
        {
            await EnsureMoreAsync(1).ConfigureAwait(false);
            int characters = _packets.Payload[_cursor];
            await EnsureMoreAsync(1 + 2 * characters).ConfigureAwait(false);
            name = Encoding.Unicode.GetString(_packets.Payload.Slice(_cursor + 1, 2 * characters));
            _cursor += 1 + 2 * characters;
        }

        return new ColumnMetadata(
            type,
            length,
            precision,
            scale,
            collation,
            name,
            flags,
            userType,
            ColumnMetadata.FramingOf(type, length),
            fixedSize
        );
    }

    // Skips a B_VARCHAR (1-byte character count) or, wide, a US_VARCHAR (2-byte count) at the cursor. The characters
    // are stepped past a slice at a time, so a column's skipped names (255 table-name parts of 65,535 characters) never
    // have to sit in the read buffer together; the cursor restarts at 0 after it.
    private async ValueTask SkipVarCharAsync(bool wide)
    {
        int prefix = wide ? 2 : 1;
        await EnsureMoreAsync(prefix).ConfigureAwait(false);
        int characters = wide ? BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[_cursor..]) : _packets.Payload[_cursor];
        _cursor += prefix;
        await SkipAsync(2 * characters).ConfigureAwait(false);
    }

    private async ValueTask SkipAsync(int count)
    {
        while (count > 0)
        {
            if (_packets.Payload.Length == _cursor)
            {
                await EnsureMoreAsync(1).ConfigureAwait(false);
            }

            int take = Math.Min(count, _packets.Payload.Length - _cursor);
            _packets.Advance(_cursor + take);
            _cursor = 0;
            count -= take;
        }

        _packets.Advance(_cursor);
        _cursor = 0;
    }

    private async ValueTask ReadRowAsync(byte token)
    {
        _rowToken = token;
        _cursor = 1;
        _spilled = false;
        _assemblyUsed = 0;
        _rowBytes = 0;
        int count = _columns.Length;
        bool nullBitmap = token == TokenType.NbcRow;
        if (nullBitmap)
        {
            await EnsureMoreAsync(_nullBitmap.Length).ConfigureAwait(false);
            _packets.Payload.Slice(_cursor, _nullBitmap.Length).CopyTo(_nullBitmap);
            _cursor += _nullBitmap.Length;
        }

        for (int i = 0; i < count; i++)
        {
            if (nullBitmap && (_nullBitmap[i >> 3] & (1 << (i & 7))) != 0)
            {
                _lengths[i] = -1;
                continue;
            }

            await ReadFieldAsync(i).ConfigureAwait(false);
        }

        _pending = _cursor;
    }

    private async ValueTask ReadFieldAsync(int ordinal)
    {
        ColumnMetadata column = _columns[ordinal];
        switch (column.Framing)
        {
            case ValueFraming.Fixed:
                await TakeAsync(ordinal, column.FixedSize).ConfigureAwait(false);
                return;
            case ValueFraming.ByteLength:
                await EnsureMoreAsync(1).ConfigureAwait(false);
                int byteLength = _packets.Payload[_cursor++];
                await TakeOrNullAsync(ordinal, byteLength, byteLength == 0).ConfigureAwait(false);
                return;
            case ValueFraming.UShortLength:
                await EnsureMoreAsync(2).ConfigureAwait(false);
                int shortLength = BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[_cursor..]);
                _cursor += 2;
                await TakeOrNullAsync(ordinal, shortLength, shortLength == 0xFFFF).ConfigureAwait(false);
                return;
            case ValueFraming.Text:
                await EnsureMoreAsync(1).ConfigureAwait(false);
                int pointerLength = _packets.Payload[_cursor++];
                if (pointerLength == 0)
                {
                    await TakeOrNullAsync(ordinal, 0, isNull: true).ConfigureAwait(false);
                    return;
                }

                await EnsureMoreAsync(pointerLength + 8 + 4).ConfigureAwait(false);
                _cursor += pointerLength + 8;
                await TakeLongAsync(ordinal).ConfigureAwait(false);
                return;
            case ValueFraming.Variant:
                await EnsureMoreAsync(4).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt32LittleEndian(_packets.Payload[_cursor..]) == 0)
                {
                    _cursor += 4;
                    await TakeOrNullAsync(ordinal, 0, isNull: true).ConfigureAwait(false);
                    return;
                }

                await TakeLongAsync(ordinal).ConfigureAwait(false);
                return;
            default:
                await ReadPlpAsync(ordinal).ConfigureAwait(false);
                return;
        }
    }

    // Reads a 4-byte length at the cursor and the value it declares.
    private async ValueTask TakeLongAsync(int ordinal)
    {
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(_packets.Payload[_cursor..]);
        _cursor += 4;
        CheckField(declared);
        await TakeAsync(ordinal, (int)declared).ConfigureAwait(false);
    }

    private ValueTask TakeOrNullAsync(int ordinal, int length, bool isNull)
    {
        if (!isNull)
        {
            return TakeAsync(ordinal, length);
        }

        _lengths[ordinal] = -1;
        if (_spilled)
        {
            _packets.Advance(_cursor);
            _cursor = 0;
        }

        return ValueTask.CompletedTask;
    }

    // Locates the next `length` value bytes at the cursor: in place while the row fits MaxInPlaceRowBytes, otherwise
    // copied to the side buffer, the row spilling first.
    private async ValueTask TakeAsync(int ordinal, int length)
    {
        CheckField((uint)length);
        AddToRow(length);
        if (!_spilled && (long)_cursor + length <= MaxInPlaceRowBytes)
        {
            await EnsureMoreAsync(length).ConfigureAwait(false);
            _offsets[ordinal] = _cursor;
            _lengths[ordinal] = length;
            _inAssembly[ordinal] = false;
            _cursor += length;
            return;
        }

        if (!_spilled)
        {
            Spill(ordinal);
        }

        _offsets[ordinal] = await CopyToAssemblyAsync(length).ConfigureAwait(false);
        _lengths[ordinal] = length;
        _inAssembly[ordinal] = true;
    }

    // Copies `count` value bytes at the cursor to the side buffer a slice at a time, so the read buffer never has to
    // hold them whole, and returns where they start there.
    private async ValueTask<int> CopyToAssemblyAsync(long count)
    {
        int start = _assemblyUsed;
        while (count > 0)
        {
            if (_packets.Payload.Length == _cursor)
            {
                await EnsureMoreAsync(1).ConfigureAwait(false);
            }

            int take = (int)Math.Min(count, _packets.Payload.Length - _cursor);
            Append(_packets.Payload.Slice(_cursor, take));
            _packets.Advance(_cursor + take);
            _cursor = 0;
            count -= take;
        }

        _packets.Advance(_cursor);
        _cursor = 0;
        return start;
    }

    private async ValueTask ReadPlpAsync(int ordinal)
    {
        if (!_spilled)
        {
            Spill(ordinal);
        }

        await EnsureMoreAsync(8).ConfigureAwait(false);
        ulong total = BinaryPrimitives.ReadUInt64LittleEndian(_packets.Payload[_cursor..]);
        _cursor += 8;
        if (total == PlpNull)
        {
            await TakeOrNullAsync(ordinal, 0, isNull: true).ConfigureAwait(false);
            return;
        }

        bool unknown = total == PlpUnknownLength;
        if (!unknown)
        {
            CheckField(total);
            AddToRow((long)total);
            EnsureAssembly(_assemblyUsed + (int)total);
        }

        int start = _assemblyUsed;
        long sum = 0;
        while (true)
        {
            await EnsureMoreAsync(4).ConfigureAwait(false);
            uint chunk = BinaryPrimitives.ReadUInt32LittleEndian(_packets.Payload[_cursor..]);
            _cursor += 4;
            if (chunk == 0)
            {
                break;
            }

            sum += chunk;
            CheckField((ulong)sum);
            if (unknown)
            {
                AddToRow(chunk);
            }
            else if ((ulong)sum > total)
            {
                throw Malformed(_rowToken, "PLP chunks exceed their declared total");
            }

            await CopyToAssemblyAsync(chunk).ConfigureAwait(false);
        }

        if (!unknown && (ulong)sum != total)
        {
            throw Malformed(_rowToken, "PLP chunks fall short of their declared total");
        }

        _packets.Advance(_cursor);
        _cursor = 0;
        _offsets[ordinal] = start;
        _lengths[ordinal] = (int)sum;
        _inAssembly[ordinal] = true;
    }

    // Moves the values of the fields read so far into the side buffer and steps the read buffer past the row. Only value
    // bytes move, never the token byte, null bitmap or length prefixes, so the side buffer stays within MaxRowBytes.
    private void Spill(int ordinal)
    {
        ReadOnlySpan<byte> row = _packets.Payload[.._cursor];
        EnsureAssembly((int)_rowBytes);
        _assemblyUsed = 0;
        for (int i = 0; i < ordinal; i++)
        {
            if (_lengths[i] >= 0)
            {
                _offsets[i] = Append(row.Slice(_offsets[i], _lengths[i]));
            }

            _inAssembly[i] = true;
        }

        _packets.Advance(_cursor);
        _cursor = 0;
        _spilled = true;
    }

    private int Append(ReadOnlySpan<byte> bytes)
    {
        EnsureAssembly(_assemblyUsed + bytes.Length);
        int at = _assemblyUsed;
        bytes.CopyTo(_assembly.AsSpan(at));
        _assemblyUsed += bytes.Length;
        return at;
    }

    private void EnsureAssembly(int needed)
    {
        int current = _assembly?.Length ?? 0;
        if (current >= needed)
        {
            return;
        }

        byte[] grown = DatabaseBuffers.Rent(Math.Max(needed, (int)Math.Min(2L * current, _limits.MaxRowBytes)));
        if (_assembly is { } old)
        {
            old.AsSpan(0, _assemblyUsed).CopyTo(grown);
            DatabaseBuffers.Return(old);
        }

        _assembly = grown;
    }

    private void CheckField(ulong declared)
    {
        if (declared > (ulong)_limits.MaxFieldBytes)
        {
            throw LimitExceeded("MaxFieldBytes", _limits.MaxFieldBytes, declared, _rowToken);
        }
    }

    private void AddToRow(long length)
    {
        _rowBytes += length;
        if (_rowBytes > _limits.MaxRowBytes)
        {
            throw LimitExceeded("MaxRowBytes", _limits.MaxRowBytes, (ulong)_rowBytes, _rowToken);
        }
    }

    // RETURNVALUE: ordinal, name, status, then a column's type and its value, which the reader steps over.
    private async ValueTask ReadReturnValueAsync()
    {
        _rowToken = TokenType.ReturnValue;
        _cursor = 1;
        await EnsureMoreAsync(2).ConfigureAwait(false);
        ReturnValueOrdinal = BinaryPrimitives.ReadUInt16LittleEndian(_packets.Payload[_cursor..]);
        _cursor += 2;
        await SkipVarCharAsync(wide: false).ConfigureAwait(false);
        _cursor += 1;
        ColumnMetadata column = await ReadColumnAsync(TokenType.ReturnValue, withName: false).ConfigureAwait(false);
        _packets.Advance(_cursor);
        _cursor = 0;
        ColumnMetadata[] columns = _columns;
        int[] offsets = _offsets;
        int[] lengths = _lengths;
        bool[] inAssembly = _inAssembly;
        try
        {
            _columns = [column];
            _offsets = [0];
            _lengths = [0];
            _inAssembly = [false];
            _spilled = true;
            _assemblyUsed = 0;
            _rowBytes = 0;
            await ReadFieldAsync(0).ConfigureAwait(false);
            _packets.Advance(_cursor);
            _cursor = 0;
        }
        finally
        {
            _columns = columns;
            _offsets = offsets;
            _lengths = lengths;
            _inAssembly = inAssembly;
        }
    }

    private static void Need(byte token, ReadOnlySpan<byte> body, int position, int count)
    {
        if (body.Length - position < count)
        {
            throw Malformed(token, "it is cut short");
        }
    }

    private static string BVarChar(byte token, ReadOnlySpan<byte> body, ref int position)
    {
        Need(token, body, position, 1);
        int bytes = 2 * body[position];
        Need(token, body, position + 1, bytes);
        string text = Encoding.Unicode.GetString(body.Slice(position + 1, bytes));
        position += 1 + bytes;
        return text;
    }

    private static string UsVarChar(byte token, ReadOnlySpan<byte> body, ref int position)
    {
        Need(token, body, position, 2);
        int bytes = 2 * BinaryPrimitives.ReadUInt16LittleEndian(body[position..]);
        Need(token, body, position + 2, bytes);
        string text = Encoding.Unicode.GetString(body.Slice(position + 2, bytes));
        position += 2 + bytes;
        return text;
    }

    private static ReadOnlySpan<byte> BVarByte(byte token, ReadOnlySpan<byte> body, ref int position)
    {
        Need(token, body, position, 1);
        int length = body[position];
        Need(token, body, position + 1, length);
        ReadOnlySpan<byte> value = body.Slice(position + 1, length);
        position += 1 + length;
        return value;
    }

    private static DatabaseProtocolException Malformed(byte token, string fault) =>
        new($"The server sent a malformed {TokenType.Name(token)} token: {fault}.");

    private static DatabaseProtocolException LimitExceeded(
        string property,
        int value,
        ulong declared,
        byte token,
        string unit = "bytes"
    ) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{property} is {value}; the server declared {declared} {unit} in a {TokenType.Name(token)} token."
            )
        );

    private static DatabaseProtocolException SideCapExceeded(byte token, long declared) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"A {TokenType.Name(token)} token is capped at 64 KiB ({SideTokenCap} bytes); the server declared {declared} bytes."
            )
        );
}
