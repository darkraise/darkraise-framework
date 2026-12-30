using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;

namespace Darkraise.Tests.Benchmarks;

// Acceptance tests for docs/dforge/specs/2026-11-29-data-benchmark-rows-design.md (A2 and A6), written from the spec.
// The encoder below is a second, test-local implementation of spec 3.5's row encoding; the single-value goldens were
// computed outside this repository from the same text.
public sealed class DataBenchmarkRowsAcceptance : IDisposable
{
    private const string NullChecksum = "af63bd4c8601b7df";
    private const string Utc1 = "5d8bfda6d1f58b6e";

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-acceptance-{Guid.NewGuid():N}.bin");

    public DataBenchmarkRowsAcceptance() => File.WriteAllBytes(_file, [1, 2, 3]);

    public void Dispose() => File.Delete(_file);

    private static (int Exit, string Out, string Err) Run(IReadOnlyList<BenchRow> rows, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = BenchCommand.Run(args, stdout, stderr, rows);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static BenchRow Row(string id, List<string> calls) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
            {
                calls.Add($"{id} {inputs.Count} {options} {warmup} {passes}");
                return new RowResult([2.5, 3.5], "00000000000000ff", null);
            },
            TakesOptions: true
        );

    [Fact]
    public void a2_a_registered_third_row_runs_its_own_runner_and_not_the_png_rows()
    {
        var calls = new List<string>();
        BenchRow[] rows = [Row("png.decode", calls), Row("png.encode", calls), Row("test.third", calls)];

        var (exit, output, error) = Run(
            rows,
            "run",
            "test.third",
            "--warmup",
            "1",
            "--passes",
            "2",
            "--options",
            "{\"k\":1}",
            _file
        );

        Assert.Equal(0, exit);
        Assert.Equal("", error);
        Assert.Equal(["test.third 1 {\"k\":1} 1 2"], calls);
        using JsonDocument json = JsonDocument.Parse(output);
        Assert.Equal("test.third", json.RootElement.GetProperty("row").GetString());
        Assert.Equal("00000000000000ff", json.RootElement.GetProperty("checksum").GetString());
        Assert.Equal([2.5, 3.5], json.RootElement.GetProperty("passesMs").EnumerateArray().Select(v => v.GetDouble()));

        calls.Clear();
        Assert.Equal(0, Run(rows, "run", "png.encode", "--warmup", "0", "--passes", "1", "--options", "{}", _file).Exit);
        Assert.Equal(["png.encode 1 {} 0 1"], calls);
    }

