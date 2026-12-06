namespace Darkraise.Data.Sample;

/// <summary>A row of the genre count <c>SqlQuery</c> reads: <c>count(*)</c> is <c>bigint</c>, so the count is a long.</summary>
public sealed class GenreCount
{
    public string Genre { get; set; } = "";

    public long Count { get; set; }
}

/// <summary>The projection's row, built by its constructor: the form that raises no trim warning.</summary>
public sealed record BookSummary(string Title, string Author, decimal Price);
