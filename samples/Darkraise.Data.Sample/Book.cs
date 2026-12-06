using System.ComponentModel.DataAnnotations;

namespace Darkraise.Data.Sample;

public enum Genre
{
    Fiction,
    History,
    Science,
}

public sealed class Book
{
    public long Id { get; set; }

    public string Isbn { get; set; } = "";

    [Required]
    public string Title { get; set; } = "";

    [Required]
    public string Author { get; set; } = "";

    public DateOnly Published { get; set; }

    public decimal Price { get; set; }

    public Genre Genre { get; set; }

    public bool InStock { get; set; }

    public DateTimeOffset AddedAt { get; set; }
}
