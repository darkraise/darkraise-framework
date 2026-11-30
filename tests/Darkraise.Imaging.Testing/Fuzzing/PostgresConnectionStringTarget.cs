using System.Text;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-postgres-connstring</c> target: the input, as UTF-8, is a keyword string or a <c>postgresql://</c> URI
/// for <see cref="PostgresSourceOptions.Parse"/>; parsed options are printed back with
/// <see cref="PostgresSourceOptions.ToString"/>. The parser refuses with exactly <see cref="ArgumentException"/>, so a
/// derived type such as <see cref="ArgumentOutOfRangeException"/> still counts as a crash.
/// </summary>
public static class PostgresConnectionStringTarget
{
    /// <summary>The largest input run: connection strings are short, and a larger input would only measure string allocation.</summary>
    public const int MaxInputBytes = 16_384;

    // Parsing rents nothing from DatabaseBuffers; 64 KiB bounds what it may.
    private const long MaxRequest = 65_536;

    public static FuzzTarget Target { get; } =
        new(
            "data-postgres-connstring",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/PostgresConnectionStringTarget.cs",
                "src/Darkraise/Data/Drivers/Postgres/ConnectionStrings",
                "src/Darkraise/Data/Drivers/Postgres/PostgresSslMode.cs",
                .. PostgresMessagesTarget.SharedSources,
            ],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e.GetType() == typeof(ArgumentException)
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        string text = Encoding.UTF8.GetString(input.Span);
        context.MarkIdentifyDone();
        _ = PostgresSourceOptions.Parse(text).ToString();
    }
}