    [Fact]
    public void a2_an_id_the_registry_does_not_hold_exits_2_with_unknown_row()
    {
        var calls = new List<string>();
        BenchRow[] rows = [Row("test.only", calls)];

        var (exit, output, error) = Run(rows, "run", "png.encode", "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        Assert.Equal(2, exit);
        Assert.Equal("", output);
        Assert.Contains("unknown row", error, StringComparison.Ordinal);
        Assert.Contains("png.encode", error, StringComparison.Ordinal);
        Assert.Empty(calls);
    }

    [Fact]
    public void a2_list_prints_exactly_the_registrys_ids()
    {
        var calls = new List<string>();
        BenchRow[] rows = [Row("test.b", calls), Row("png.decode", calls), Row("test.a", calls)];

        var (exit, output, _) = Run(rows, "list");

        Assert.Equal(0, exit);
        Assert.Equal(
            ["test.b", "png.decode", "test.a"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))
        );
        Assert.Empty(calls);
        Assert.Equal("", Run([], "list").Out);

        var stdout = new StringWriter();
        Assert.Equal(0, BenchCommand.Run(["list"], stdout, new StringWriter()));
        Assert.Equal(
            [
                "png.decode",
                "png.encode",
                "png.encode.auto",
                "jpeg.decode",
                "jpeg.decode.progressive",
                "jpeg.decode.scaled8",
                "jpeg.encode",
                "jpeg.encode.progressive",
                "gif.decode",
                "gif.encode",
                "webp.decode.lossy",
                "webp.decode.lossless",
                "webp.decode.alpha",
                "webp.decode.anim",
                "webp.encode.lossy",
                "webp.encode.lossless",
                "bmp.decode",
                "bmp.encode",
                "tga.decode",
                "tga.encode",
                "pnm.decode",
                "pnm.encode",
                "qoi.decode",
                "qoi.encode",
                "resample.lanczos3.down",
                "resample.bicubic.down.linear",
                "resample.mitchell.up",
                "colour.rgb.matrix",
                "colour.cmyk.table",
                "colour.rgb.table16",
                "serve.jpeg.tiers",
                "avif.encode.s6",
                "avif.encode.s9",
                "avif.decode",
                "jbig2.generic",
                "jbig2.symbol",
                "jbig2.mmr",
                "raw.dng-ahd",
                "raw.cr3",
                "raw.raf",
                "raw.nef",
                "heic.encode.slow",
                "heic.encode.fast",
                "jpeg2000.decode.lossless",
                "jpeg2000.decode.lossy",
                "jpeg2000.encode.lossless",
                "jxl.encode.lossless.e3",
                "jxl.encode.lossless.e7",
                "jxl.recompress",
                "jxl.encode.d1.e3",
                "jxl.encode.d1.e5",
                "jxl.encode.d1.e7",
                "jxl.decode.lossless",
                "jxl.decode.d1",
                "tiff.decode.lzw",
                "tiff.decode.onebit",
                "data.postgres.driver.bykey",
                "data.postgres.driver.list",
                "data.postgres.driver.insert",
                "data.mysql.driver.bykey",
                "data.mysql.driver.list",
                "data.mysql.driver.insert",
                "data.sqlserver.driver.bykey",
                "data.sqlserver.driver.list",
                "data.sqlserver.driver.insert",
                "data.postgres.orm.coldstart",
                "data.postgres.orm.bykey",
                "data.postgres.orm.list",
                "data.postgres.orm.list-tracked",
                "data.postgres.orm.page",
                "data.postgres.orm.projection",
                "data.postgres.orm.insert",
                "data.postgres.orm.update",
                "data.postgres.orm.projection-wide",
                "data.postgres.orm.blob",
                "data.mysql.orm.coldstart",
                "data.mysql.orm.bykey",
                "data.mysql.orm.list",
                "data.mysql.orm.list-tracked",
                "data.mysql.orm.page",
                "data.mysql.orm.projection",
                "data.mysql.orm.insert",
                "data.mysql.orm.update",
                "data.mysql.orm.projection-wide",
                "data.mysql.orm.blob",
                "data.sqlserver.orm.coldstart",
                "data.sqlserver.orm.bykey",
                "data.sqlserver.orm.list",
                "data.sqlserver.orm.list-tracked",
                "data.sqlserver.orm.page",
                "data.sqlserver.orm.projection",
                "data.sqlserver.orm.insert",
                "data.sqlserver.orm.update",
                "data.sqlserver.orm.projection-wide",
                "data.sqlserver.orm.blob",
                "remote.connect-ed25519",
                "remote.connect-mlkem",
                "remote.sftp-download-aes256gcm",
                "remote.sftp-upload-aes256gcm",
                "remote.sftp-download-chacha20",
                "remote.sftp-upload-chacha20",
                "remote.keystroke",
                "remote.channels",
                "remote.rekey-curve25519",
                "remote.rekey-mlkem",
                "remote.rekey-nistp256",
            ],
            stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))
        );
    }

    // A second implementation of spec 3.5: FNV-1a 64 over 0x00 for null, or 0x01 and the value's bytes.
    private sealed class Encoder
    {
        private ulong _hash = 0xcbf29ce484222325;

        public string Hex => _hash.ToString("x16", CultureInfo.InvariantCulture);

        private void Bytes(params byte[] bytes)
        {
            foreach (byte b in bytes)
                _hash = unchecked((_hash ^ b) * 0x100000001b3UL);
        }

        private bool Present(bool present)
        {
            Bytes(present ? (byte)1 : (byte)0);
            return present;
        }

        private static byte[] Big(long value)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            return bytes;
        }

        public Encoder Long(long? v) => Present(v.HasValue) ? Do(() => Bytes(Big(v!.Value))) : this;

        public Encoder Bool(bool v) => Long(v ? 1 : 0);

        public Encoder Double(double? v) =>
            Present(v.HasValue) ? Do(() => Bytes(Big(BitConverter.DoubleToInt64Bits(v!.Value)))) : this;

        public Encoder Time(DateTime? v) => Long(v?.Ticks);

        public Encoder Guid(Guid? v) => Present(v.HasValue) ? Do(() => Bytes(v!.Value.ToByteArray(bigEndian: true))) : this;

        public Encoder Text(string? v)
        {
            if (!Present(v is not null))
                return this;
            byte[] utf8 = Encoding.UTF8.GetBytes(v!);
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, utf8.Length);
            Bytes(length);
            Bytes(utf8);
            return this;
        }

        public Encoder Decimal(decimal? v)
        {
            if (!Present(v.HasValue))
                return this;
            int[] bits = decimal.GetBits(v!.Value);
            int scale = (bits[3] >> 16) & 0xFF;
            UInt128 mantissa = ((UInt128)(uint)bits[2] << 64) | ((UInt128)(uint)bits[1] << 32) | (uint)bits[0];
            while (scale > 0 && mantissa % 10 == 0)
            {
                mantissa /= 10;
                scale--;
            }

            Bytes(bits[3] < 0 ? (byte)1 : (byte)0, (byte)scale);
            var big = new byte[16];
            BinaryPrimitives.WriteUInt128BigEndian(big, mantissa);
            Bytes(big[4..]);
            return this;
        }

        public Encoder Customer(BenchCustomer c) =>
            Long(c.Id)
                .Text(c.Name)
                .Text(c.Email)
                .Text(c.Country)
                .Bool(c.IsActive)
                .Long(c.Visits)
                .Decimal(c.Balance)
                .Double(c.Score)
                .Time(c.Created)
                .Guid(c.ExternalId)
                .Text(c.Notes);

        public Encoder Summary(BenchCustomer c) => Long(c.Id).Text(c.Name).Decimal(c.Balance);

        public Encoder Wide(BenchCustomer c) =>
            Long(c.Id)
                .Text(c.Name)
                .Bool(c.IsActive)
                .Long(c.Visits)
                .Decimal(c.Balance)
                .Double(c.Score)
                .Time(c.Created)
                .Guid(c.ExternalId);

        // An array's bytes are mixed as whole little-endian eights, a rest byte by byte.
        public Encoder Blob(BenchBlob b)
        {
            Long(b.Id);
            Bytes(1, (byte)(b.Content.Length >> 24), (byte)(b.Content.Length >> 16), (byte)(b.Content.Length >> 8));
            Bytes((byte)b.Content.Length);
            int whole = b.Content.Length / 8 * 8;
            for (int at = 0; at < whole; at += 8)
                _hash = unchecked((_hash ^ BitConverter.ToUInt64(b.Content, at)) * 0x100000001b3UL);
            Bytes(b.Content[whole..]);
            return this;
        }

        private Encoder Do(Action action)
        {
            action();
            return this;
        }
    }

    private delegate void AddTo(ref RowChecksum checksum);

    private static string Of(AddTo add)
    {
        var checksum = new RowChecksum();
        add(ref checksum);
        return checksum.ToHex();
    }

    private static readonly Guid Fixed = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

    [Fact]
    public void a6_row_checksum_golden_values_cover_null_and_every_column_type()
    {
        Assert.Equal("cbf29ce484222325", new RowChecksum().ToHex());
        Assert.Equal(NullChecksum, Of((ref RowChecksum c) => c.Add((long?)null)));
        Assert.Equal(NullChecksum, Of((ref RowChecksum c) => c.Add((string?)null)));
        Assert.Equal(NullChecksum, Of((ref RowChecksum c) => c.Add((decimal?)null)));
        Assert.Equal(NullChecksum, Of((ref RowChecksum c) => c.Add((Guid?)null)));
        Assert.Equal("529a2ddc8ff5355f", Of((ref RowChecksum c) => c.Add(1L)));
        Assert.Equal("685cd93ad34b35d7", Of((ref RowChecksum c) => c.Add(-2L)));
        Assert.Equal("529a16dc8ff50e4a", Of((ref RowChecksum c) => c.Add(42)));
        Assert.Equal("529a2ddc8ff5355f", Of((ref RowChecksum c) => c.Add(true)));
        Assert.Equal("529a2cdc8ff533ac", Of((ref RowChecksum c) => c.Add(false)));
        Assert.Equal("759eed2bbca49f6b", Of((ref RowChecksum c) => c.Add(1.5)));
        Assert.Equal("9f624543f0d405ab", Of((ref RowChecksum c) => c.Add("abc")));
        Assert.Equal("d80d6caea7dc7eec", Of((ref RowChecksum c) => c.Add("")));
        Assert.Equal("c1c9d6a225f838ec", Of((ref RowChecksum c) => c.Add(Fixed)));
    }

    [Fact]
    public void a6_decimals_hash_by_value_with_trailing_zeros_removed()
    {
        Assert.Equal("9cbcc231e0e5e68e", Of((ref RowChecksum c) => c.Add(1.5m)));
        Assert.Equal("9cbcc231e0e5e68e", Of((ref RowChecksum c) => c.Add(1.50m)));
        Assert.Equal("9cbcc231e0e5e68e", Of((ref RowChecksum c) => c.Add(1.500000m)));
        Assert.Equal("9cbcd631e0e6088a", Of((ref RowChecksum c) => c.Add(12.30m)));
        Assert.Equal(Of((ref RowChecksum c) => c.Add(12.3m)), Of((ref RowChecksum c) => c.Add(12.30m)));
        Assert.NotEqual(Of((ref RowChecksum c) => c.Add(1.5m)), Of((ref RowChecksum c) => c.Add(-1.5m)));
        Assert.NotEqual(Of((ref RowChecksum c) => c.Add(1.5m)), Of((ref RowChecksum c) => c.Add(15m)));
        Assert.NotEqual(Of((ref RowChecksum c) => c.Add(1.5m)), Of((ref RowChecksum c) => c.Add(1.05m)));
        Assert.Equal("7e4b8c0d20bf40fb", Of((ref RowChecksum c) => c.Add(-1.5m)));
    }

    [Fact]
    public void a6_date_times_hash_by_ticks_whatever_their_kind()
    {
        const long ticks = 638000000000000000;
        Assert.Equal(Utc1, Of((ref RowChecksum c) => c.Add(new DateTime(ticks, DateTimeKind.Utc))));
        Assert.Equal(Utc1, Of((ref RowChecksum c) => c.Add(new DateTime(ticks, DateTimeKind.Local))));
        Assert.Equal(Utc1, Of((ref RowChecksum c) => c.Add(new DateTime(ticks, DateTimeKind.Unspecified))));
        Assert.NotEqual(Utc1, Of((ref RowChecksum c) => c.Add(new DateTime(ticks + 1, DateTimeKind.Utc))));
    }

    [Fact]
    public void a6_a_fixed_row_of_every_type_hashes_to_its_golden_in_both_encoders()
    {
        const long ticks = 638000000000000000;
        string actual = Of(
            (ref RowChecksum c) =>
            {
                c.Add(7L);
                c.Add("x");
                c.Add((string?)null);
                c.Add(true);
                c.Add(12.30m);
                c.Add(2.25);
                c.Add(new DateTime(ticks, DateTimeKind.Utc));
                c.Add(Fixed);
                c.Add(-3);
                c.Add((Guid?)null);
            }
        );
        Assert.Equal("3f73c1bdc59e7f9c", actual);
        string twice = Of(
            (ref RowChecksum c) =>
            {
                for (int i = 0; i < 2; i++)
                {
                    c.Add(7L);
                    c.Add("x");
                    c.Add((string?)null);
                    c.Add(true);
                    c.Add(12.30m);
                    c.Add(2.25);
                    c.Add(new DateTime(ticks, DateTimeKind.Utc));
                    c.Add(Fixed);
                    c.Add(-3);
                    c.Add((Guid?)null);
                }
            }
        );
        Assert.Equal("45f276a1cba664eb", twice);
        Assert.Equal("0923adc847373d1b", Of((ref RowChecksum c) => c.Add("héllo")));
    }

    [Fact]
    public void a6_the_dataset_has_the_shape_the_spec_names()
    {
        Assert.Equal(10_000, BenchDataset.RowCount);
        Assert.Equal(10, BenchDataset.Countries.Distinct().Count());
        var rows = Enumerable.Range(0, 10_000).Select(BenchDataset.Row).ToArray();
        Assert.Equal(Enumerable.Range(1, 10_000).Select(i => (long)i), rows.Select(r => r.Id));
        Assert.Equal(7_500, rows.Count(r => r.IsActive));
        foreach (IGrouping<string, BenchCustomer> country in rows.GroupBy(r => r.Country))
        {
            Assert.Equal(1_000, country.Count());
            Assert.True(country.Count(r => r.IsActive) >= 15 * 50);
        }

        Assert.All(
            rows,
            r =>
            {
                Assert.False(string.IsNullOrEmpty(r.Name));
                Assert.False(string.IsNullOrEmpty(r.Email));
                Assert.False(string.IsNullOrEmpty(r.Country));
                Assert.True(r.Notes is null || r.Notes.Length > 0);
                foreach (string? text in new[] { r.Name, r.Email, r.Notes })
                {
                    if (text is null)
                        continue;
                    Assert.Equal(text.Trim(), text);
                    Assert.All(text, ch => Assert.False(char.IsSurrogate(ch)));
                }

                Assert.True(double.IsFinite(r.Score));
                Assert.False(double.IsNegative(r.Score) && r.Score == 0.0);
                Assert.Equal(DateTimeKind.Utc, r.Created.Kind);
                Assert.Equal(0, r.Created.Ticks % TimeSpan.TicksPerMillisecond);
            }
        );
        int[] nulls = [.. Enumerable.Range(0, 10_000).Where(i => rows[i].Notes is null)];
        Assert.Equal(3_333, nulls.Length);
        Assert.All(nulls.Zip(nulls.Skip(1)), pair => Assert.Equal(3, pair.Second - pair.First));
        Assert.Equal(rows[17].Name, BenchDataset.Row(17).Name);
        Assert.Equal(rows.Select(r => r.ExternalId).Distinct().Count(), rows.Length);
    }

    private static Encoder DatasetEncoder()
    {
        var encoder = new Encoder();
        for (int i = 0; i < BenchDataset.RowCount; i++)
            encoder.Customer(BenchDataset.Row(i));
        return encoder;
    }

    [Fact]
    public void a6_the_checksum_of_the_ten_thousand_dataset_rows()
    {
        var checksum = new RowChecksum();
        for (int i = 0; i < BenchDataset.RowCount; i++)
            checksum.AddCustomer(BenchDataset.Row(i));

        Assert.Equal(DatasetEncoder().Hex, checksum.ToHex());
        Assert.Equal("979e29c14393087e", checksum.ToHex());
    }

    private static BenchCustomer[] Active(string country, IEnumerable<BenchCustomer> rows) =>
        [.. rows.Where(c => c.Country == country && c.IsActive).OrderByDescending(c => c.Created).ThenBy(c => c.Id)];

    [Fact]
    public void a6_every_fixed_page_of_orm_page_holds_fifty_rows()
    {
        BenchCustomer[] all = [.. Enumerable.Range(0, BenchDataset.RowCount).Select(BenchDataset.Row)];
        for (int i = 0; i < 100; i++)
        {
            (string country, int page) = BenchDataset.Page(i);
            Assert.Contains(country, BenchDataset.Countries);
            Assert.Equal(50, Active(country, all).Skip(page * 50).Take(50).Count());
        }
    }

    private static string ExpectedOf(string operation, string options)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        int Get(string name) => document.RootElement.GetProperty(name).GetInt32();
        BenchCustomer[] all = [.. Enumerable.Range(0, BenchDataset.RowCount).Select(BenchDataset.Row)];
        var encoder = new Encoder();
        switch (operation)
        {
            case "orm.coldstart":
                encoder.Customer(all.First(c => c.Id == BenchDataset.Key(0)));
                break;
            case "orm.bykey" or "driver.bykey":
                for (int i = 0; i < Get("lookups"); i++)
                    encoder.Customer(all.First(c => c.Id == BenchDataset.Key(i)));
                break;
            case "orm.list" or "orm.list-tracked" or "driver.list" or "orm.projection" or "orm.projection-wide":
                for (int q = 0; q < Get("queries"); q++)
                {
                    long start = BenchDataset.Start(q);
                    foreach (BenchCustomer c in all.Where(c => c.Id >= start).OrderBy(c => c.Id).Take(Get("rows")))
                    {
                        if (operation == "orm.projection")
                            encoder.Summary(c);
                        else if (operation == "orm.projection-wide")
                            encoder.Wide(c);
                        else
                            encoder.Customer(c);
                    }
                }

                break;
            case "orm.page":
                for (int i = 0; i < Get("pages"); i++)
                {
                    (string country, int page) = BenchDataset.Page(i);
                    foreach (BenchCustomer c in Active(country, all).Skip(page * Get("pageSize")).Take(Get("pageSize")))
                        encoder.Customer(c);
                }

                break;
            case "orm.insert" or "driver.insert":
                for (int b = 0; b < Get("batches"); b++)
                {
                    for (int k = 0; k < Get("batch"); k++)
                        encoder.Customer(BenchDataset.InsertRow(b, k));
                }

                break;
            case "orm.update":
                foreach (BenchCustomer c in all.Take(Get("batches") * Get("batch")))
                {
                    c.Visits += 1;
                    encoder.Customer(c);
                }

                break;
            case "orm.blob":
                for (int q = 0; q < Get("queries"); q++)
                {
                    for (int i = 0; i < Get("rows"); i++)
                        encoder.Blob(BenchDataset.Blob(i));
                }

                break;
            default:
                throw new ArgumentException(operation);
        }

        return encoder.Hex;
    }

    public static TheoryData<string, string, string> Operations() =>
        new()
        {
            { "orm.coldstart", "{}", "1c4f1861aea113b5" },
            { "orm.bykey", "{\"lookups\":1000}", "1f8ff63530e3bdb9" },
            { "driver.bykey", "{\"lookups\":1000}", "1f8ff63530e3bdb9" },
            { "orm.list", "{\"rows\":1000,\"queries\":20}", "9b37cfcd06ffc4ff" },
            { "orm.list-tracked", "{\"rows\":1000,\"queries\":20}", "9b37cfcd06ffc4ff" },
            { "driver.list", "{\"rows\":1000,\"queries\":20}", "9b37cfcd06ffc4ff" },
            { "orm.projection", "{\"rows\":1000,\"queries\":20}", "460304a72b2d303d" },
            { "orm.page", "{\"pageSize\":50,\"pages\":100}", "492083709727f3b3" },
            { "orm.insert", "{\"batch\":100,\"batches\":10}", "38a0a2de2f97c5a4" },
            { "orm.update", "{\"batch\":100,\"batches\":10}", "56dd32974ffa72d8" },
            { "orm.projection-wide", "{\"rows\":1000,\"queries\":20}", "a74e029953876a6a" },
            { "orm.blob", "{\"rows\":16,\"queries\":20}", "40f1406a63eb752d" },
            { "driver.insert", "{\"batch\":100,\"batches\":10}", "38a0a2de2f97c5a4" },
        };

    [Theory]
    [MemberData(nameof(Operations))]
    public void a6_each_operations_expected_checksum(string operation, string options, string golden)
    {
        string expected = ExpectedOf(operation, options);

        Assert.Equal(expected, RowChecksum.Expected(operation, options));
        Assert.Equal(golden, expected);
    }
}
