using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Benchmarks.Data;

public static class BenchDataset
{
    public const int RowCount = 10_000;
    public const int CountryCount = 10;
    public const int BlobCount = 16;
    public const int BlobSize = 65_536;

    private const ulong Seed = 0x5DEE_CE66_D1CE_4E5BUL;
    private const int PageCount = 15;
    private const long CreatedSpanMs = 5L * 365 * 24 * 60 * 60 * 1000;

    private static readonly DateTime Epoch = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly string[] FirstNames =
    [
        "Anna",
        "Bao",
        "Chloé",
        "Dmitri",
        "Élodie",
        "Farid",
        "Grete",
        "Hiro",
        "Inés",
        "Jürgen",
        "Kseniya",
        "Linh",
        "Marta",
        "Nguyễn",
        "Øyvind",
        "Priya",
        "Quentin",
        "Rūta",
        "Søren",
        "Tomasz",
    ];

    private static readonly string[] LastNames =
    [
        "Andersson",
        "Brown",
        "Çelik",
        "Dupont",
        "Eriksen",
        "Fischer",
        "García",
        "Hoàng",
        "Ivanova",
        "Jensen",
        "Kowalski",
        "Łukasik",
        "Müller",
        "Nakamura",
        "O'Brien",
        "Petrov",
        "Quispe",
        "Rossi",
        "Schäfer",
        "Trần",
    ];

    private static readonly string[] NoteWords =
    [
        "prefers",
        "email",
        "contact",
        "after",
        "renewal",
        "called",
        "twice",
        "about",
        "invoice",
        "déjà",
        "vu",
        "überprüft",
        "follow-up",
        "pending",
        "café",
        "meeting",
        "résumé",
        "naïve",
        "quarterly",
        "review",
    ];

    private static readonly string[] CountryCodes = ["US", "GB", "DE", "FR", "VN", "JP", "KR", "BR", "IN", "SE"];

    public static IReadOnlyList<string> Countries => CountryCodes;

    public static BenchCustomer Row(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var random = new SplitMix64(Seed ^ (ulong)index);
        string first = FirstNames[random.Below(FirstNames.Length)];
        string last = LastNames[random.Below(LastNames.Length)];
        long cents = (long)random.Below(2_000_000_000UL) - 1_000_000_000L;
        double score = (random.Next() >> 11) * (1.0 / (1UL << 53)) * 1000.0;
        long createdMs = (long)random.Below((ulong)CreatedSpanMs);
        Span<byte> guid = stackalloc byte[16];
        BitConverter.TryWriteBytes(guid, random.Next());
        BitConverter.TryWriteBytes(guid[8..], random.Next());
        return new BenchCustomer
        {
            Id = index + 1L,
            Name = first + " " + last,
            Email = string.Create(CultureInfo.InvariantCulture, $"customer{index + 1}@example{index % 7}.test"),
            Country = CountryCodes[index / 4 % CountryCount],
            IsActive = index % 4 != 3,
            Visits = (int)random.Below(100_000),
            Balance = new decimal(cents) / 100m,
            Score = score,
            Created = Epoch.AddTicks(createdMs * TimeSpan.TicksPerMillisecond),
            ExternalId = new Guid(guid),
            Notes = (index + 1) % 3 == 0 ? null : Note(ref random),
        };
    }

    public static long Key(int i)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(i);
        return 1 + i * 7919L % RowCount;
    }

    public static long Start(int i)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(i);
        return 1 + i * 450L % 9001;
    }

    public static (string Country, int Page) Page(int i)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(i);
        return (CountryCodes[i % CountryCount], i / CountryCount % PageCount);
    }

    public static BenchCustomer InsertRow(int batch, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(batch);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        BenchCustomer row = Row(index);
        row.Id = batch * 100L + index + 1;
        return row;
    }

    // The first rows of bench_customer as orm.update leaves their copies in bench_insert.
    public static BenchCustomer UpdatedRow(int index)
    {
        BenchCustomer row = Row(index);
        row.Visits++;
        return row;
    }

    public static BenchBlob Blob(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var random = new SplitMix64(~Seed ^ (ulong)index);
        byte[] content = new byte[BlobSize];
        for (int offset = 0; offset < content.Length; offset += sizeof(ulong))
            BinaryPrimitives.WriteUInt64LittleEndian(content.AsSpan(offset), random.Next());
        return new BenchBlob { Id = index + 1L, Content = content };
    }

    private static string Note(ref SplitMix64 random)
    {
        int words = 1 + (int)random.Below(24);
        var builder = new StringBuilder(256);
        for (int w = 0; w < words; w++)
        {
            string word = NoteWords[random.Below(NoteWords.Length)];
            if (builder.Length + 1 + word.Length > 256)
                break;
            if (builder.Length > 0)
                builder.Append(' ');
            builder.Append(word);
        }

        return builder.ToString();
    }

    private struct SplitMix64(ulong state)
    {
        private ulong _state = state;

        public ulong Next()
        {
            ulong z = _state += 0x9E37_79B9_7F4A_7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }

        public ulong Below(ulong bound) => Next() % bound;

        public int Below(int bound) => (int)(Next() % (ulong)bound);
    }
}
