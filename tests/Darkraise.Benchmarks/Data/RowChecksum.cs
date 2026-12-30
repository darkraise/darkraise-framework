using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace Darkraise.Benchmarks.Data;

public struct RowChecksum
{
    private const ulong OffsetBasis = 0xcbf29ce484222325;
    private const ulong Prime = 0x100000001b3;

    // Holds the hash XOR the offset basis, so default(RowChecksum) and new RowChecksum() both start at the basis.
    private ulong _state;

    private ulong Hash
    {
        readonly get => _state ^ OffsetBasis;
        set => _state = value ^ OffsetBasis;
    }

    public void Add(long? value)
    {
        if (!Present(value.HasValue))
            return;
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value.GetValueOrDefault());
        Mix(bytes);
    }

    public void Add(int? value) => Add((long?)value);

    public void Add(bool? value) => Add(value.HasValue ? (value.Value ? 1L : 0L) : null);

    public void Add(double? value) => Add(value.HasValue ? BitConverter.DoubleToInt64Bits(value.Value) : null);

    public void Add(decimal? value)
    {
        if (!Present(value.HasValue))
            return;
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value.GetValueOrDefault(), bits);
        UInt128 mantissa = ((UInt128)(uint)bits[2] << 64) | ((UInt128)(uint)bits[1] << 32) | (uint)bits[0];
        int scale = (bits[3] >> 16) & 0xFF;
        bool negative = bits[3] < 0;
        while (scale > 0 && mantissa % 10 == 0)
        {
            mantissa /= 10;
            scale--;
        }

        if (mantissa == 0)
            negative = false;
        Span<byte> bytes = stackalloc byte[14];
        bytes[0] = negative ? (byte)1 : (byte)0;
        bytes[1] = (byte)scale;
        Span<byte> integer = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(integer, mantissa);
        integer[4..].CopyTo(bytes[2..]);
        Mix(bytes);
    }

    public void Add(string? value)
    {
        if (!Present(value is not null))
            return;
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, Encoding.UTF8.GetByteCount(value!));
        Mix(length);
        Span<byte> chunk = stackalloc byte[256];
        ReadOnlySpan<char> rest = value;
        while (!rest.IsEmpty)
        {
            Utf8.FromUtf16(rest, chunk, out int read, out int written, replaceInvalidSequences: true, isFinalBlock: true);
            Mix(chunk[..written]);
            rest = rest[read..];
        }
    }

    public void Add(DateTime? value) => Add(value.HasValue ? value.Value.Ticks : null);

    public void Add(Guid? value)
    {
        if (!Present(value.HasValue))
            return;
        Span<byte> bytes = stackalloc byte[16];
        value.GetValueOrDefault().TryWriteBytes(bytes, bigEndian: true, out _);
        Mix(bytes);
    }

    // Mixed eight bytes at a time: byte by byte, hashing the arrays of orm.blob would take as long as loading them.
    public void Add(byte[]? value)
    {
        if (!Present(value is not null))
            return;
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, value!.Length);
        Mix(length);
        ReadOnlySpan<byte> rest = value;
        ulong hash = Hash;
        for (; rest.Length >= sizeof(ulong); rest = rest[sizeof(ulong)..])
            hash = unchecked((hash ^ BinaryPrimitives.ReadUInt64LittleEndian(rest)) * Prime);
        Hash = hash;
        Mix(rest);
    }

    public void AddCustomer(BenchCustomer row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Add(row.Id);
        Add(row.Name);
        Add(row.Email);
        Add(row.Country);
        Add(row.IsActive);
        Add(row.Visits);
        Add(row.Balance);
        Add(row.Score);
        Add(row.Created);
        Add(row.ExternalId);
        Add(row.Notes);
    }

    public void AddSummary(CustomerSummary row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Add(row.Id);
        Add(row.Name);
        Add(row.Balance);
    }

    public void AddWide(
        long id,
        string name,
        bool isActive,
        int visits,
        decimal balance,
        double score,
        DateTime created,
        Guid externalId
    )
    {
        Add(id);
        Add(name);
        Add(isActive);
        Add(visits);
        Add(balance);
        Add(score);
        Add(created);
        Add(externalId);
    }

    public void AddBlob(BenchBlob row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Add(row.Id);
        Add(row.Content);
    }

    public readonly string ToHex() => Hash.ToString("x16", CultureInfo.InvariantCulture);

    public static string Expected(string operation, string optionsJson)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(optionsJson);
        using JsonDocument options = JsonDocument.Parse(optionsJson);
        JsonElement root = options.RootElement;
        var checksum = new RowChecksum();
        switch (operation)
        {
            case "orm.coldstart":
                checksum.AddCustomer(BenchDataset.Row((int)BenchDataset.Key(0) - 1));
                break;
            case "orm.bykey" or "driver.bykey":
                for (int i = 0; i < Option(root, "lookups"); i++)
                    checksum.AddCustomer(BenchDataset.Row((int)BenchDataset.Key(i) - 1));
                break;
            case "orm.list" or "orm.list-tracked" or "driver.list" or "orm.projection" or "orm.projection-wide":
                int rows = Option(root, "rows");
                for (int q = 0; q < Option(root, "queries"); q++)
                {
                    long last = Math.Min(BenchDataset.Start(q) + rows - 1, BenchDataset.RowCount);
                    for (long id = BenchDataset.Start(q); id <= last; id++)
                    {
                        BenchCustomer row = BenchDataset.Row((int)id - 1);
                        if (operation == "orm.projection")
                            checksum.AddSummary(new CustomerSummary(row.Id, row.Name, row.Balance));
                        else if (operation == "orm.projection-wide")
                            checksum.AddWide(
                                row.Id,
                                row.Name,
                                row.IsActive,
                                row.Visits,
                                row.Balance,
                                row.Score,
                                row.Created,
                                row.ExternalId
                            );
                        else
                            checksum.AddCustomer(row);
                    }
                }

                break;
            case "orm.page":
                AddPages(ref checksum, Option(root, "pageSize"), Option(root, "pages"));
                break;
            case "orm.insert" or "driver.insert":
                int batch = Option(root, "batch");
                for (int b = 0; b < Option(root, "batches"); b++)
                {
                    for (int k = 0; k < batch; k++)
                        checksum.AddCustomer(BenchDataset.InsertRow(b, k));
                }

                break;
            case "orm.update":
                for (int i = 0; i < Option(root, "batches") * Option(root, "batch"); i++)
                    checksum.AddCustomer(BenchDataset.UpdatedRow(i));
                break;
            case "orm.blob":
                BenchBlob[] blobs = [.. Enumerable.Range(0, Option(root, "rows")).Select(BenchDataset.Blob)];
                for (int q = 0; q < Option(root, "queries"); q++)
                {
                    foreach (BenchBlob blob in blobs)
                        checksum.AddBlob(blob);
                }

                break;
            default:
                throw new ArgumentException("unknown operation " + operation, nameof(operation));
        }

        return checksum.ToHex();
    }

    private static void AddPages(ref RowChecksum checksum, int pageSize, int pages)
    {
        var byCountry = new Dictionary<string, List<BenchCustomer>>(StringComparer.Ordinal);
        for (int i = 0; i < BenchDataset.RowCount; i++)
        {
            BenchCustomer row = BenchDataset.Row(i);
            if (!row.IsActive)
                continue;
            if (!byCountry.TryGetValue(row.Country, out List<BenchCustomer>? list))
                byCountry[row.Country] = list = [];
            list.Add(row);
        }

        foreach (List<BenchCustomer> list in byCountry.Values)
            list.Sort(static (a, b) => b.Created != a.Created ? b.Created.CompareTo(a.Created) : a.Id.CompareTo(b.Id));
        for (int p = 0; p < pages; p++)
        {
            (string country, int page) = BenchDataset.Page(p);
            List<BenchCustomer> list = byCountry[country];
            int end = Math.Min((page + 1) * pageSize, list.Count);
            for (int r = page * pageSize; r < end; r++)
                checksum.AddCustomer(list[r]);
        }
    }

    private static int Option(JsonElement root, string name) => root.GetProperty(name).GetInt32();

    private bool Present(bool present)
    {
        Span<byte> marker = [present ? (byte)1 : (byte)0];
        Mix(marker);
        return present;
    }

    private void Mix(ReadOnlySpan<byte> bytes)
    {
        ulong hash = Hash;
        foreach (byte b in bytes)
            hash = unchecked((hash ^ b) * Prime);
        Hash = hash;
    }
}
