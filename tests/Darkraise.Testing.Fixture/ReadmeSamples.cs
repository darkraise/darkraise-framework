namespace Darkraise.Testing.Fixture;

// The README of src/Darkraise.Testing shows the lines between each README marker pair; ReadmeTests compares them.
[Trait("Kind", "readme")]
public sealed class Kind09Readme
{
    // README:fact
    [Fact]
    public void Adds_two_numbers() => Assert.Equal(4, 2 + 2);

    // README:end

    // README:inline-data
    [Theory]
    [InlineData("a", 1)]
    [InlineData("abc", 3)]
    public void Counts_characters(string text, int length) => Assert.Equal(length, text.Length);

    // README:end

    // README:member-data
    public static TheoryData<int, int, int> Sums => new() { { 1, 2, 3 }, { -1, 1, 0 } };

    [Theory]
    [MemberData(nameof(Sums))]
    public void Adds(int left, int right, int sum) => Assert.Equal(sum, left + right);

    // README:end

    // README:skip
    [Fact(Skip = "waiting for the parser rewrite")]
    public void Parses_nested_tables() { }

    [Fact]
    public void Reads_the_registry()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the registry exists only on Windows");
        Assert.NotNull(Environment.GetEnvironmentVariable("SystemRoot"));
    }
    // README:end
}

// The lifetime sample shows its class header, so the constructor it shows names the class it is in.
[Trait("Kind", "readme")]
// README:lifetime
public sealed class Kind09ReadmeLifetime : IAsyncLifetime
{
    private readonly ITestOutputHelper output;
    private string? connection;

    public Kind09ReadmeLifetime(ITestOutputHelper output) => this.output = output;

    public ValueTask InitializeAsync()
    {
        connection = "open";
        return default;
    }

    public ValueTask DisposeAsync()
    {
        connection = null;
        return default;
    }

    [Fact]
    public void Writes_to_its_output()
    {
        output.WriteLine("connection: " + connection);
        Assert.Equal("open", connection);
    }
}
// README:end
